#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Game.GameConfigGen
{
    /// <summary>
    /// Lays a directory of "override sheets" over the config's source sheets, cell by cell, to build a "variant" of the config,
    /// such as the E2E suite's (<c>GameConfigSource/E2EOverrides/</c>).
    /// <para>
    /// An override sheet has the same file name as the sheet it changes, and holds only what it changes:
    /// <list type="bullet">
    /// <item>Its first column is that sheet's key column, with the same header (<c>Member</c> in <c>Global.csv</c>,
    /// <c>Seed #key</c> in <c>Crops.csv</c>).</item>
    /// <item>Each further column is one of that sheet's columns, by its header.</item>
    /// <item>Each row names an existing row by its key, and gives the new value of each of those columns' cells in that row.
    /// An empty cell in an override row sets the cell to empty.</item>
    /// </list>
    /// Every other cell, row and sheet stays as the source has it.
    /// </para>
    /// <para>
    /// An override that names a sheet, a column or a row that the sources don't have is refused.
    /// So if a member is renamed, a variant that overrides it fails to build, rather than silently running with the real value.
    /// </para>
    /// </summary>
    public static class ConfigOverrides
    {
        /// <summary>
        /// Writes the sheets in <paramref name="sourcesDir"/> into <paramref name="outputDir"/>, with the overrides in
        /// <paramref name="overridesDir"/> applied.
        /// Throws <see cref="InvalidOperationException"/>, with a message that says what is wrong, if
        /// <paramref name="overridesDir"/> doesn't exist or has an override that the sources can't take.
        /// </summary>
        public static void Apply(string sourcesDir, string overridesDir, string outputDir)
        {
            if (!Directory.Exists(overridesDir))
                throw new InvalidOperationException($"No override sheets at {overridesDir}.");

            Directory.CreateDirectory(outputDir);
            foreach (string sheet in Directory.GetFiles(sourcesDir, "*.csv"))
                File.Copy(sheet, Path.Combine(outputDir, Path.GetFileName(sheet)), overwrite: true);

            foreach (string overridePath in Directory.GetFiles(overridesDir, "*.csv").OrderBy(path => path, StringComparer.Ordinal))
            {
                string sheetName = Path.GetFileName(overridePath);
                string basePath  = Path.Combine(outputDir, sheetName);
                if (!File.Exists(basePath))
                    throw new InvalidOperationException($"{overridePath} overrides {sheetName}, which {sourcesDir} doesn't have.");

                List<List<string>> rows      = Csv.Parse(File.ReadAllText(basePath, Encoding.UTF8));
                List<List<string>> overrides = Csv.Parse(File.ReadAllText(overridePath, Encoding.UTF8));
                ApplySheet(sheetName, rows, overrides);
                File.WriteAllText(basePath, Csv.Write(rows), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }

        /// <summary>Applies one override sheet's rows to the rows of the sheet it names, changing them in place.</summary>
        public static void ApplySheet(string sheetName, List<List<string>> rows, List<List<string>> overrides)
        {
            if (rows.Count == 0)
                throw new InvalidOperationException($"{sheetName} has no header row to override.");
            if (overrides.Count == 0)
                return;

            List<string> header         = rows[0];
            List<string> overrideHeader = overrides[0];
            if (overrideHeader.Count < 2 || overrideHeader[0] != header[0])
                throw new InvalidOperationException(
                    $"The override of {sheetName} must start with its key column '{header[0]}' and name at least one more column; it starts with '{string.Join(",", overrideHeader)}'.");

            int[] columns = new int[overrideHeader.Count];
            for (int ndx = 1; ndx < overrideHeader.Count; ndx++)
            {
                columns[ndx] = header.IndexOf(overrideHeader[ndx]);
                if (columns[ndx] < 0)
                    throw new InvalidOperationException($"The override of {sheetName} names a column '{overrideHeader[ndx]}' that {sheetName} doesn't have.");
            }

            foreach (List<string> overrideRow in overrides.Skip(1))
            {
                if (overrideRow.All(string.IsNullOrWhiteSpace))
                    continue;
                string       key = overrideRow[0];
                List<string> row = rows.Skip(1).FirstOrDefault(candidate => candidate.Count > 0 && candidate[0] == key)
                    ?? throw new InvalidOperationException($"The override of {sheetName} names a row '{key}' that {sheetName} doesn't have.");
                for (int ndx = 1; ndx < overrideHeader.Count; ndx++)
                {
                    while (row.Count <= columns[ndx])
                        row.Add("");
                    row[columns[ndx]] = ndx < overrideRow.Count ? overrideRow[ndx] : "";
                }
            }
        }

        /// <summary>
        /// A minimal CSV reader and writer, just enough for the config sheets: comma-separated cells, where a quoted cell may
        /// hold commas, quotes (doubled) and line breaks.
        /// </summary>
        public static class Csv
        {
            public static List<List<string>> Parse(string text)
            {
                List<List<string>> rows  = new List<List<string>>();
                List<string>       row   = new List<string>();
                StringBuilder      cell  = new StringBuilder();
                bool               quoted = false;
                bool               rowHasContent = false;

                for (int ndx = 0; ndx < text.Length; ndx++)
                {
                    char c = text[ndx];
                    if (quoted)
                    {
                        if (c == '"' && ndx + 1 < text.Length && text[ndx + 1] == '"')
                        {
                            cell.Append('"');
                            ndx++;
                        }
                        else if (c == '"')
                            quoted = false;
                        else
                            cell.Append(c);
                        continue;
                    }

                    switch (c)
                    {
                        case '"':
                            quoted        = true;
                            rowHasContent = true;
                            break;
                        case ',':
                            row.Add(cell.ToString());
                            cell.Clear();
                            rowHasContent = true;
                            break;
                        case '\r':
                            break;
                        case '\n':
                            row.Add(cell.ToString());
                            cell.Clear();
                            rows.Add(row);
                            row           = new List<string>();
                            rowHasContent = false;
                            break;
                        default:
                            cell.Append(c);
                            rowHasContent = true;
                            break;
                    }
                }
                if (rowHasContent || cell.Length > 0)
                {
                    row.Add(cell.ToString());
                    rows.Add(row);
                }
                // Drop a UTF-8 byte order mark (BOM, U+FEFF) from the start of the first cell.
                if (rows.Count > 0 && rows[0].Count > 0 && rows[0][0].Length > 0 && rows[0][0][0] == '﻿')
                    rows[0][0] = rows[0][0][1..];
                return rows;
            }

            public static string Write(List<List<string>> rows)
            {
                StringBuilder text = new StringBuilder();
                foreach (List<string> row in rows)
                {
                    text.Append(string.Join(",", row.Select(Quote)));
                    text.Append('\n');
                }
                return text.ToString();
            }

            static string Quote(string cell) =>
                cell.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + cell.Replace("\"", "\"\"") + "\"" : cell;
        }
    }
}

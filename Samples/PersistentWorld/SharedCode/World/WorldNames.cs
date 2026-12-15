using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;
using static System.FormattableString;

namespace Game.Logic
{
    /// <summary>
    /// The word parts that new worlds are named from: a start and an end put together, so that "Fern" and "hollow" make "Fernhollow".
    /// Built from <c>GameConfigSource/WorldNames.csv</c>.
    /// </summary>
    [MetaSerializable]
    public class WorldNamesConfig : GameConfigKeyValue<WorldNamesConfig>
    {
        /// <summary>The first parts of names, written as they start a name ("Fern").</summary>
        [MetaMember(1)] public List<string> Starts { get; private set; } = new List<string>();

        /// <summary>The last parts of names, written as they end one ("hollow").</summary>
        [MetaMember(2)] public List<string> Ends   { get; private set; } = new List<string>();
    }

    /// <summary>
    /// Picks a name for a new world from the configured word parts.
    /// The choice depends only on the parts and the random generator, so a given seed always picks the same name.
    /// </summary>
    public static class WorldNameGenerator
    {
        /// <summary>The most characters that a world's name can have: the length of the name column in the worlds table.</summary>
        public const int MaxNameLength = 64;

        /// <summary>
        /// Returns a name made of a start and an end picked at random, such as "Fern" and "hollow" making "Fernhollow".
        /// Another world may already have the same name.
        /// </summary>
        public static string Generate(IList<string> starts, IList<string> ends, RandomPCG random)
        {
            if (starts.Count == 0 || ends.Count == 0)
                throw new ArgumentException("There must be at least one start and one end to make names from.");
            return random.Choice(starts) + random.Choice(ends);
        }

        /// <summary>
        /// Trims the whitespace at either end of a name that an operator gave a world, and checks the name's length.
        /// Returns null for a name that is empty once trimmed: a new world then gets a generated name, and a rename is refused.
        /// If the name is longer than <see cref="MaxNameLength"/>, this returns null, and sets <paramref name="error"/> to say why.
        /// </summary>
        public static string TryTrimGivenName(string input, out string error)
        {
            // A real game would also check which characters the name has, and normalize its Unicode form.
            error = null;
            string name = input?.Trim();
            if (string.IsNullOrEmpty(name))
                return null;
            // This check is conservative.
            // string.Length counts UTF-16 code units, while MySQL's varchar(64) under utf8mb4 counts code points, and a text never has
            // fewer code units than code points: an emoji, for example, is 2 code units but 1 code point.
            // So a name that passes always fits the column, and some names with emoji are refused that the column could hold.
            // SQLite, which a local server uses, doesn't enforce the length at all.
            if (name.Length > MaxNameLength)
            {
                error = Invariant($"A name can be at most {MaxNameLength} characters.");
                return null;
            }
            return name;
        }
    }
}

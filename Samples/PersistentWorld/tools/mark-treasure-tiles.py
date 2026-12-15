#!/usr/bin/env python3
"""Mark the tiles of a map layout a treasure can be buried on, in GameConfigSource/MapLayouts.csv.

Every plain grass tile ('.') that neighbours water ('~') in any of the 8 directions becomes 'D:pond'
("by the water"). Every other one that neighbours a prop with a Hint in GameConfigSource/Props.csv (a
footprint written '#:<prop>' in its top-left cell, its other tiles '#') becomes 'D:<Hint>', such as
'D:rock' ("next to a rock") by a boulder and 'D:tree' ("by a big tree") by a big tree. So water goes
first, being the landmark a player sees from furthest away, then a hinted prop; next to two hinted props,
the neighbour that comes first reading the 3 x 3 around the tile row by row wins. An obstacle that no
hinted prop covers marks nothing. Path, spawn, allotment and blocked tiles are never marked. Tiles already
marked count as grass, so running it again gives the same sheet, and a mark whose neighbour has gone is
taken off.

Run from the project root, then rebuild the config archives (dotnet run --project tools/GameConfigGen):

    python tools/mark-treasure-tiles.py                    # marks every layout in the sheet
    python tools/mark-treasure-tiles.py --layout Lakeside  # marks one layout
    python tools/mark-treasure-tiles.py --check            # exit 1 if any layout isn't marked as the rule says
"""

import argparse
import csv
import io
import sys
from pathlib import Path

SHEET = Path("GameConfigSource/MapLayouts.csv")
PROPS = Path("GameConfigSource/Props.csv")
PREFIX = "D:"
PROP_PREFIX = "#:"


def base_code(cell: str) -> str:
    """The tile code a cell stands for, with a treasure mark read as the grass it is and a prop's cell as its obstacle."""
    if cell.startswith(PREFIX):
        return "."
    if cell.startswith(PROP_PREFIX):
        return "#"
    return cell


def read_props() -> dict[str, tuple[int, int, str]]:
    """Each prop's footprint and hint, by id, from the Props sheet: (width, height, hint or "")."""
    props: dict[str, tuple[int, int, str]] = {}
    with PROPS.open(encoding="utf-8", newline="") as f:
        for row in csv.DictReader(f):
            key = row.get("Id #key", "")
            if not key or key.startswith("//"):
                continue
            props[key] = (int(row["Width"]), int(row["Height"]), (row.get("Hint") or "").strip())
    return props


def mark(rows: list[list[str]], first: int, last: int, props: dict[str, tuple[int, int, str]]) -> None:
    """Mark the map rows rows[first:last] (tile cells from column 1 on) in place."""
    grid = [[base_code(cell) for cell in row[1:]] for row in rows[first:last]]
    height = len(grid)

    # The hint of the prop covering each tile, for the props that have one.
    hint_at: dict[tuple[int, int], str] = {}
    for y, row in enumerate(rows[first:last]):
        for x, cell in enumerate(row[1:]):
            if not cell.startswith(PROP_PREFIX):
                continue
            width, depth, hint = props.get(cell[len(PROP_PREFIX):], (1, 1, ""))
            if not hint:
                continue
            for dy in range(depth):
                for dx in range(width):
                    hint_at.setdefault((x + dx, y + dy), hint)

    for y in range(height):
        width = len(grid[y])
        for x in range(width):
            if grid[y][x] != ".":
                continue
            near_water = False
            near_hint = None
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    if dx == 0 and dy == 0:
                        continue
                    ny, nx = y + dy, x + dx
                    if 0 <= ny < height and 0 <= nx < len(grid[ny]):
                        near_water |= grid[ny][nx] == "~"
                        if near_hint is None:
                            near_hint = hint_at.get((nx, ny))
            cell = "D:pond" if near_water else f"D:{near_hint}" if near_hint else "."
            rows[first + y][1 + x] = cell


def layouts_in(rows: list[list[str]]) -> list[tuple[str, int, int]]:
    """Every layout in the sheet as (id, first row, row after its last), in sheet order. A layout starts at a row whose
    key cell is filled and runs to the next such row; the header and any '//' row are skipped."""
    layouts: list[tuple[str, int, int]] = []
    for i, row in enumerate(rows):
        if i == 0 or not row or row[0] == "" or row[0].startswith("//"):
            continue
        if layouts:
            layouts[-1] = (layouts[-1][0], layouts[-1][1], i)
        layouts.append((row[0], i, len(rows)))
    return layouts


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--layout", help="one layout's id, as its first row's key cell has it; every layout without it")
    parser.add_argument("--check", action="store_true", help="write nothing; exit 1 if the sheet would change")
    args = parser.parse_args()

    text = SHEET.read_text(encoding="utf-8")
    rows = list(csv.reader(io.StringIO(text)))

    layouts = layouts_in(rows)
    if args.layout is not None:
        layouts = [layout for layout in layouts if layout[0] == args.layout]
        if not layouts:
            print(f"No layout '{args.layout}' in {SHEET}", file=sys.stderr)
            return 2
    if not layouts:
        print(f"No layouts in {SHEET}", file=sys.stderr)
        return 2

    props = read_props()
    summaries: list[str] = []
    for layout_id, first, last in layouts:
        before = [list(row) for row in rows[first:last]]
        mark(rows, first, last, props)
        counts: dict[str, int] = {}
        for row in rows[first:last]:
            for cell in row[1:]:
                if cell.startswith(PREFIX):
                    counts[cell] = counts.get(cell, 0) + 1
        summary = ", ".join(f"{count} {cell}" for cell, count in sorted(counts.items())) or "no treasure tiles"
        changed = before != rows[first:last]
        summaries.append(f"layout '{layout_id}' ({summary})" + (" changed" if changed and args.check else ""))

    out = io.StringIO()
    csv.writer(out, lineterminator="\n").writerows(rows)
    marked = out.getvalue()

    if args.check:
        if marked != text:
            print(f"{SHEET}: a layout isn't marked as the rule says; run tools/mark-treasure-tiles.py: " + "; ".join(summaries), file=sys.stderr)
            return 1
        print(f"{SHEET}: marked as the rule says: " + "; ".join(summaries))
        return 0

    SHEET.write_text(marked, encoding="utf-8", newline="")
    print(f"Marked {SHEET}: " + "; ".join(summaries))
    return 0


if __name__ == "__main__":
    sys.exit(main())

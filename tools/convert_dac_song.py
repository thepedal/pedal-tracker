#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (c) 2026 thepedal
"""Move .bmxml songs from Pedal Tracker DAC to Pedal Tracker 1.8.0 or later.

    python convert_dac_song.py "My Song.bmxml"  [more songs or folders ...]

Each song that uses Pedal Tracker DAC is written as "<name>_PT.bmxml" next to
the original. The original is never changed and an existing _PT file is never
overwritten. Only the machine type changes: the parameters are the same, so
settings, patterns and connections carry over as they are. Save a .bmx song as
.bmxml from ReBuzz first.
"""
import sys
from pathlib import Path

OLD = b"<Library>Pedal Tracker DAC</Library>"
NEW = b"<Library>Pedal Tracker</Library>"


def convert(path):
    data = path.read_bytes()
    count = data.count(OLD)
    if not count:
        return f"{path.name}: no Pedal Tracker DAC in it"
    out = path.with_name(path.stem + "_PT.bmxml")
    try:
        with open(out, "xb") as f:
            f.write(data.replace(OLD, NEW))
    except FileExistsError:
        return f"{path.name}: skipped, {out.name} is already there"
    return f"{path.name}: {count} machine(s) moved -> {out.name}"


def main(args):
    if not args:
        sys.exit(__doc__)
    for a in args:
        p = Path(a)
        if p.is_dir():
            for f in sorted(p.glob("*.bmxml")):
                print(convert(f))
        elif not p.is_file():
            print(f"{a}: not found")
        elif p.suffix.lower() != ".bmxml":
            print(f"{p.name}: skipped, save it as .bmxml from ReBuzz first")
        else:
            print(convert(p))


if __name__ == "__main__":
    main(sys.argv[1:])

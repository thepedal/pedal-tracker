#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (c) 2026 thepedal
"""Generate the Pedal Tracker preset bank.

Writes the ReBuzz preset bundle from the table below:
  Pedal Tracker.prs.xml  - auto-loads with the machine (Build notes 3.1)

  python3 gen_presets.py           # write both files
  python3 gen_presets.py --check   # verify against the [ParameterDecl]s in
                                   # PedalTracker.cs (order, names, ranges)

Not deployed - only the .prs.xml goes to Gear\\Generators.
"""
import re
import sys
from pathlib import Path
from xml.sax.saxutils import quoteattr

HERE = Path(__file__).resolve().parent
MACHINE = "Pedal Tracker"
SOURCE = HERE / "PedalTracker.cs"

# Global parameters in declaration order, with defaults and ranges.
# (name, default, min, max)
GLOBALS = [
    ("Master", 0x8000, 0, 0xFFFE),
    ("Mute", 0, 0, 1),
    ("Mute Inertia", 50, 0, 500),
] + [(f"Mute Track {i}", 0, 0, 1) for i in range(1, 17)] + [
    ("Interpolation", 2, 0, 5),
    # ---- sampler emulation (appended in v1.0) ----
    ("Emulation", 0, 0, 1),
    ("Sample Rate", 26040, 2000, 50000),
    ("Bits", 12, 1, 24),
    ("Quantizer", 0, 0, 3),
    ("Dither", 0, 0, 1),
    ("ADC Filter", 1, 0, 2),
    ("ADC Gain", 48, 0, 96),
    ("Emphasis", 0, 0, 1),
    ("Mono", 0, 0, 1),
    ("Clock", 0, 0, 2),
    ("Jitter", 0, 0, 100),
    ("Recon Filter", 2, 0, 3),
    ("Cutoff", 90, 10, 150),
    ("Resonance", 0, 0, 100),
    ("Track", 1, 0, 1),
    ("Drive", 0, 0, 100),
    ("DAC Noise", 0, 0, 100),
    ("DAC Level", 48, 0, 96),
    ("Dry/Wet", 100, 0, 100),
    # ---- machine models (appended in v1.1) ----
    ("Model", 2, 0, 24),
    ("Rate", 0, 0, 52100),
    ("Tone", 100, 0, 200),
    ("Reso", 0, 0, 100),
    ("Grit", 0, 0, 100),
    ("Age", 0, 0, 100),
    ("Variant", 0, 0, 3),
    ("Stereo", 0, 0, 1),
    # ---- tracker modes (appended in v2.0) ----
    ("Mode", 0, 0, 6),
    ("Speed", 6, 1, 32),
    ("MED Options", 0, 0, 3),
    ("Retrigger", 0, 0, 1),
    # ---- appended in v2.3 ----
    ("IT Options", 0, 0, 7),
    # ---- appended in v2.4 ----
    ("FT Options", 0, 0, 1),
    # ---- appended in v2.5 ----
    ("Pan Law", 0, 0, 2),
    ("Pan Commands", 0, 0, 1),
]

# Every preset carries every global, so a preset picked from ReBuzz's menu
# also resets Master, the mutes, Interpolation and the tracker mode to their
# defaults.  (ReBuzz would reset them even if they were left out.)

# Short keys for the table below.
K = {
    "rate": "Sample Rate", "bits": "Bits", "quant": "Quantizer", "dither": "Dither",
    "afilt": "ADC Filter", "again": "ADC Gain", "emph": "Emphasis", "mono": "Mono",
    "clock": "Clock", "jitter": "Jitter", "recon": "Recon Filter", "cut": "Cutoff",
    "res": "Resonance", "track": "Track", "drive": "Drive", "noise": "DAC Noise",
    "level": "DAC Level", "wet": "Dry/Wet", "emu": "Emulation",
    "model": "Model", "mrate": "Rate", "tone": "Tone", "mreso": "Reso", "grit": "Grit",
    "age": "Age", "variant": "Variant", "stereo": "Stereo",
}
ROUND, TRUNC, MULAW, ALAW = 0, 1, 2, 3
VAR, DROP, LIN = 0, 1, 2

MODELS = ["Custom", "Akai S900", "Akai S950", "Akai S1000", "Akai S3000", "E-mu SP-1200", "E-mu Emax",
          "E-mu Emax II", "E-mu Emulator III", "Akai MPC60", "Akai MPC3000", "Ensoniq EPS", "Ensoniq ASR-10",
          "Roland S-550", "Roland S-760", "Casio FZ-1",
          "Commodore Amiga 500", "Commodore Amiga 1200", "Atari ST (YM2149)", "Atari STE (DMA)",
          "Casio SK-1 / SK-8", "Yamaha VSS-30", "Ensoniq Mirage", "Akai S01", "Boss SP-202 Dr. Sample"]

def M(name):
    return MODELS.index(name)

# One preset per machine (as the machine), then a few character settings,
# then the v1.0 Custom presets (descriptive names; model = Custom).
PRESETS = [("Clean (emulation off)", dict(emu=0))] + [(name, dict(model=i)) for i, name in enumerate(MODELS) if i > 0] + [
    ("Akai S950 - crunchy 22 kHz", dict(model=M("Akai S950"), mrate=22050, grit=25)),
    ("Akai S950 - jungle 10 kHz", dict(model=M("Akai S950"), mrate=10000, grit=30)),
    ("E-mu SP-1200 - all dynamic, resonant", dict(model=M("E-mu SP-1200"), variant=1, mreso=35, grit=30)),
    ("E-mu SP-1200 - raw outputs", dict(model=M("E-mu SP-1200"), variant=2, grit=20)),
    ("E-mu Emax - dark and old", dict(model=M("E-mu Emax"), tone=70, age=50)),
    ("Akai MPC60 - punch", dict(model=M("Akai MPC60"), grit=35)),
    ("Ensoniq EPS - 52 kHz engine", dict(model=M("Ensoniq EPS"), variant=2)),
    ("Ensoniq ASR-10 - 44.1 kHz system", dict(model=M("Ensoniq ASR-10"), mrate=44100, variant=1, stereo=1)),
    ("Roland S-550 - 15 kHz", dict(model=M("Roland S-550"), mrate=15000)),
    ("Casio FZ-1 - drop-sample", dict(model=M("Casio FZ-1"), variant=1)),
    ("Casio FZ-1 - 9 kHz", dict(model=M("Casio FZ-1"), mrate=9000)),
    ("Commodore Amiga 500 - LED filter on", dict(model=M("Commodore Amiga 500"), variant=1)),
    ("Commodore Amiga 500 - 8 kHz samples", dict(model=M("Commodore Amiga 500"), mrate=8287)),
    ("Commodore Amiga 1200 - centred", dict(model=M("Commodore Amiga 1200"), variant=2)),
    ("Atari ST (YM2149) - single channel", dict(model=M("Atari ST (YM2149)"), variant=1)),
    ("Atari STE (DMA) - 50 kHz interpolating", dict(model=M("Atari STE (DMA)"), mrate=50066, variant=1)),
    ("Atari STE (DMA) - 12.5 kHz", dict(model=M("Atari STE (DMA)"), mrate=12517)),
    ("Casio SK-1 / SK-8 - filter bypass mod", dict(model=M("Casio SK-1 / SK-8"), variant=1)),
    ("Casio SK-1 / SK-8 - hot input", dict(model=M("Casio SK-1 / SK-8"), grit=45, age=30)),
    ("Yamaha VSS-30 - 9 kHz fuzz", dict(model=M("Yamaha VSS-30"), mrate=9000, variant=1)),
    ("Ensoniq Mirage - resonant", dict(model=M("Ensoniq Mirage"), tone=70, mreso=40)),
    ("Ensoniq Mirage - 10 kHz samples", dict(model=M("Ensoniq Mirage"), mrate=10000)),
    ("Boss SP-202 Dr. Sample - Lo-Fi 1", dict(model=M("Boss SP-202 Dr. Sample"), mrate=7813)),
    ("Boss SP-202 Dr. Sample - Lo-Fi 2", dict(model=M("Boss SP-202 Dr. Sample"), mrate=3906, grit=20)),
    ("Custom - 12-bit 26 kHz", dict(model=0)),
    ("Custom - Bitcrush 3-bit 44.1 kHz", dict(model=0, rate=44100, bits=3, afilt=2, clock=VAR, recon=0, level=40)),
    ("Custom - Telephone mu-law 8 kHz", dict(model=0, rate=8000, bits=8, quant=MULAW, afilt=2, mono=1, clock=LIN,
                                             recon=3, cut=85, res=20, track=0, drive=10, noise=25)),
    ("Custom - Toy 4-bit 5.5 kHz", dict(model=0, rate=5512, bits=4, afilt=0, mono=1, clock=DROP, jitter=30,
                                        recon=0, drive=40)),
]


def preset_values(over):
    vals = {name: d for (name, d, _lo, _hi) in GLOBALS}
    vals["Emulation"] = 1          # every preset but the clean one turns it on
    for key, v in over.items():
        vals[K[key]] = int(v)
    return vals


def check_ranges():
    rng = {name: (lo, hi) for (name, _d, lo, hi) in GLOBALS}
    names = set()
    for pname, over in PRESETS:
        if pname in names:
            sys.exit(f"duplicate preset name: {pname}")
        names.add(pname)
        for name, v in preset_values(over).items():
            lo, hi = rng[name]
            if not lo <= v <= hi:
                sys.exit(f"{pname}: {name}={v} outside {lo}..{hi}")


def check_source():
    """Parse the global [ParameterDecl]s in the machine source and compare."""
    src = SOURCE.read_text(encoding="utf-8")
    # Globals are properties; track parameters are methods (SetNote etc.).
    decls = []
    for m in re.finditer(r"\[ParameterDecl\((.*?)\)\]\s*public\s+(\w+)\s+(\w+)\s*([({])", src, re.S):
        body, typ, ident, brace = m.groups()
        if brace == "(":
            continue  # a track-parameter setter method
        name = re.search(r'Name\s*=\s*"([^"]+)"', body).group(1)
        def num(key):
            mm = re.search(key + r"\s*=\s*(0x[0-9A-Fa-f]+|\d+|true|false|\(int\)Interp\.\w+)", body)
            return mm.group(1) if mm else None
        decls.append((name, typ, num("MinValue"), num("MaxValue"), num("DefValue"),
                      "ValueDescriptions" in body))
    want = [g[0] for g in GLOBALS]
    got = [d[0] for d in decls]
    if got != want:
        sys.exit("global parameter order differs from the source:\n  source: %s\n  script: %s" % (got, want))
    table = {g[0]: g for g in GLOBALS}
    for name, typ, lo, hi, dv, has_vd in decls:
        _n, d, glo, ghi = table[name]
        if typ == "bool":
            exp_def = {"true": 1, "false": 0}[dv]
            if exp_def != d:
                sys.exit(f"{name}: default {d} in script, {dv} in source")
            continue
        if lo is not None and int(lo, 0) != glo:
            sys.exit(f"{name}: min {glo} in script, {lo} in source")
        if hi is not None and int(hi, 0) != ghi:
            sys.exit(f"{name}: max {ghi} in script, {hi} in source")
        if dv is not None and not dv.startswith("(int)") and int(dv, 0) != d:
            sys.exit(f"{name}: default {d} in script, {dv} in source")
    print(f"check OK: {len(decls)} globals match the source, {len(PRESETS)} presets in range")


def write_prs():
    out = ['<?xml version="1.0" encoding="utf-8"?>', "<PresetDictionary>"]
    for pname, over in PRESETS:
        vals = preset_values(over)
        out.append(f"  <Item Key={quoteattr(pname)}>")
        out.append(f"    <Preset Machine={quoteattr(MACHINE)}>")
        out.append("      <Parameters>")
        for idx, (name, _d, _lo, _hi) in enumerate(GLOBALS):
            out.append(f'        <Parameter Name={quoteattr(name)} Group="1" Index="{idx}" Track="0" Value="{vals[name]}" />')
        out.append("      </Parameters>")
        out.append("      <Attributes />")
        out.append("      <Comment></Comment>")
        out.append("    </Preset>")
        out.append("  </Item>")
    out.append("</PresetDictionary>")
    path = HERE / f"{MACHINE}.prs.xml"
    path.write_text("\n".join(out) + "\n", encoding="utf-8-sig")
    print(f"wrote {path.name}")


if __name__ == "__main__":
    check_ranges()
    if "--check" in sys.argv:
        check_source()
    else:
        check_source()
        write_prs()

# Pedal Tracker

A managed **generator** for [ReBuzz](https://github.com/wasteddesign/ReBuzz),
inspired by the BTDSys [Matilde Tracker](https://github.com/Buzztrax/buzzmachines/tree/master/Matilde):
pattern-driven sample playback with two effect columns per track, a separate
output per track, and every bit depth and sample rate the wavetable can hold.

It plays in one of two ways, chosen with the **Emulation** switch:

- **Emulation off (default): clean.** High-fidelity playback with
  interpolation up to a 32-point windowed sinc.
- **Emulation on: through a machine.** Every wave is re-recorded and played
  back through a model of a classic sampler, an Amiga or Atari computer, or a
  budget sampling keyboard, or through a converter you set up yourself.

Its **Mode** sets how patterns are read: Matilde (the default), ProTracker,
OctaMED, Scream Tracker 3, Impulse Tracker, FastTracker 1 or FastTracker 2. The
two choices are independent.

> **Status: v2.9.0.** The instrument page opens and draws in ReBuzz; its editing has been tested offline only.
> Panning, the tempo fix of 2.4.1, ringing notes, and converted FastTracker 2, Impulse Tracker and OctaMED
> songs with instruments have been checked in ReBuzz: the recordings match the offline tests.

---

## What's new in 2.9.0

- **An instrument page on the panel.** Until now only converted songs could have envelopes, ringing notes,
  holds and synth sounds. Now you can make and change them for any wave: double-click the machine and
  press **INSTRUMENTS**. See *The instrument page*.
- **Try notes** on the page's keyboard while the song is stopped, with envelopes and lists running.
- **Ready-made starting points**, and a set of waveforms for synth sounds that the page puts into an empty wave.
- Patterns and parameters are unchanged, and every mode sounds exactly as in 2.8.0.

## What's new in 2.8.0

- **OctaMED's synth and hybrid sounds**, with their volume and waveform lists, and a **hold and decay** for
  each instrument. They come with songs made by
  [Pedal ReTracker](https://github.com/thepedal/pedal-retracker) 0.7. See *OctaMED sounds*.
- **Track volumes**, as in OctaMED, also from Pedal ReTracker.
- **Two more commands in OctaMED mode:** `0E` jumps in a synth sound's waveform list, and `38` keeps a held
  note going.
- **Closer to OctaMED.** Checked tick by tick against the published player routine. These change songs that
  use them in OctaMED mode:
  - An arpeggio plays x, y, note (it was y, x, note) and moves along with a slide.
  - `0F F3` plays the note on every second tick.
  - `03` and `0F FD` never start a note, and a slide keeps its target when a new note comes.
  - `08`'s hold isn't started over by a retrigger or a late note.
  - `15` takes -16 to 15. As `FF` can't be entered, `70`-`7F` stand for -16 to -1.
  - Some low notes, and finetuned Amiga samples, move by a few cents at most.
- Every other mode sounds exactly as in 2.7.0.

## What's new in 2.7.0

- **Notes can ring on.** In Impulse Tracker mode an instrument's *new note action* now decides what the
  next note on the track does to the one before it: cut it, let it ring, let it go, or fade it.
  Duplicate checks and `S70` to `S76` work too. See *Notes that ring on*.
- **Volume ramps no longer depend on the audio buffer.** In FastTracker 2 mode and with Impulse Tracker
  instruments, a ramp could come out a few samples shorter, depending on where ReBuzz split its audio
  blocks. The difference was too small to hear, but two renders of a song weren't quite the same.
- **Impulse Tracker envelopes:** a note starts to fade one tick later after its envelope ends, and
  of two points on the same tick the first counts on that tick. Both are as in Impulse Tracker.
- Matilde, ProTracker, FastTracker 1, OctaMED and Scream Tracker 3 modes sound exactly as in 2.6.0.

## What's new in 2.6.0

- **Impulse Tracker instruments**: volume, pan and pitch or filter envelopes, with sustain loops and
  carry, fade-out, auto-vibrato, filter settings and sustain loops of samples. They come with songs
  made by [Pedal ReTracker](https://github.com/thepedal/pedal-retracker). See *Impulse Tracker instruments*.
- **S77 to S7C** pause and resume the envelopes, and the new command `1B` stands for two notes that
  ReBuzz doesn't have: `00` note cut, `01` note fade.
- **Closer to Impulse Tracker.** These change songs that use them in Impulse Tracker mode:
  - A wave number alone starts a note again that has ended. After a note cut it doesn't.
  - A portamento to another wave goes on with the new wave, unless Compatible Gxx is on. Beside a
    sample offset, the portamento jumps to that place.
  - A note delay (`SDx`) delays the row's other command too.
  - Retrigger (`Q`) leaves a note that has ended alone.
  - Tremolo runs on through new notes.
- Every other mode sounds exactly as in 2.5.0.

## What's new in 2.5.0

- **Pan**, a new last column on every track: `00` left, `80` centre, `FE` right. It works in
  every mode, and on the track's own output too.
- **Pan Commands**, a new switch: with it on, the tracker modes follow the pan commands in their
  patterns. It is off by default, so songs that hold such commands sound as before.
- **Pan Law**, a new parameter: how loud a track gets at the sides. See *Panning*.
- **FastTracker 2 instruments** now carry their pan and pan envelope as well. Load the `.xm` again to add them.
- With no pan in use, songs sound exactly as in 2.4.1.

## What's new in 2.4.1

- **Tempo changes in the tracker modes.** On a row where the tempo changes, the
  ticks now follow the new tempo. They kept the old spacing before, so slides,
  vibrato, cuts and delays on that row came early or late. Songs whose tempo
  doesn't change sound the same as before.

## What's new in 2.4.0

- **FastTracker 2 mode** for `.xm` songs: linear or Amiga periods, the volume
  column effects, a memory for each command, multi retrigger, tremor and key off.
  See *FastTracker 2 commands*.
- **Volume envelopes, fade-out and auto-vibrato** for each wave, loaded from the
  `.xm` with the right-click menu and saved with the song.
- **FastTracker 1 mode** for multichannel `.mod` files: ProTracker's commands
  without its limits on low and high notes.
- **FT Options**, a new parameter: Linear or Amiga periods, as in the module.
- **ProTracker arpeggio** takes its notes from the original period table, so a few
  of them change by up to 6 cents.
- The project file of the headless tests didn't load. It does now.

## What's new in 2.3.0

- **Impulse Tracker mode**, with linear slides, a memory for each command,
  channel volume, and the resonant filter (`Zxx`) on every track. See
  *Impulse Tracker commands*.
- **IT Options**, a new parameter, matches the song settings Linear Slides, Old
  Effects and Compatible Gxx.
- **Cleaner loops in the tracker modes.** A loop that runs to the end of its wave no
  longer has a small notch where it joins. Matilde mode is unchanged.

## What's new in 2.2.0

- **A new panel, with a face for every machine.** The 25 models and clean playback
  each have their own colours, and the controls change shape with the kind of
  machine: turned knobs and a glass display on the racks, long faders and pads on
  the drum machines, a wide display over a keyboard, desktop windows for the
  computers, fat coloured knobs on the toys, and a signal-flow drawing for Custom.
- **The machine list is always in view**, laid out like a tracker pattern. Click a
  machine to play through it. *Clean* turns the emulation off.
- **Interpolation is on the panel**, on the Clean page.
- The sound and the parameters are unchanged.

## What's new in 2.1.0

- **Scream Tracker 3 mode.** The commands are its letters by number (`01` = A ...
  `1A` = Z), with its finer slides, shared command memory, tremor and retrigger
  with volume. See *Scream Tracker 3 commands*.
- **No more tick at note changes with Emulation on.** On models whose
  output stage saturates (most samplers, but not the Amigas), each new note began
  with one odd sample and a small level shift that faded out.
  Existing songs with those models change by only that much.

## What's new in 2.0.0

- **ProTracker and OctaMED modes.** A new **Mode** parameter changes the effect
  commands, the volume scale (00-40, linear) and the timing: each row is split
  into **Speed** ticks, and effects run on every tick. Old songs open in Matilde
  mode and play as before. See *The tracker modes*.
- **Amiga rate "as the wave".** On the Amiga models, Rate can now leave each
  sample at its own rate, as a tracker module does. Samples that came from a
  module then play back byte for byte, without an extra resampling.
- **Instant retrigger.** In the new modes, **Retrigger** can cut straight to the
  new note, as the Amiga does, instead of fading the old one for 64 samples.
- MODE and RETRIG are on the panel's title bar, and Mode is on the right-click menu.

## What's new in 1.8.2

- **Long samples are ready in time.** With Emulation on, the waves used in this
  machine's patterns are converted in the background when a song loads, when
  Emulation is turned on, and on Play. Before, a wave over 65,536 samples was
  only converted when it was first played, so that note started clean.
- **Song renders always convert first.** The recorder's Render functions run
  faster than real time, so every wave is now converted before its note plays.
- **No late start.** If a note still has to start clean, it starts on time. It
  could be a few milliseconds late when it followed another note.
- **Amiga top rate corrected to 28.84 kHz** (it was the NTSC figure, 28.87 kHz, on
  a PAL clock, and played 1.8 cents flat). Saved songs pick up the new rate.

## What's new in 1.8.1

- **Amiga models with a single track play centred.** The hard-pan variants put
  track 1 on the left, so a song with one tracker per channel came out on the
  left only. With two or more tracks, hard panning works as before.

## What's new in 1.8.0

- **Sampler emulation**, from Pedal Tracker DAC 1.2.0: 24 machine models, the
  Custom converter, the panel and 53 presets. It is off by default, so
  existing Pedal Tracker songs sound as they did.
- **Emulation can be switched while notes sound.** Each voice crossfades over
  10 ms, so you can automate the switch from a pattern.
- **Nothing extra runs while it is off.** The background recording thread
  starts the first time Emulation is turned on.
- **A long wave joins the emulation mid-note.** The first note on a wave over
  65,536 samples starts clean, then crossfades to the machine as soon as the
  wave has been re-recorded. In Pedal Tracker DAC it stayed clean to its end.
- **The Amiga 500 and 1200 models no longer saturate by themselves.** The real
  output stage doesn't. Grit still adds saturation. Songs that use these two
  models sound a little cleaner than in Pedal Tracker DAC.
- **Double-click now opens the panel.** The parameter window is on the
  right-click menu (**Parameters**).
- The licence is now GPL-3.0-or-later.

### Opening older songs

- **Pedal Tracker songs** open with Emulation off. This version has more global
  parameters than 1.7.3, so use **ReBuzz build 1850 or later**. Earlier builds
  can put pattern columns on the wrong parameter, or fail to load the song.
- **Pedal Tracker DAC songs** can be moved over with
  `tools/convert_dac_song.py`. It writes a copy of each `.bmxml` song that uses
  Pedal Tracker instead, and leaves the original alone:

  ```powershell
  python tools\convert_dac_song.py "C:\Songs\My Song.bmxml"
  ```

  Save a `.bmx` song as `.bmxml` first. Pedal Tracker DAC can stay installed
  next to this machine.

---

# Tracker

## Pattern columns (per track)

| Column | Range | Default | Notes |
|---|---|---|---|
| **Note** | C-0 … B-9 | (none) | piano keyboard input; `NOTE-OFF` ends the voice |
| **Wave** | 0 … 200 | 0 = no change | wavetable slot selector with `↑↓` navigation |
| **Volume** | 00 … FE | 80 = unity | per-track gain, logarithmic scale (amplitude = (v/128)²); 0xFF = no change |
| **Cmd** | 00 … FE | 0 | first effect command |
| **Arg** | 00 … FE | 0 | argument for first effect |
| **Cmd2** | 00 … FE | 0 | second effect command (runs alongside the first) |
| **Arg2** | 00 … FE | 0 | argument for second effect |
| **Pan** | 00 … FE | 80 = centre | stays until it is changed; see *Panning* |

The two effect columns run independently every row, so any two compatible
effects can be combined — e.g. `04` vibrato in column 1 with `0A` volume slide
in column 2 gives a tremolo-vibrato chord stab. If both columns set the same
continuous-state effect (two `04`s) the second-column settings win. If both
columns apply pitch deltas (e.g. `01` and `02`) they accumulate on `CurrentMidi`
additively. Portamento and vibrato auto-cancel only when the relevant command
is missing from *both* columns.

## Effect commands

The Cmd / Arg columns dispatch tracker-style effect commands. The Cmd column
holds the command number and Arg the argument byte — entering `0000` clears
any active effect on that voice.

Continuous effects (pitch slides, portamento, vibrato, volume slide) persist
across rows until replaced or cleared. One-shot effects (sample offset, set
volume) apply only on the row they appear on.

| Cmd | Arg | Effect | Implemented |
|---|---|---|---|
| `01` | `xx` | Pitch slide **up**, `xx` in 1/16-semitone units per row (16 = 1 semi/row) | ✅ |
| `02` | `xx` | Pitch slide **down**, same scale | ✅ |
| `03` | `xx` | Tone portamento — slide pitch toward note column at `xx`/16 semi/row | ✅ |
| `04` | `xy` | Vibrato — `x` speed (0–F), `y` depth (0–F, ~12.5¢ per unit) | ✅ |
| `09` | `xx` | Sample offset — start at `xx`/256 of the way through the sample (Matilde semantics: 80 = midpoint, 40 = 25 %, etc). No argument starts at the end. | ✅ |
| `0A` | `xy` | Volume slide — `x` up rate, `y` down rate per row (units of 1/64) | ✅ |
| `0C` | `xx` | Set volume — `0x80 = unity`, `0x00 = silent`, `0xFE ≈ 3.94× boost` (logarithmic, same scale as Volume column) | ✅ |
| `0E` | `1x` | Fine pitch slide up — `x` in 1/256 semitone units (one-shot) | ✅ |
| `0E` | `2x` | Fine pitch slide down — same scale | ✅ |
| `0E` | `9x` | Retrigger every `x` ticks while voice is sustaining | ✅ |
| `0E` | `Ax` | Fine volume slide up — `x` in units of 1/64 (one-shot) | ✅ |
| `0E` | `Bx` | Fine volume slide down — same scale | ✅ |
| `0E` | `Cx` | Note cut after `x` ticks (0EC0 = cut immediately) | ✅ |
| `0E` | `Dx` | Note delay — defer the trigger by `x` ticks | ✅ |

### Effect details

**`03` tone portamento** uses the note column as the *target*, not as a
re-trigger: a row with `C-5` and `0301` slides the current pitch up toward
C-5 at 1/16 semitone per row. A subsequent row with `0300` (or just `03`
with no argument) keeps sliding at the previously-set speed. To cancel the
slide before it reaches the target, set the effect to `0000`.

**`04` vibrato** modulates pitch sinusoidally around the *current* pitch.
The high nibble of the argument is speed (LFO rate), the low nibble is
depth. Either nibble being zero preserves its previous value, so `0407`
sets depth to 7 keeping speed, then `0480` sets speed to 8 keeping depth.
Vibrato auto-cancels on note re-trigger and when a different effect command
takes over.

**`0A` volume slide**: the high nibble adds to volume each row, the low
nibble subtracts. Up wins if both are non-zero. Volume is clamped to
`[0, 2.0]` (allowing modest overdrive past unity).

**`0E` extended commands** are sub-coded into the argument byte, with the
high nibble selecting the sub-command. Fine pitch slides (`1x`, `2x`) and
fine volume slides (`Ax`, `Bx`) are one-shot per-row variants of `01`/`02`/`0A`
at much finer resolution. Note cut (`Cx`), delay (`Dx`) and retrigger (`9x`)
are sub-tick-scheduled — they fire at exact sample positions inside the row,
not just at row boundaries. Note delay reuses the same anti-click envelope
as a normal trigger, so a delayed note on top of a still-sustaining voice
remains click-free.

## The tracker modes

The tables above describe Matilde mode. In the other modes:

- **Timing.** A row lasts one ReBuzz tick and is split into **Speed** ticks.
  A module's line at tempo 125 and speed 6 is BPM 125, TPB 4, Speed 6. At speed 3
  use TPB 8 and Speed 3.
- **Volume** is 00-40 and linear. A wave number sets it from the wave's own volume;
  the Volume column and volume commands then replace it.
- **Pitch** moves in Amiga periods (PAL), so slides, vibrato and portamento bend
  by the amounts written in the module. (Impulse Tracker and FastTracker 2 normally
  use linear slides instead.) A wave too fast for the Amiga is handled as
  if it were octaves lower: in tune, with usable slides.
- **Commands last for one row.** `00` with an argument is an arpeggio.
- **Both effect columns work together**, so one row can hold two commands.
- **An argument of FF can't be entered** (columns stop at FE). Write `9FF` as `9FE`,
  OctaMED's `FFF` as a note-off, and `DFF` as `DEF` in
  Scream Tracker 3 and Impulse Tracker modes.
- **Song-wide commands do nothing here:** tempo, jumps, breaks and pattern loops
  belong to ReBuzz's sequencer. A speed command changes only this machine, until
  the next one, until the Speed parameter moves, or until Play is pressed again.

### ProTracker commands

| Cmd | Effect |
|---|---|
| `00 xy` | Arpeggio: note, +x, +y semitones |
| `01 xx` / `02 xx` | Slide up / down |
| `03 xx` | Tone portamento to the note (`00` = last speed) |
| `04 xy` | Vibrato, speed x, depth y |
| `05 xy` / `06 xy` | Portamento / vibrato with a volume slide |
| `07 xy` | Tremolo |
| `09 xx` | Start at sample xx * 256 (`00` = last offset) |
| `0A xy` | Volume slide, x up or y down |
| `0C xx` | Set volume, 00-40 |
| `0E 1x` / `0E 2x` | Fine slide up / down |
| `0E 4x` / `0E 7x` | Vibrato / tremolo waveform |
| `0E 5x` | Finetune |
| `0E 9x` | Retrigger every x ticks |
| `0E Ax` / `0E Bx` | Fine volume up / down |
| `0E Cx` / `0E Dx` | Cut / delay the note, x ticks |
| `0F xx` | Speed, 01-1F |

Not supported: `08`, `0B`, `0D`, `0E 0x`, `3x`, `6x`, `8x`, `Ex`, `Fx`, and `0F 20` and up.

### OctaMED commands

| Cmd | Effect |
|---|---|
| `00 xy` | Arpeggio: +x, +y, note |
| `01 xx` / `02 xx` | Slide up / down |
| `03 xx` | Portamento to the note |
| `04 xy` / `14 xy` | Vibrato / vibrato at ProTracker depth |
| `05 xy` / `06 xy` | Portamento / vibrato with a volume slide |
| `07 xy` | Tremolo |
| `08 xy` | Decay x, hold y ticks |
| `09 xx` | Ticks per row (`00` = 32) |
| `0A xy` / `0D xy` | Volume slide |
| `0C xx` | Set volume (decimal or hex, see below); 80-C0 is always hex |
| `0E xx` | Synth sound: jump to line xx of its waveform list |
| `0F F1` / `F2` / `F3` | Play twice / delay to tick 3 / play on every second tick (three times at speed 6) |
| `0F FD` / `FE` | Change pitch without a new note / stop the note |
| `11 xx` / `12 xx` | Slide up / down once |
| `13 xx` | Raise the pitch on the first three ticks |
| `15 xx` | Finetune, F8-07; `7F` is -1, as `FF` can't be entered |
| `18 xx` | Cut the note at tick xx |
| `19 xx` | Start at sample xx * 256 |
| `1A xx` / `1B xx` | Volume up / down once |
| `1F xy` | Delay x ticks, then retrigger every y |
| `38` | Not OctaMED's own: a held note's time doesn't run on this row |

Not supported: tempo and the other `0F` commands, `0B`, `10`, `16`, `1C`-`1E`.

**MED Options** matches the module's settings: whether `0C` is decimal (OctaMED's
default) or hex, and whether slides also run on the first tick (OctaMED) or skip
it (as ProTracker does).

#### OctaMED sounds

These settings belong to a wave and are saved with the song. Pedal ReTracker puts them there, or you do,
on *The instrument page*. They only work in OctaMED mode.

- **Hold and decay.** The note is let go after so many ticks, then fades by the decay on each tick, or
  stops at once if that is 0. The wave number without a note adds a row, and `08` replaces both for one note.
- **Holding on.** In OctaMED a note stays held when the *next* line has its instrument number and no note.
  A machine in ReBuzz can't look ahead, so Pedal ReTracker writes `38` on the rows where it matters.
- **Synth sounds** run two lists while a note plays: one for the volume (steps, slides, a waveform as the
  envelope), one for the waveform (changes, vibrato, arpeggio, pitch slides). Tremolo does nothing to them.
- **Hybrid sounds** start with a sample, and the waveform list can change to a waveform.

### Scream Tracker 3 commands

| Cmd | | Effect |
|---|---|---|
| `01 xx` | A | Ticks per row |
| `04 xy` | D | Volume slide: `x0` up, `0y` down, `xF` fine up, `Fy` fine down |
| `05 xx` / `06 xx` | E / F | Slide down / up. `Fx` = fine, `Ex` = extra fine |
| `07 xx` | G | Tone portamento to the note |
| `08 xy` / `15 xy` | H / U | Vibrato / fine vibrato |
| `09 xy` | I | Tremor: x+1 ticks on, y+1 ticks off |
| `0A xy` | J | Arpeggio: note, +x, +y |
| `0B xy` / `0C xy` | K / L | Vibrato / portamento with a volume slide |
| `0F xx` | O | Start at sample xx * 256. Past the end of an unlooped wave: silence |
| `11 xy` | Q | Retrigger every y ticks, changing the volume by x |
| `12 xy` | R | Tremolo |
| `13 2x` | S2 | Finetune |
| `13 3x` / `13 4x` | S3 / S4 | Vibrato / tremolo waveform |
| `13 Cx` / `13 Dx` | SC / SD | Cut the note / delay the row, x ticks |

`00` as the argument repeats the last one. As in Scream Tracker, D, E, F, I, J, K, L,
Q, R and S share one memory; G, O and H/U have their own.

Not supported: B, C, T, V (song-wide), S1, SA, SB, SE, SF, M, N, P, W, Y and Z.

### Impulse Tracker commands

As in Scream Tracker 3 mode, commands are letters by number. The differences:

| Cmd | | Effect |
|---|---|---|
| `04 xy` | D | As in Scream Tracker 3, but two digits together (`D24`) do nothing |
| `05 xx` / `06 xx` | E / F | Slides in 1/16 semitones. `Fx` = fine, `Ex` = 1/64 semitones |
| `09 xy` | I | Tremor: x ticks on, y ticks off |
| `0D xx` | M | Channel volume, 00-40, on top of the note's volume |
| `0E xy` | N | Channel volume slide |
| `0F xx` | O | Past the end of the wave: ignored (silent with Old Effects) |
| `11 xy` | Q | The count runs on from row to row until a new note |
| `13 1x` | S1 | Glissando: portamento moves in semitones |
| `13 Ax` | SA | Adds x * 65536 to sample offsets |
| `13 Cx` / `13 Dx` | SC / SD | Cut / delay. `C0` and `D0` count as 1 tick |
| `13 7x` | S7 | `0` / `1` / `2` cut / let go / fade the track's ringing notes. `3` to `6`: the next note cuts this one / leaves it ringing / lets it go / fades it. `7` / `8` pause / resume the volume envelope, `9` / `A` the pan, `B` / `C` the pitch or filter |
| `1A xx` | Z | Filter: `00`-`7F` cutoff, `80`-`8F` resonance. `7F` with no resonance is off |
| `1B 00` / `1B 01` | | Note cut / note fade |

A, G, H, J, K, L, R, U, S3 and S4 are as in Scream Tracker 3. Vibrato and tremolo
also run on the first tick, unless Old Effects is on. A `00` argument repeats that
command's own last one: D, K and L share a memory, and so do E, F and G (G has its
own with Compatible Gxx).

**Volume column effects** go in the second command column. **IT Options** should match
the module: linear or Amiga slides, Old Effects, and Compatible Gxx.

Not supported: B, C, T, V, W (song-wide), S9 (surround), S6, SB, SE and SF.

#### Impulse Tracker instruments

These settings belong to a wave and are saved with the song. Pedal ReTracker puts them there, or
you do, on *The instrument page*. A wave without them plays as it always did, and a note-off stops it.

- A **note-off** lets go of the envelopes' sustain and of the sample's sustain loop. The note
  fades if it has no volume envelope, if that envelope loops, or once the envelope has ended.
- A **note** starts the envelopes over, with or without a wave number. With carry they go on
  where they were, unless the last note was let go.
- A **wave number alone** after a note-off starts the envelopes over if Old Effects is on.
  Beside a portamento, Compatible Gxx decides instead.
- The **filter envelope** scales the cutoff of `Zxx` or of the instrument.
- Volumes move in small steps between ticks, as in FastTracker 2 mode.

#### Notes that ring on

An instrument's new note action says what happens to its note when the next one starts on the
same track. Unless that is *cut*, the old note leaves the track and rings on: it keeps its
envelopes, filter and pan, and the track's commands no longer reach it. It is still heard through
its track's output and mute.

- With a **duplicate check**, a new note first cuts, lets go or fades those ringing notes of its
  track that have the same note, sample or instrument.
- A portamento goes on with the note that is playing, so nothing rings on.
- `S73` to `S76` change the action for the note that is playing, `S70` to `S72` act on all of the
  track's ringing notes.
- The machine holds up to 64 ringing notes. Past that, the oldest one makes room.

### FastTracker 1 commands

The same as in ProTracker mode, with two differences: notes and slides can go below
C-1 and above B-3 (down to period 28), and vibrato and tremolo carry on smoothly
from row to row. Use this mode for `.mod` files with 6, 8 or more channels.

### FastTracker 2 commands

`00` to `0F` have the module's own numbers. Letters are counted on from there, so
G is `10` and X is `21`.

| Cmd | | Effect |
|---|---|---|
| `00 xy` | 0 | Arpeggio. It counts down from the end of the row, as in FastTracker |
| `01 xx` / `02 xx` | 1 / 2 | Slide up / down, in 1/16 semitones a tick |
| `03 xx` | 3 | Tone portamento |
| `04 xy` | 4 | Vibrato: speed x, depth y |
| `05 xy` / `06 xy` | 5 / 6 | Portamento / vibrato, with a volume slide |
| `07 xy` | 7 | Tremolo |
| `09 xx` | 9 | Sample offset. Past the end of the wave: silent |
| `0A xy` | A | Volume slide |
| `0C xx` | C | Volume, 00-40 |
| `0E 1x` / `0E 2x` | E1 / E2 | Fine slide up / down |
| `0E 3x` | E3 | Glissando: portamento moves in semitones |
| `0E 4x` / `0E 7x` | E4 / E7 | Vibrato / tremolo wave |
| `0E 5x` | E5 | Finetune for the note on this row |
| `0E 9x` | E9 | Retrigger every x ticks |
| `0E Ax` / `0E Bx` | EA / EB | Fine volume up / down |
| `0E Cx` / `0E Dx` | EC / ED | Cut / delay |
| `0F xx` | F | Speed, 01-1F |
| `14 xx` | K | Key off at tick x |
| `15 xx` | L | Envelope position |
| `1B xy` | R | Retrigger every y ticks, with volume change x |
| `1D xy` | T | Tremor: x + 1 ticks on, y + 1 off |
| `21 1x` / `21 2x` | X1 / X2 | Extra fine slide, in 1/64 semitones |

The **Volume** column takes the module's volume column as it is:

| Volume | Effect |
|---|---|
| `00`-`40` | Volume |
| `6x` / `7x` | Volume slide down / up |
| `8x` / `9x` | Fine volume down / up |
| `Ax` / `Bx` | Vibrato speed / vibrato with depth x |
| `Fx` | Tone portamento, 16 times faster than command 3 |

A command byte plus volume byte is all an `.xm` row holds, so the second command
column is spare.

**Instruments.** With Mode on FastTracker 2, right-click the machine and choose
**Load instrument envelopes from an .xm file...**. It reads each instrument's volume
and pan envelopes, pan, fade-out and auto-vibrato, and gives them to the wave with the same number
(instrument 5 to wave 5). It doesn't load the samples. ReBuzz saves the settings with
the song. Without an envelope, a note-off cuts the note, as in FastTracker. *The instrument page* can
change them, or make new ones.

**FT Options** should match the module: Linear or Amiga periods.

**Where players differ.** The rules here follow the published C port of FastTracker
2.09's own player, so a few details differ from OpenMPT:

- Vibrato holds its last pitch on the first tick of the next row.
- The volume that tremolo or tremor leaves behind stays until something sets the
  volume. The pitch left by volume column vibrato or by glissando stays the same way.
- Vibrato and tremolo restart with a wave number, not with a note alone.
- `R` starts counting again at a new wave number, and `R6` leaves 11/16 of the volume.
- Finetunes are played in 1/16 semitones.

One thing is not as in FastTracker: a portamento on a track that hasn't played yet
starts the note.

Not supported: more than one sample per instrument (give each
its own wave), G and H (global volume), and B, D, E6, EE and tempo (song-wide).

## The instrument page

Double-click the machine and press **INSTRUMENTS** in the title row. The list on the left shows the song's
waves; `XM`, `IT` or `MED` beside one says which kind of settings it has. The settings belong to a wave
in this machine and are saved with the song. In a pattern, the wave number brings them along.

Instruments work in Impulse Tracker, FastTracker 2 and OctaMED modes. In the others the page offers to
change the mode. That also changes how the patterns' commands and volumes are read, so it is best done first.

| | |
|---|---|
| **START WITH...** | a pluck, pad, organ, strings and others, to change from there |
| **COPY / PASTE** | to another wave, also in another Pedal Tracker (`Ctrl+C`, `Ctrl+V`) |
| **UNDO / REDO** | the last 200 changes (`Ctrl+Z`, `Ctrl+Y`) |
| **Envelopes** | Drag the points. A double-click adds one, a right-click takes it away, the arrow keys move the chosen one. The wheel makes the whole envelope longer or shorter. Drag the flags above it (sustain) and below it (loop) to other points. |
| **Bars** | Drag sideways, with `Shift` for small steps, or use the wheel. A double-click brings back the usual value. |
| **TRY IT** | Click the keys, or play `Z S X D C ...` and `Q 2 W 3 E ...`. The wheel over the keys changes the octave. |

- Changes are heard from the next note; one that already sounds keeps its settings.
- Try notes play on track 1, with its mute and pan, while the song is stopped.
- Pan settings need the **Pan Commands** parameter, and the page has a button for it.
- Settings made for one mode do nothing in another. The page can change them to the current mode's kind.

**Synth sounds** (OctaMED mode). **NEW SYNTH WAVEFORMS** fills the first empty wave with twelve short waveforms:
`00` to `05` from a sine to a bright saw, `06` a square, `07` and `08` pulses, `09` a triangle, `0A` an organ and `0B` a swell to
use as an envelope. Any wave of your own can be cut into waveforms of one length instead.

In the two lists, type hex digits on a line to change it: `F1` and the like turn it into a command, and the digits after
that are its argument. `Insert`, `Delete` and `Enter` add a line, remove it, and list the commands. Jumps to later lines
move along, but not the `0E` commands in your patterns. `Esc` gives the computer's keyboard back to the notes.

## Panning

The **Pan** column places a track from `00` (left) through `80` (centre) to `FE` (right), and it
stays there. Its value in the parameter window is where the track starts.

**Pan Law** sets the level at the sides. The centre is the same in all three:

| Pan Law | Hard left or right | Use |
|---|---|---|
| Balance | as loud as in the centre | the default; a panned track is never louder |
| Constant power | +3 dB | FastTracker 2 songs |
| Linear | +6 dB | Scream Tracker 3, Impulse Tracker and `.mod` songs |

With **Pan Commands** on, the tracker modes also follow these:

| Mode | Commands |
|---|---|
| ProTracker, FastTracker 1 | `08 xx`, `0E 8x` |
| OctaMED | `2E xx`: `F0` left, `00` centre, `10` right |
| Scream Tracker 3 | `13 8x` (S8x), `18 xx` (Xxx, `00`-`80`; `A4`, surround, plays in the centre) |
| Impulse Tracker | `13 8x`, `18 xx` (`00`-`FE`), `10 xy` slide, `19 xy` panbrello, `13 5x` its wave |
| FastTracker 2 | `08 xx`, `19 xy` slide, volume column `Cx` `Dx` `Ex`, and each instrument's pan and pan envelope |

A pan change under a sounding note takes 64 samples for a full side; with Retrigger at Instant it
is immediate. A new note always starts at its own place. A stereo wave is balanced, not moved.

FastTracker's oddities are kept: `D0` in the volume column jumps to the left, and a pan envelope
that waits at its sustain point stays there after the key-off.

## Outputs, mutes and import

- **Outputs:** Master, plus one stereo output per track (Track 1 ... 16). Master
  volume only affects the Master output.
- **Mutes:** *Mute* and *Mute Track 1-16* fade over *Mute Inertia* while the
  machine keeps running, so muted trackers stay in time.
- **Import:** the right-click menu can copy the patterns of a Matilde Tracker,
  Pedal Tracker or Pedal Tracker DAC in the song. This replaces the patterns in
  this machine.

## Clean playback: interpolation

| Mode | Taps | Cost (rel.) | Best for |
|---|---|---|---|
| **None** | 1 | 1× | Chiptune / glitch / SID-style |
| **Linear** | 2 | 2× | Drums / general-purpose at engine SR ≈ source SR |
| **Cubic** *(default)* | 4 | 4× | Catmull-Rom; great all-rounder |
| **B-Spline** | 4 | 4× | Smoother, slightly low-pass — good for pads |
| **Sinc 16** | 16 | 16× | Polyphase windowed sinc, Blackman-Harris — high quality |
| **Sinc 32** | 32 | 32× | Mastering quality, near-ideal anti-aliasing |

The two sinc filterbanks are precomputed at construction (4096 fractional
phases × N taps) so playback is a fixed dot-product per output sample with
no transcendental calls on the audio thread.

### Why this is "best possible"

A 32-tap windowed sinc with a Blackman-Harris window yields about 92 dB of
sidelobe rejection and a flat passband to ~95% of Nyquist. Stop-band aliasing
products lie below the noise floor of any 16-bit mix, so for practical purposes
this is the upper limit of what real-time sample playback can deliver. Going
to 64 or 128 taps gives diminishing returns audible only in null tests.

---

# Sampler emulation

Everything below applies only while **Emulation** is on. Switch it in the panel, on
the right-click menu, or from a pattern.

## The models

| Model | Year | Converter | Playback | Filters |
|---|---|---|---|---|
| **Akai S900** | 1986 | 12-bit linear, 7.5-40 kHz | variable clock | 6-pole output filter tracking the clock |
| **Akai S950** | 1988 | 12-bit linear, 7.5-48 kHz | variable clock | 6-pole Butterworth tracking the clock, soft saturation |
| **Akai S1000** | 1988 | 16-bit, 44.1 / 22.05 kHz | interpolated, fixed 44.1 kHz | 18 dB digital filter |
| **Akai S3000** | 1993 | 16-bit, 64x oversampled ADC | interpolated, fixed 44.1 kHz | 12 dB resonant digital filter |
| **E-mu SP-1200** | 1987 | 12-bit linear, 26.04 kHz | drop-sample, fixed 26.04 kHz | per channel: 1-2 SSM2044 dynamic, 3-6 fixed, 7-8 raw |
| **E-mu Emax** | 1986 | 12-bit companded to 8-bit, up to 42 kHz | variable clock (inferred) | analogue resonant 4-pole |
| **E-mu Emax II** | 1989 | 16-bit, 20-39 kHz | fixed-rate playback (39 kHz assumed) | 24 dB resonant digital filter |
| **E-mu Emulator III** | 1987 | 16-bit stereo, 44.1 / 33.3 kHz | variable clock (inferred) | CEM3387 3-pole + resonant 4-pole |
| **Akai MPC60** | 1988 | 40 kHz, non-linear 12-bit storage | fixed 40 kHz, linear (assumed) | 18 kHz response |
| **Akai MPC3000** | 1994 | 16-bit stereo, 44.1 kHz | fixed 44.1 kHz, linear (assumed) | 12 dB resonant filter |
| **Ensoniq EPS** | 1988 | 13-bit, 6.25-52 kHz | fixed engine rate set by voice count | non-resonant digital filter |
| **Ensoniq ASR-10** | 1992 | 16-bit stereo, sigma-delta | fixed 29.76 or 44.1 kHz system rate | non-resonant digital filter |
| **Roland S-550** | 1987 | 12-bit, 30 / 15 kHz | fixed 30 kHz, linear (assumed) | 14.5 kHz LC output filter, digital TVF |
| **Roland S-760** | 1994 | 16-bit stereo, 16-48 kHz | interpolated, fixed 44.1 / 48 kHz | resonant TVF |
| **Casio FZ-1** | 1987 | 16-bit, 36 / 18 / 9 kHz | linear interpolation, or drop-sample | digital filter |

### The computers

| Model | Year | Converter | Playback | Filters |
|---|---|---|---|---|
| **Commodore Amiga 500** | 1987 | 8-bit, 28.8 / 22.2 / 16.6 / 8.3 kHz | Paula: variable clock on the PAL period grid (3.546895 MHz / period, period 113 or more), 64-step volume, channels hard-panned L R R L | fixed 4.9 kHz 1-pole RC, plus the switchable 3.3 kHz 2-pole LED filter |
| **Commodore Amiga 1200** | 1992 | as the A500 | as the A500 | no fixed filter (brighter), LED filter switchable |
| **Atari ST (YM2149)** | 1985 | the YM2149 sound chip used as a DAC, 5-20 kHz software replay | drop-sample at the replay rate | none; the sound is in the chip's logarithmic volume steps |
| **Atari STE (DMA)** | 1989 | 8-bit stereo, 50 / 25 / 12.5 / 6.25 kHz | DMA at a fixed rate: drop-sample, or a tracker's interpolating replay | 4-pole at 40 % of the DMA rate, then a 16 kHz 2-pole |

These model the **hardware path**, the way a tracker on the machine played
your samples. The Amiga's pitch is quantised to Paula's integer periods (a note
can be a few cents off, as on the real machine) and every track's volume lands
on one of Paula's 64 steps. The ST plays each sample through the YM2149's
volume register, as the ST trackers and demos did: the single-channel mode
gives 16 logarithmic levels (very lo-fi), and the three-channel table sums all
three channels for about 7-8 bits of usable resolution.

### Budget samplers

| Model | Year | Converter | Playback | Filters |
|---|---|---|---|---|
| **Casio SK-1 / SK-8** | 1985 | 8-bit, 9.38 kHz, no input filter | variable clock (inferred) | ~4 kHz melody filter (assumed 2-pole); bypass-mod variant |
| **Yamaha VSS-30** | 1987 | 8-bit, 16 or 9 kHz (YM2416) | variable clock (assumed) | gentle output roll-off (assumed); built-in fuzz variant |
| **Ensoniq Mirage** | 1984 | 8-bit, 10-33 kHz | ES5503 drop-sample at a fixed 29.4 kHz scan (38.5 kHz variant) | CEM3328 resonant 4-pole per voice |
| **Akai S01** | 1992 | 16-bit, fixed 32 kHz, 8x oversampled input | interpolated, fixed 32 kHz (assumed) | output filter (assumed) |
| **Boss SP-202 Dr. Sample** | 1998 | 16-bit stereo, 31.25 / 15.63 / 7.81 / 3.91 kHz | fixed 31.25 kHz, drop-sample or interpolated (assumed) | output filter (assumed) |

The SK-1, SK-5, SK-8 and SK-10 all sample the same way (8-bit, 9.38 kHz), so
one model covers them. With no input filter, anything above 4.7 kHz folds
back down when it is recorded, which is a big part of the SK sound. The
**Filter bypass mod** variant removes the melody filter, as the well-known
circuit mod does, so the playback images come through too. On the SP-202, the
Lo-Fi grades are held on the 31.25 kHz output, so Lo-Fi 2 adds a strong
staircase on top of the 3.9 kHz bandwidth.

**How faithful is it?** Each model follows the machine's published
specifications, period reviews, service notes and later analysis (see
*Sources*). Some things the sources don't record. The most common gap is how a
machine changed pitch. Others are exact filter orders and corner frequencies,
the SP-1200's fixed filter corners, and the EPS rate list. For those, the model
makes a stated assumption. The table marks these *inferred* or *assumed*, and
the **Notes** box on the panel says so for each machine. Nothing was measured
from a real unit, so these are informed models, not circuit captures.

## Character controls

| Control | What it does |
|---|---|
| **Rate** | The machine's sample rate. On the Amigas it can also be *as the wave* (value 1): no resampling and no input filter, up to 28.8 kHz. It steps through the machine's own rates, or sweeps its range on the S900/S950. Double-click returns to the machine's default. |
| **Tone** | The machine's filter, up to two octaves either side of where the machine sets it. On machines without a voice filter it moves the output filter. |
| **Reso** | Extra resonance on machines with a resonant filter (the knob is dimmed otherwise). |
| **Grit** | Up to +9 dB more into the converter, so it clips sooner (the SP-1200's input stage saturates first), plus a harder output stage. |
| **Age** | Worn hardware: more hiss and clock jitter. |
| **Variant** | A machine-specific option. SP-1200: per-channel filters / all dynamic / all unfiltered. EPS: the 20, 16 or 12-voice engine rate. ASR-10: 30 or 44.1 kHz system. FZ-1: linear or drop-sample (the cross-time trick). Amiga: LED filter off or on, hard-panned or centred. Atari ST: three-channel table or single channel. Atari STE: drop-sample or interpolating replay. Casio SK: stock melody filter or bypass mod. VSS-30: clean or fuzz. Mirage: 29.4 or 38.5 kHz scan. SP-202: drop-sample or interpolated. |
| **Stereo** | Keep stereo waves stereo on machines that sampled in mono. |
| **Dry/Wet**, **DAC Level** | Blend with clean playback, and the level after the machine. |

**SP-1200 channels.** Tracks 1-16 map onto the eight SP-1200 channels twice.
Tracks 1-2 (and 9-10) go through the dynamic SSM2044 filters, 3-6 (11-14)
through the fixed pairs, and 7-8 (15-16) unfiltered. Put kicks and basses on
1-2, and hats you want raw and aliased on 7-8.

**Amiga channels.** Paula had four channels, two on each side. With a
hard-pan variant, tracks 1-16 cycle through them: tracks 1 and 4 (5 and 8, and
so on) go left, 2 and 3 right, as a ProTracker module plays. A Pedal Tracker with
only **one track** always plays centred, so a song with one tracker per channel is
placed by its connection panning. The centred
variants put every track in the middle. **Tone** moves the LED filter on the
LED variants and the fixed filter otherwise.

**Custom** shows every converter setting (Recording / ADC and Reconstruction / DAC).
They are described below.

## How the engine works

```
wave -> [ ADC: gain > pre-emphasis > input filter > sample at the machine rate
               > clip at full scale > quantise (round / truncate / mu-law / A-law, dither) ]
     -> device memory (one image per layer, rebuilt when a Recording setting changes)
     -> [ DAC: clocked hold (variable or fixed clock) > jitter > noise
               > reconstruction filter > de-emphasis ] -> VCA (volume x envelope)
     -> drive -> level -> (dry/wet with clean playback) -> track out / master
```

**Recording / ADC** happens once per layer, in the background. Short layers
(up to 65,536 samples) are re-recorded the moment they are first used, so the
first note already goes through the converter. When a Recording knob moves, a
background thread re-records every cached layer. Notes keep playing the old
image until the new one is ready, then change over. Dragging a knob coalesces
into one final rebuild.

**Reconstruction / DAC** runs live, per voice:

- **Variable clock.** Each voice has its own DAC clock, and the note's pitch
  sets its rate. Every stored sample is held until the next clock (zero-order
  hold), so the images move with the pitch. This is how samplers that pitched
  by changing the clock behaved.
- **Fixed Drop.** One free-running clock at the machine rate, shared by all
  voices. Pitch comes from repeating or skipping stored samples (drop-sample),
  which gives a gritty, pitch-dependent distortion.
- **Fixed Linear.** The same fixed clock, with linear interpolation between
  stored samples. It is smoother, but you still hear the fixed-clock images.

Each held step is drawn as a **band-limited step** (BLEP: a 64-tap
Kaiser-windowed sinc integral). The staircase and every image it makes below
the engine's Nyquist frequency come out as the hardware made them. The extra
aliasing that a naive staircase at the engine rate would add does not appear.
After the DAC come clock **jitter** (it moves the steps), **DAC noise**, an
analogue-style **reconstruction filter** (off, 6, 12 or 24 dB/oct, with
optional resonance and pitch tracking), **de-emphasis**, the voice's VCA, and
an output **drive** stage (anti-aliased soft clip with a little asymmetry).

The tracker logic still works in source samples, so slides, vibrato, `09xx`
offsets, loops, ping-pong and retrigger behave exactly as in clean playback.

### Measured (from `tests/DacTests.cs`, 48 kHz engine)

| Check | Result |
|---|---|
| Quantiser SNR, full-scale sine | 8-bit 49.7 dB, 12-bit 73.9 dB, 16-bit 98.0 dB (theory 49.9 / 74.0 / 98.1) |
| mu-law vs linear, 8-bit, tone at -34 dBFS | 35.7 dB vs 14.9 dB |
| Variable clock: 1.1 kHz recorded at 7 kHz, image levels | 5.9k -14.6, 8.1k -17.3, 12.9k -21.4 dB, all equal to the zero-order-hold theory |
| Fold-back aliasing (29.1k image folding to 18.9k) | -104 dB (a naive staircase gives -28 dB) |
| Fixed clock at a fifth up, worst spur | drop-sample -20 dB, linear -39 dB |
| Reconstruction filter on the 5.9k image | off -14.6, 6 dB -20.9, 12 dB -26.4, 24 dB -37.7 dB |
| Retrigger while sounding | click-free (max sample step 0.03) |
| CPU, 16 stereo voices, variable clock, 24 dB filter, drive, jitter | about 10 % of one core (measured on the build machine) |
| Every model, a 440 Hz tone at C3 / C4 / C5 | finite, within 3 dB of the source level |
| Quiet tone (-40 dBFS): MPC60 non-linear 12-bit vs linear 12-bit | 45.7 vs 33.7 dB SNR |
| Quiet tone: Emax companded 8-bit vs linear 8-bit | 30.3 vs 11.1 dB SNR (about 12-bit behaviour) |
| SP-1200, 10 kHz through channels 1 / 3 / 5 / 7 | -29.2 / -16.2 / -9.7 / -8.7 dB |
| Ladder filters at full resonance | stable, peak 1.4 for a 0.9 square wave |
| CPU, Emulator III model (analogue ladder per voice), 16 stereo voices | about 13 % of one core |
| Amiga: a fifth up from a 16.6 kHz sample | 1496.53 Hz, the period-143 pitch (1496.50), not the exact fifth (1498.31) |
| Amiga: pan and volume | tracks 1-4 go L R R L; volume lands on 1/64 steps |
| Amiga: a full-scale 440 Hz sine | 3rd harmonic -79 dB (-10 dB with Grit at 60) |
| Amiga: a 6 kHz tone | A500 3.7 dB below the A1200 (fixed RC filter); LED filter on takes off another 11 dB |
| Atari ST, a -3 dBFS tone | SNR 11.5 dB on one channel, 33.5 dB with the three-channel table (linear 8-bit 46.6 dB) |
| Atari STE at 25 kHz, relative to 3 kHz | 9 kHz -4.7 dB, 11.5 kHz -17.4 dB |
| Casio SK: 6 kHz recorded at 9.38 kHz | folds to 3.39 kHz at -1.3 dB; the 6 kHz playback image is -12.3 dB stock, -5.6 dB with the bypass mod |
| Yamaha VSS-30, 440 Hz at -3 dBFS, everything but the tone | clean -22.9 dB, fuzz -7.2 dB |
| Ensoniq Mirage, a fifth up, the clock alone | drop-sample residue -26.4 dB (29.4 kHz scan), -24.2 dB (38.5 kHz); linear would leave -44.7 dB |
| Boss SP-202 Lo-Fi 2, 1 kHz, 2.9 kHz image | drop-sample -9.5 dB (theory -9.2), interpolated -19.4 dB (theory -18.4) |

## The panel

Double-click the machine to open it. The usual parameter window is still on the
right-click menu (**Parameters**). Every control writes the real parameter, so
changes are saved with the song, can be recorded as automation, and show in the
parameter window too.

- **Machine list, on the left.** Click a machine to select it and turn the emulation
  on. Click *Clean* to turn it off. With the emulation off, a small mark shows the
  machine that comes back with the **EMULATION** button. The wheel steps
  through the list.
- **Title row.** **INSTRUMENTS** (see *The instrument page*), the tracker **MODE**, **RETRIG**, and the EMULATION button.
- **The face.** Its look follows the machine, but the controls are always the same
  seven, plus Variant and Stereo. Custom has all eighteen converter settings, in
  signal order. A setting the machine doesn't have says *none*.
- **Knobs, faders and sliders:** drag up or right (hold Shift for fine control).
  The wheel moves one step and a double-click resets. Right-click a sample
  rate for a list.
- **Lists:** click for the next option, right-click for all of them.
- **Scope:** a 1 kHz test tone through the current settings: the input (thin), what
  the DAC holds (stepped), and what comes out (thick).
- **Level:** shown by the LEDs, pads, keys or speaker, from -60 to +6 dBFS.

The faces are original designs. They borrow the mood of each era and kind of
machine, and don't copy any real front panel.

## Parameters

The Pedal Tracker globals come first, in the same order (Master, Mute, Mute
Inertia, Mute Track 1-16, Interpolation). Then come the emulation
parameters, which only the Custom model uses (DAC Level and Dry/Wet apply to
every model). Next come the model parameters: **Model**, **Rate**,
**Tone**, **Reso**, **Grit**, **Age**, **Variant** and **Stereo** (see
*Character controls*). Last come **Mode**, **Speed**, **MED Options**,
**Retrigger**, **IT Options** and **FT Options** (see *The tracker modes*); all but Mode do nothing
in Matilde mode. **Pan Law** and **Pan Commands** end the list (see *Panning*).

**Songs saved with Pedal Tracker DAC v1.0** have no Model setting, so they open with the default
model (Akai S950). Set Model to Custom to get their original sound back.

The Custom parameters:

| Parameter | Range | Default | Notes |
|---|---|---|---|
| **Emulation** | off / on | off | off = clean playback with the Interpolation setting |
| **Sample Rate** | 2000 ... 50000 Hz | 26040 | the emulated machine's rate |
| **Bits** | 1 ... 24 | 12 | converter resolution |
| **Quantizer** | Round / Truncate / mu-law / A-law | Round | Truncate adds the asymmetric error of a cheap converter |
| **Dither** | off / on | off | TPDF, 1 LSB |
| **ADC Filter** | None / Soft / Steep | Soft | input anti-alias filter. None lets everything above half the rate alias, Soft is 2-pole, Steep is 8-pole |
| **ADC Gain** | -24 ... +24 dB | 0 | the converter clips at full scale |
| **Emphasis** | off / on | off | 50/15 us pre-emphasis when recording, de-emphasis on playback. The de-emphasis is fixed in Hz, so it shifts the tone when a note is pitched (as in hardware) |
| **Mono** | off / on | off | sum stereo waves before recording |
| **Clock** | Variable / Fixed Drop / Fixed Linear | Variable | see above |
| **Jitter** | 0 ... 100 % | 0 | random lateness of each DAC step |
| **Recon Filter** | Off / 6 dB / 12 dB / 24 dB | 12 dB | reconstruction filter |
| **Cutoff** | 10 ... 150 % | 90 % | of the clock's Nyquist frequency |
| **Resonance** | 0 ... 100 % | 0 | 12 and 24 dB modes |
| **Track** | off / on | on | the cutoff follows each voice's clock (variable clock only). Off = fixed at the machine rate |
| **Drive** | 0 ... 100 % | 0 | output stage saturation, after the VCA, so louder notes drive harder |
| **DAC Noise** | 0 ... 100 | 0 | converter noise floor, -109 dB ... -40 dB |
| **DAC Level** | -24 ... +24 dB | 0 | level after the DAC stage |
| **Dry/Wet** | 0 ... 100 % | 100 % | blend with clean playback (delayed to line up with the DAC path) |

## Presets

`Pedal Tracker.prs.xml` loads automatically. It holds 53 presets:
- *Clean (emulation off)*;
- one per machine, set as the machine;
- character settings such as *Akai S950 - jungle 10 kHz*, *E-mu SP-1200 - raw
  outputs*, *Casio FZ-1 - drop-sample*, Amiga and Atari tracker settings, and
  budget ones such as *Casio SK-1 / SK-8 - filter bypass mod* and *Boss SP-202
  Dr. Sample - Lo-Fi 2*;
- four Custom settings.

Every other preset turns Emulation on. A preset from ReBuzz's preset menu carries every global parameter, so it also
resets Master, the mutes, Interpolation and **Mode** to their defaults. In a
module song, pick the machine on the panel instead. To change the
bank, edit the table in `gen_presets.py` and run it. It also checks the table
against the parameter declarations (`--check` checks only).

---

## Build and install

```powershell
dotnet build PedalTracker.csproj -c Release
```

The post-build step copies `Pedal Tracker.NET.dll` and
`Pedal Tracker.prs.xml` to `C:\Program Files\ReBuzz\Gear\Generators\`.
Close ReBuzz first, because a running ReBuzz holds the DLL open and the copy
then fails without stopping the build. Check the version in **About...** after
deploying. For another install folder:

```powershell
dotnet build PedalTracker.csproj -c Release /p:ReBuzzPath="D:\ReBuzz"
```

Tests (not deployed):

```powershell
dotnet run --project tests/DacTests.csproj -c Release
```

Requires .NET 10 and ReBuzz (its `ReBuzz.dll` and `BuzzGUI.Interfaces.dll` are
referenced from the install folder).

## Things to know

- The DAC path runs 32 samples late (0.7 ms at 48 kHz), because the
  band-limited step is linear-phase. Dry/Wet compensates internally. Against
  other machines the offset is below anything audible as timing.
- Waves in the patterns are converted ahead of time. A long wave (over 65,536
  samples) that is not ready yet, such as one just typed in, starts clean and
  crossfades to the machine. This needs the Modern Pattern Editor; with another
  editor, long waves are converted when first played. Song renders never start
  clean.
- When a Recording setting changes, sounding notes switch to the new image as
  soon as it is ready. The switch is a single band-limited step, not a
  crossfade.
- Jitter only delays steps. At extreme upward pitches (more than four stored
  samples per engine sample), extra steps within one engine sample are merged.
- One machine per instance: every track shares it. The one exception is the
  SP-1200's per-channel filters. Use two instances for two machines.
- The machine models are informed by published specifications, not measured
  from real units (see *How faithful is it?*).

## Files

| File | Purpose |
|---|---|
| `PedalTracker.cs` | machine: parameters, setters, `Work()`, clean / emulated switching, menu |
| `Voice.cs` | per-track voice state and the clean renderer |
| `TrackerModes.cs` | the ProTracker, FastTracker 1, OctaMED and Scream Tracker 3 modes: ticks, periods and commands |
| `ImpulseMode.cs` | Impulse Tracker mode: its commands and filter |
| `ItInstruments.cs` | Impulse Tracker instruments: envelopes, fade-out, auto-vibrato |
| `Ringing.cs` | notes that ring on under the next one |
| `FastMode.cs` | FastTracker 2 mode: its commands, periods and envelopes |
| `OctaMed.cs` | OctaMED sounds: synth and hybrid instruments, hold and decay |
| `Panning.cs` | track pan: the laws, the pan commands and the ramp |
| `Instruments.cs` | instrument settings of all kinds: the `.xm` reader, and saving with the song |
| `InstrumentEdit.cs` | editing them: undo, try notes, starting points, synth lists |
| `Interpolation.cs` | six interpolation kernels, including the sinc tables |
| `Wavetable.cs` | wave snapshots, multi-layer aware |
| `MatildeImport.cs` | pattern import |
| `DacEngine.cs` | re-recording, background builder, band-limited step table, filters |
| `DacRender.cs` | per-voice emulated playback |
| `Models.cs` | the 24 machine models and the character controls |
| `DacGui.cs` | the panel: controls, mouse and test tone |
| `PanelKits.cs` | the panel: layout and drawing of the seven kinds of face |
| `InstrumentPage.cs` | the panel: the instrument page |
| `Themes.cs` | the panel: colours for each machine |
| `gen_presets.py` | preset generator and declaration check |
| `tools/convert_dac_song.py` | moves Pedal Tracker DAC songs over |
| `tests/` | headless checks of the emulation |

## Sources

The figures behind the models come from:
- manufacturer manuals and specifications: Akai MPC3000 manual (*What's
  different from the MPC60*), Akai S3000XL manual, Roland S-760 specifications,
  Roland S-550 service notes (the 14.5 kHz LC output filter), Ensoniq ASR-10
  musician's manual, E-mu Emax II operation manual;
- period reviews (Music Technology, Sound On Sound and others) in the
  muzines.co.uk archive (S900, S950, S1000, S3000, Emax, Emax II,
  Emulator III, EPS, S-550, FZ-1);
- the Wikipedia articles on the S900, S1000, SP-1200, Emax, Emulator, EPS and
  ASR-10;
- Rossum Electro-Music's SP-1200 pages and Sound On Sound's Isla S2400 review
  (the SP-1200 channel filters);
- Inphonik's RX950 manual (published analysis of the S950's filter and
  saturation);
- Jacob Vosmaer's tests of FZ-1 interpolation and aliasing (2026);
- the Amiga Hardware Reference Manual (Paula's period register, the PAL clock
  and the minimum period) and published analysis of the A500 and A1200 audio
  filters (the 4.9 kHz RC filter, the 3.3 kHz Butterworth LED filter, and its
  absence on the A1200);
- the Atari STE developer documentation (the DMA sound rates) and published
  measurements of its output filtering;
- the YM2149 datasheet and published measurements of its logarithmic volume
  steps, as used by ST sample-replay routines;
- the Casio SK-1 (Concertmate-500) service manual and Casio's SK-5, SK-8 and
  SK-10 specifications, plus circuit-bending reports of the SK melody filter;
- Yamaha VSS-30 specifications (sampling grades, YM2416);
- Ensoniq Mirage specifications and reviews, and published ES5503 documentation
  and emulator sources (scan rate 1 MHz / (oscillators + 2), whole-sample
  stepping);
- the Akai S01 manual and reviews (Music Technology, Recording Musician, 1992);
- Boss SP-202 specifications and the Sound On Sound review (1998);
- the FastTracker 2 mode follows the rules in Olav Sørensen's `ft2play` and FT2 clone
  (BSD 3-Clause), read as documentation. No code was copied.

## Trademarks

Akai, MPC, E-mu, Emulator, Emax, SP-1200, Ensoniq, EPS, ASR-10, Mirage,
Roland, Boss, Dr. Sample, Casio, Yamaha, PortaSound, Commodore, Amiga and
Atari, and the model names used here, are trademarks of their respective owners.
This project is independent and is not affiliated with, authorised by, or
endorsed by any of them. The names are used only to describe the hardware each
model emulates.

## Earlier versions

**Pedal Tracker DAC** (November 2026) was a separate machine built on 1.7.3:
1.0 added the Custom converter and panel, 1.1 the 15 sampler and 4 computer
models, and 1.2 the 5 budget samplers.

### v1.7.3 — ReBuzz 1827 compatibility fix

ReBuzz 1827 changed the private type of `ParameterCore.pvalues` from
`ConcurrentDictionary<int,int>` to `int[256]`.  Pedal Tracker reads
this field by reflection to recover multi-track notes (ReBuzz delivers
only one `SetNote` per parameter per tick, so simultaneous notes on
several tracks need recovering from the raw pvalues).  The old code
used an `as ConcurrentDictionary<int,int>` cast that silently returned
null on the new array type, disabling the recovery — so multi-out
trackers played only the last track that wrote the Note parameter.

The reflection now detects the backing field shape at runtime
(`int[]`, `ConcurrentDictionary`, or any `IDictionary`) and builds an
appropriate reader, so the same DLL works on ReBuzz 1827 and earlier
builds.  The new sub-tick timing and AudioBufferFillThread settings
in 1827 were investigated and ruled out as causes; they change audio
block sizing but not note delivery.

### v1.7 — always-render mute design

Rolled back the zero-CPU bypass that v1.5–v1.6.4 used to drive
`IMachine.IsMuted` from the master `Mute` parameter.  The bypass
worked by setting `IsMuted = true` once the master mute fade
reached zero, which engaged ReBuzz's host-side skip of `Work()`
when 'Process muted machines' was off.  CPU savings were real
but came with an unavoidable cost for peer-controlled swap
workflows: during the bypass, `Tick()` keeps firing (delivering
per-row setters) but `Work()` doesn't (no Render), so voice
state freezes mid-render and the unmute resume couldn't smoothly
pick up from where the live peer was playing.  Beats would jar
on swap.

v1.7 design: `MuteParam` and the 16 per-track mute switches now
fade output gain via `_muteGain` (and per-track `_trackMuteGain[]`)
in the publish loops while `Work()` runs continuously.  Voice
state stays alive across mute toggles.  Swap workflows hear
crossfades between continuously-rendered identical signals,
matching what a downstream gain machine would produce.

The `Mute Inertia` parameter still controls the fade time for
both master and per-track mutes.  Pattern automation, peer
control, and the UI parameter properties dialog all behave as
before from the user's perspective; only the host-side bypass
is no longer engaged.

The standard ReBuzz UI mute button on the machine remains a
hard-kill switch — it still engages the host's per-machine
bypass at `MachineWorkInstance.cs:229` because that's what the
button does in ReBuzz core.  Use the parameter for smooth
fades, the UI button for instant silence.

CPU impact: with v1.6.2's interpolation bypass keeping voices
at root pitch nearly free, the always-render cost for typical
drum-tracker usage is negligible.  For projects with many
muted trackers (e.g. 16+ instances on standby), CPU usage will
be marginally higher than v1.6.x.

### v1.6.3 — bypass-resume bug fix (no longer relevant after v1.7)

In v1.5/v1.6 the master mute used ReBuzz's per-machine `IsMuted` to
engage zero-CPU bypass once the fade reached zero.  This works fine
for a single instance, but with peer control toggling mute on
multiple instances simultaneously (e.g. flipping between groups of
{a,c,e,g} and {b,d,f,h} trackers), audio could "skip" — beats not
switching cleanly even with identical patterns.

The cause: when ReBuzz's bypass is active, our Work() doesn't run,
but `Tick()` still fires every audio buffer.  Per-row pattern setters
keep delivering data, accumulating stale `PendingNote` / `PendingWave`
/ `PendingCmd` etc. in voices over potentially many rows.  Active
voices are also frozen mid-render — their `Pos` doesn't advance.
On unmute, the latest-but-stale pending state would trigger a note
from a row that's now in the past, and any frozen voice would resume
playing the wrong moment of its sample.

Fix: detect resume from bypass (previous Work observed `IsMuted=true`,
this Work sees `false`, AND no Work cycles ran during the muted
period) and call `Voice.DiscardForResume()` on every voice — clears
all `HasNew*` flags, deactivates voices, clears active effect /
vibrato / portamento / sub-tick scheduling state, but PRESERVES
`ActiveWaveSlot` (so a note-only row after resume still knows which
sample to play) and per-track `Volume` (so the column setting
survives the mute).  Trade-off: at most one row of pattern data is
lost across the mute boundary, in exchange for clean phase-aligned
resume and zero CPU during the muted period.

### v1.6 — per-track mute switches

**Per-track mute switches**

Sixteen new global parameters (`Mute Track 1` through `Mute Track 16`)
that gate each track's audio independently in both the master mix and
the per-track multi-out channel.  Use them to mute the kick and snare
drums while leaving hi-hats playing — a core tracker workflow.

The 16 switches share the existing `Mute Inertia` time constant, so
they all fade with the same character as the master mute.  They are
deliberately independent of the master `Mute` parameter and the
`IMachine.IsMuted` UI button — switching them off does not trigger
ReBuzz's zero-CPU bypass, since the machine as a whole is still
producing audio (just not for the muted tracks).

Switches for tracks beyond the current `TrackCount` are still
declared as parameters (the global parameter list is fixed at
machine creation), but have no audible effect since no voices are
ever active on those slots.

### v1.5 — master mute with inertia

**Master mute with configurable inertia**

Two new global parameters: `Mute` (switch) and `Mute Inertia` (0-500ms,
default 50ms).  Toggling `Mute` from a pattern, the right-click menu, or
automation triggers a smooth fade-out over the inertia time and then
pulls down ReBuzz's per-machine mute flag.  When the user has
**Settings → Audio → Process muted machines** turned off (the default in
modern ReBuzz), this means the machine costs zero CPU once fully muted.
Un-muting clears the bypass first then fades back up.

The inertia parameter also covers extreme values: 0ms is a hard mute
(may click on rich content but predictable), 500ms is a long ambient-
style swell.  Mute affects all outputs (master AND per-track), so
externally-routed chains go silent in sync with the master.

The standard ReBuzz UI mute button still works and stays in sync with
the parameter — clicking it reflects in the parameter and vice-versa.
Important caveat: clicking the UI mute button hard-mutes (no fade)
because ReBuzz's bypass check happens before our render path can
react.  Use the parameter for smooth fades, the UI button for instant
kill.

Loading a saved song that was muted starts the machine fully silent
instead of fading from 1.0 to 0.0 (the fade only applies to
user-triggered mid-session toggles).

### v1.4 — multi-output per track

**Multi-output per track**

Each Pedal Tracker instance now exposes `Master` (the summed mix, output 0)
plus one stereo output per track (outputs 1..N).  The runtime output count
follows `TrackCount` automatically — adding a track grows the output list,
removing one shrinks it.  ReBuzz only allocates buffers for outputs you've
actually connected, so unused tracks cost nothing extra to render.

Connect the Master output as before for the normal stereo mix.  For
per-track routing, right-click the connection point and pick from the
list — outputs are labelled "Master", "Track 1", "Track 2", and so on.
Master volume only scales the master output; per-track outputs are dry,
so external effect chains see the clean per-voice signal independent of
the Master parameter.

Implementation notes:

- Switched from the single-stereo Work overload to the multi-out
  `bool Work(IList<Sample[]> output, int n, WorkModes mode)` overload —
  ReBuzz auto-detects which one you defined and sets `MULTI_IO` accordingly
- Each voice renders into its own dedicated stereo scratch pair (instead
  of a shared mix bus); the publishing step then sums them into the master
  and copies each individually into its corresponding per-track output
- Mono samples render as L=R (centre-panned mono) on their track output;
  stereo samples render with their actual L/R content — matches the
  existing master-mix behaviour
- Channel naming via `GetChannelName(bool input, int index)` so the
  connection menu shows readable labels

### v1.3 — Matilde import

Right-click any Pedal Tracker instance and pick a Matilde Tracker source
from the list. The importer:

- Wipes existing patterns on this Pedal Tracker instance (replace mode)
- Expands track count to match source if needed
- Creates one destination pattern per source pattern, preserving names
  and length
- Translates Note, Wave, Volume, Cmd, Arg, Cmd2, Arg2 columns
  per-row (most values are identity since both machines share the same
  byte conventions)
- Logs unknown effect command bytes as warnings (e.g. Matilde's combined
  `05`/`06` commands aren't split — use the two-column form natively if
  you need them)
- Leaves the song sequence alone — wire the new Pedal Tracker into your
  sequence manually

The importer reaches into Modern Pattern Editor's internal data model via
reflection, since MPE doesn't expose a "copy patterns from machine A to
machine B" API publicly. Failures yield a clear console message rather
than silent corruption. Tested against Modern Pattern Editor as shipped
with ReBuzz 1818-preview.

### v1.2 — production hardening

- Verified Matilde-compatible volume curve (amplitude = (v/128)²)
- Verified Matilde-compatible `09xx` sample offset (proportional, not absolute)
- Wave-column change resets track volume to unity (matches Matilde's `mi.cpp`)
- Row-edge clearing of carried effects (Matilde reads each row fresh)
- Transport-stop fade-out via `IBuzz.Playing` polling
- Loop-wrap kick reliability: dropped-setter recovery for Wave/Volume/Cmd/Arg
  via `pvalues` polling from inside the Note setter (extends the §14 multi-
  track-note workaround)
- Row-edge detection switched from `MasterInfo.PosInTick` to
  `Buzz.Song.PlayPosition` (more reliable under sub-tick timing)
- Diagnostic instrumentation removed for production performance

### v1.1 — two effect columns per track

**Audio engine**
- 32-bit float internal mixing throughout
- Six interpolation modes: None, Linear, Cubic (Catmull-Rom), B-Spline, Sinc 16, Sinc 32 (polyphase windowed sinc, Blackman-Harris window, ~92 dB sidelobe rejection)
- Forward and ping-pong looping
- Anti-click envelope on every note-on / note-off / retrigger (~1.5 ms linear fade)
- Multisample layer selection — picks the layer whose `RootNote` is the largest value ≤ played note
- Sample-rate-independent playback: any source rate, any engine rate
- All wavetable bit depths handled (Int16, Int24, Int32, Float32)
- Live wavetable invalidation via `IWave.PropertyChanged`

**Tracker effects**
- `01` / `02` pitch slides (continuous, per-row)
- `03` tone portamento — slide-to-note
- `04` vibrato (sine LFO around current pitch)
- `09` sample offset (one-shot)
- `0A` volume slide
- `0C` set volume (one-shot)
- `0E1x` / `0E2x` fine pitch slides
- `0EAx` / `0EBx` fine volume slides
- `0E9x` retrigger
- `0ECx` note cut
- `0EDx` note delay

**Integration**
- Pattern-editor parameter columns: Note, Wave, Volume, Cmd, Arg
- Right-click menu with diagnostics, test-trigger, interpolation switcher
- `DescribeValue` populates the ReBuzz status bar with friendly effect/value descriptions
- Audio-thread-safe wavetable access (no allocations in `Work()`)

## Credits and licence

The idea of putting a sampler's
converters under the player's control was inspired by TAL-DAC from TAL
Software. No code, assets or measurements from TAL-DAC are used, and this
project is not affiliated with TAL Software.

Copyright (c) 2026 thepedal. Licensed under the GNU General Public License
v3.0 or later. See `LICENSE`.

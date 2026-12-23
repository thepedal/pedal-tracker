// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - ProTracker, OctaMED, Scream Tracker 3 and Impulse Tracker modes.
// (Impulse Tracker's own commands are in ImpulseMode.cs, FastTracker 2 is in
// FastMode.cs.  FastTracker 1 uses ProTracker's commands without its pitch limits.)
//
// In Matilde mode (the default) effects run once per row, in PedalTracker.cs.
// In the modes here each row is split into Speed ticks, as the old trackers
// did, and effects run on every tick:
//
//   Work()  ->  ModeRow()     row data: wave, volume, commands, note, tick 0
//           ->  ModeRender()  splits the block at tick boundaries, runs each
//                             tick, and renders the pieces in between, so
//                             ticks are sample-accurate
//
// Pitch is an Amiga period: the PAL colour clock divided by the sample's
// playback rate.  Slides, vibrato and portamento move it in period units, so
// they bend by the same amounts as on the Amiga.  A sample faster than the
// Amiga could play (period under 113) is treated as if it were octaves lower,
// which keeps its tuning exact and its slides usable.
//
// Volume is 0-64 and linear.  A wave number sets it from the wave's own volume;
// the Volume column and the volume commands then replace it.
//
// The behaviour of the OctaMED commands was checked against the OctaMED player
// by Teijo Kinnunen; no code from it is used.  Commands that steer the whole
// song (tempo, jumps, breaks, loops) do nothing here: that is ReBuzz's
// sequencer's job.

using System;
using BuzzGUI.Interfaces;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        internal const int MODE_MATILDE = 0, MODE_PT = 1, MODE_MED = 2, MODE_S3M = 3, MODE_IT = 4, MODE_FT1 = 5, MODE_FT2 = 6;
        internal static readonly string[] ModeNames = { "Matilde", "ProTracker", "OctaMED", "Scream Tracker 3", "Impulse Tracker",
                                                        "FastTracker 1", "FastTracker 2" };
        const double PAL = 3546895.0;
        const double ST3 = 14317056.0;      // Scream Tracker's clock: periods are four times finer
        bool Letters => _mode == MODE_S3M || _mode == MODE_IT;  // commands are letters, 01 = A
        double Clk => Letters ? ST3 : PAL;

        // ── Row and tick clock ───────────────────────────────────────────────
        int _rowPos;                // samples since the row started
        int _tick;                  // current tick, 0 .. speed-1
        int _rowLen = 6000;         // samples per row
        int _speedNow = 6;          // ticks per row: Speed, or the last speed command
        volatile bool _speedDirty = true, _modeDirty;

        int TickStart(int k) => (int)((long)_rowLen * k / _speedNow);

        void ModeReset()
        {
            _speedDirty = true;
            StopRinging(true);
            foreach (var v in _voices) { v.Trk.Reset(); SetPan(v.Trk, v.ColumnPan); v.PendingInc = 0; v.OwnVolume = _mode != MODE_MATILDE; }
        }

        // ── Row data ─────────────────────────────────────────────────────────
        void ModeRow(bool newRow)
        {
            if (_modeDirty) { _modeDirty = false; StopAllVoices(); ModeReset(); }
            if (_speedDirty) { _speedDirty = false; _speedNow = Math.Clamp(SpeedParam, 1, 32); }
            if (newRow)
            {
                _rowPos = 0;
                _tick = 0;
                int spt = host?.MasterInfo?.SamplesPerTick ?? 0;
                if (spt > 0) _rowLen = spt;
            }
            else
            {
                // A tempo change on the Master takes effect one block into its
                // row.  ReBuzz then gives that row its new length and moves its
                // own position to match; follow both, or the ticks of this row
                // keep the old tempo's spacing.
                var mi = host?.MasterInfo;
                if (mi != null && mi.SamplesPerTick > 0 && mi.SamplesPerTick != _rowLen)
                {
                    _rowLen = mi.SamplesPerTick;
                    _rowPos = mi.PosInTick;
                }
            }

            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];
                bool any = v.HasNewNote || v.HasNewWave || v.HasNewVolume || v.HasNewCmd[0] || v.HasNewCmd[1];
                if (!any && !newRow)
                {
                    if (v.HasNewPan) { v.HasNewPan = false; v.ColumnPan = PanOfColumn(v.PendingPan); SetPan(v.Trk, v.ColumnPan); }     // the slider moved
                    continue;
                }
                for (int s = 0; s < Voice.CMD_SLOTS; s++)
                {
                    if (v.HasNewCmd[s])
                    {
                        v.HasNewCmd[s] = false;
                        v.ActiveCmd[s] = v.PendingCmd[s]; v.ActiveArg[s] = v.PendingArg[s];
                        v.PendingCmd[s] = 0; v.PendingArg[s] = 0;      // an empty Cmd beside an Arg is command 00
                    }
                    else if (newRow) { v.ActiveCmd[s] = 0; v.ActiveArg[s] = 0; }
                }
                if (_mode == MODE_FT2) FtRow(v); else RowStart(v);
                v.Trk.RowPan = -1;
                if (v.HasNewPan)
                {
                    v.HasNewPan = false;
                    v.Trk.RowPan = v.ColumnPan = PanOfColumn(v.PendingPan);
                    v.Trk.Brello = 0;
                    v.Trk.Pan = v.ColumnPan;                // after the instrument's own, before the commands
                }
                RunTick(v, _tick);
            }
            if (newRow) RingTick();
        }

        void RowStart(Voice v)
        {
            var k = v.Trk;
            bool med = _mode == MODE_MED, s3m = Letters;
            int oldVol = k.Vol, oldChan = k.ChanVol;
            bool waved = v.HasNewWave;
            int note = v.HasNewNote ? v.PendingNote : 0;
            v.HasNewNote = false;

            if (v.HasNewWave)
            {
                v.HasNewWave = false;
                v.ActiveWaveSlot = v.PendingWave;
                var layers = EnsureWaveSnapshots(v.PendingWave);
                float wv = layers != null && layers.Length > 0 ? layers[0].Volume : 1f;
                k.Vol = Math.Clamp((int)Math.Round(wv * 64.0), 0, 64);
                k.Fine = 0;
                k.C2 = 0;
                k.Offset = med ? 0 : k.Offset;
                var sound = med ? MedSoundOf(v.ActiveWaveSlot) : null;
                k.InitHold = sound?.Hold ?? 0; k.InitDecay = sound?.Decay ?? 0;
                if (med && note == 0 && k.HoldLeft >= 0 && !k.KeepHold) k.HoldLeft += _speedNow;   // a wave alone keeps a held note going
            }
            if (v.HasNewVolume)
            {
                v.HasNewVolume = false;
                k.Vol = Math.Min(64, (int)v.PendingVolume);
            }

            k.KeepHold = false;
            k.DelayTick = -1; k.RetrigTicks = 0; k.DelayRetrig = k.DelayNote = false; k.DelayVol = -1;
            // Impulse Tracker: a wave number alone starts a note that has ended
            // again, unless a note cut ended it.  On one let go it starts the
            // envelopes over, if Old Effects is set (Compatible Gxx beside a
            // portamento); so does one beside a note-off.
            bool slide = v.ActiveCmd[0] is G or L_ || v.ActiveCmd[1] is G or L_, again = slide ? ItCompatG : ItOld;
            if (_mode == MODE_IT && waved && !slide && note is 0 or 0xFF) { k.AvPos = 0; k.AvAmp = 0; }
            if (_mode == MODE_IT && waved && (note == 0 || note == 0xFF && again) && k.NoteMidi > 0 && !k.HardCut)
            {
                if (!v.HasPendingTrigger && (!v.Active || v.TargetGain <= 0f)) { if (!(slide && !ItCompatG && k.Fading && k.FadeVol <= 0)) note = -1; }
                else if (k.Ins != null && (note != 0 || (k.KeyOff || k.Fading) && again)) { bool off0 = k.KeyOff, fade = k.Fading; ItStart(v, true); k.KeyOff = off0; k.Fading = fade; }
            }
            k.RowNote = note != 0;
            if (note > 0 && _mode != MODE_IT) k.RetrigCnt = 0;
            bool porta = false, keepPitch = false, off = false;
            int offset = -1;
            for (int s = 0; s < Voice.CMD_SLOTS; s++)
            {
                int c = v.ActiveCmd[s], a = v.ActiveArg[s], x = a >> 4, y = a & 15;
                if (_mode == MODE_IT) { ItRow(v, k, s, c, a, ref porta, ref offset); continue; }
                if (s3m) switch (c)
                {
                    case 0x01: if (a > 0) _speedNow = a; break;
                    case 0x07: if (a > 0) k.PortaSpeed = a; porta = true; break;
                    case 0x0C: porta = true; goto default;
                    case 0x0F: if (a > 0) k.OffMem = a * 256; offset = k.OffMem; break;
                    default:
                        if (UsesMem(c))
                        {
                            if (a > 0) k.Mem = a; else { a = k.Mem; v.ActiveArg[s] = (byte)a; }
                            x = a >> 4; y = a & 15;
                        }
                        if (c != 0x13) break;
                        if (x == 0x2) k.C2 = St3C2[y];
                        else if (x == 0x3) k.VibWave = y & 3;
                        else if (x == 0x4) k.TremWave = y & 3;
                        else if (x == 0xD && y > 0) k.DelayTick = y;
                        break;
                }
                else if (!med) switch (c)
                {
                    case 0x03: if (a > 0) k.PortaSpeed = a; porta = true; break;
                    case 0x05: porta = true; break;
                    case 0x09: if (a > 0) k.Offset = a * 256; offset = k.Offset; break;
                    case 0x0C: k.Vol = Math.Min(64, a); break;
                    case 0x0F: if (a > 0 && a < 0x20) _speedNow = a; break;
                    case 0x0E:
                        if (x == 0x4) k.VibWave = y;
                        else if (x == 0x5) k.Fine = y < 8 ? y : y - 16;
                        else if (x == 0x7) k.TremWave = y;
                        else if (x == 0xD && y > 0) k.DelayTick = y;
                        break;
                }
                else switch (c)
                {
                    case 0x03: if (a > 0) k.PortaSpeed = a; porta = true; break;
                    case 0x08: k.InitDecay = x; k.InitHold = y; break;
                    case 0x09: _speedNow = (a & 31) == 0 ? 32 : a & 31; break;
                    case 0x0C:
                    {
                        int nv = (a & 0x80) != 0 ? a & 0x7F : MedDecimal ? x * 10 + y : a;
                        if (nv <= 64) k.Vol = nv;
                        break;
                    }
                    case 0x0F:
                        if (a == 0xF2) k.DelayTick = 3;
                        else if (a == 0xFD) keepPitch = true;
                        break;
                    case 0x15: { int f = (sbyte)a; if (a is >= 0x70 and < 0x80) f = a - 0x80; if (f >= -16 && f <= 15) k.Fine = f; break; }
                    case 0x19: k.Offset = a * 256; break;
                    case 0x1F:
                        if (x > 0 || y > 0) { k.DelayTick = x; k.RetrigTicks = y; k.DelayRetrig = true; }
                        break;
                    case 0x38: k.KeepHold = true; break;            // not OctaMED's: see OctaMed.cs
                }
            }
            if (med) offset = k.Offset;

            if (note == 0xFF) { off = true; note = 0; k.DelayTick = -1; }
            if (off && _mode == MODE_IT) ItKeyOff(v);
            else if (off)
            {
                v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null;
                k.HoldLeft = -1; k.SynOn = false;
            }
            // Scream Tracker delays the whole row, its volume included.
            if (s3m && k.DelayTick > 0) { k.DelayVol = k.Vol; k.Vol = oldVol; }
            if (note == 0) { if (!k.DelayRetrig && !s3m) k.DelayTick = -1; return; }

            int midi = note < 0 ? k.NoteMidi : MidiFromBuzzNote((byte)note);
            if ((porta || keepPitch) && (med ? k.Per > 0 : v.Active) && v.Snap != null)       // OctaMED: never a new note, even in silence
            {
                double p = PeriodOf(v, midi, out _, k.Fold);
                if (p > 0) { if (keepPitch) { k.Per = p; k.NoteMidi = midi; } else k.Target = p; if (med) { k.NotePer = p; k.NoteMidi = midi; } }
                if (_mode == MODE_IT && (waved || offset >= 0))
                {
                    // Another sample takes over from its start (a sample offset moves within the same one), at the pitch the old one had reached.
                    var snap = WavetableAccess.PickLayerForNote(EnsureWaveSnapshots(v.ActiveWaveSlot), midi);
                    var i = ItInstrumentOf(v.ActiveWaveSlot);
                    bool other = snap != null && (offset >= 0 || !SameSample(snap, v.HasPendingTrigger ? v.PendingSnap : v.Snap)), ins = (i?.Group ?? 0) != (k.Ins?.Group ?? 0);
                    if (waved && (other || ins || ItCompatG)) ItStart(v, !other, !ItCompatG);
                    if (other && p > 0)
                    {
                        double per = k.Per; int vib = k.VibPos; k.NoteMidi = midi; k.StartPos = Math.Max(0, offset);
                        Fire(v); k.Per = per; k.Target = p; k.VibPos = vib;
                    }
                }
                return;
            }
            k.NoteMidi = midi;
            k.DelayNote = k.DelayTick > 0;
            if (med && k.DelayTick >= 0) k.HoldLeft = k.InitHold > 0 ? k.InitHold : -1;     // the hold of a late note starts with the row
            k.StartPos = Math.Max(0, offset);
            if (k.DelayTick < 0) { if (_mode == MODE_IT) { RingOn(v, oldVol, oldChan); ItStart(v); } Fire(v); }
        }

        // ── Notes ────────────────────────────────────────────────────────────

        // The standard period table, C-1 to B-3.  Used when a wave is tuned to
        // it (its root plays at one of these periods), because the table is not
        // exactly equal-tempered.
        static readonly int[] Std =
        {
            856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453,
            428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226,
            214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113,
        };

        /// <summary>
        /// Amiga period of a note on the current wave, times `fold` (a power of
        /// two that lifts samples too fast for the Amiga into its range;
        /// 0 = work it out).  Whole when the wave's own rate is a whole period.
        /// </summary>
        double PeriodOf(Voice v, int midi, out WaveSnapshot snap, int fold)
        {
            snap = null;
            var layers = EnsureWaveSnapshots(v.ActiveWaveSlot);
            snap = WavetableAccess.PickLayerForNote(layers, midi);
            if (snap == null || snap.SampleRate <= 0) return 0;

            if (_mode == MODE_FT2) { v.Trk.FoldTry = 1; return FtPeriod(snap, midi, v.Trk.Fine); }
            if (_mode == MODE_IT) { v.Trk.FoldTry = 1; return ST3 / (snap.SampleRate * Math.Pow(2.0, (midi - snap.RootNote) / 12.0)); }
            if (_mode == MODE_S3M) { v.Trk.FoldTry = 1; return St3Period(midi - snap.RootNote, v.Trk.C2 > 0 ? v.Trk.C2 : snap.SampleRate); }

            double root = PAL / snap.SampleRate, whole = Math.Round(root);
            int d = midi - snap.RootNote, ft = v.Trk.Fine;
            double p;
            // SampleRate is a whole number of Hz, so allow for its rounding.
            bool exact = Math.Abs(root - whole) <= root * 0.51 / snap.SampleRate + 1e-6;
            int i = exact ? Array.IndexOf(Std, (int)whole) : -1;
            if (i >= 0 && ft == 0 && i + d >= 0 && i + d < Std.Length) p = Std[i + d];
            else if (_mode == MODE_MED && i >= 0 && ft == 0 && i + d < 0 && i + d >= -24) p = Std[(i + d + 24) % 12] * (i + d >= -12 ? 2 : 4);
            else
            {
                double from = exact ? whole : root;
                if (_mode == MODE_MED && exact && whole >= 404 && whole <= 453)     // an Amiga sample's root with finetune: before rounding
                {
                    double tuned = 428.0 * Math.Pow(2.0, -Math.Round(96.0 * Math.Log2(428.0 / whole)) / 96.0);
                    if (Math.Round(tuned) == whole) from = tuned;
                }
                p = from * Math.Pow(2.0, -d / 12.0 - ft / 96.0);
                if (exact) p = Math.Round(p);
            }
            if (fold == 0) { fold = 1; while (p * fold < (_mode == MODE_FT1 ? 28.0 : _mode == MODE_MED ? 107.5 : 113.0)) fold *= 2; }
            v.Trk.FoldTry = fold;
            return p * fold;
        }

        // Two waves with the same sound in them: instruments often share a sample.
        static bool SameSample(WaveSnapshot a, WaveSnapshot b)
            => ReferenceEquals(a, b) || b != null && a.Length == b.Length && a.Looped == b.Looped && a.LoopStart == b.LoopStart && a.LoopEnd == b.LoopEnd && a.L.AsSpan().SequenceEqual(b.L);

        void Fire(Voice v)
        {
            var k = v.Trk;
            if (v.ActiveWaveSlot <= 0) { _triggerFailNoSlot++; return; }
            double per = PeriodOf(v, k.NoteMidi, out var snap, 0);
            if (snap == null) { _triggerFailNoSnap++; return; }
            if (_emulation && snap.Device == null) EnsureDevices(EnsureWaveSnapshots(v.ActiveWaveSlot));

            k.Fold = k.FoldTry; k.HardCut = false;
            k.SndMidi = k.NoteMidi; k.SndWave = v.ActiveWaveSlot; k.SndFine = k.Fine;
            k.Per = k.NotePer = per;
            if (_mode != MODE_FT2 && _mode != MODE_MED) k.Target = 0;       // OctaMED slides on to an old target
            if (_mode == MODE_IT) { k.VibPos = 0; k.Brello = 0; }      // the tremolo runs on
            if (_mode == MODE_MED || (k.VibWave < 4 && _mode != MODE_FT2)) k.VibPos = 0;
            if (_mode == MODE_MED || (k.TremWave < 4 && _mode != MODE_FT2 && _mode != MODE_IT)) k.TremPos = 0;
            k.HoldLeft = _mode == MODE_MED && k.InitHold > 0 ? k.InitHold : -1;
            k.Decay = k.InitDecay; k.Fade = 0;
            k.Gain = Math.Max(1f, snap.Volume);

            if (_mode == MODE_MED) MedStart(k, v.ActiveWaveSlot);
            int pos = k.StartPos;
            if (pos >= snap.Length && _mode == MODE_IT && !ItOld) pos = 0;     // ignored
            else if (pos >= snap.Length && (Letters || _mode == MODE_FT2))
            {
                if (!snap.Looped || _mode == MODE_FT2) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; return; }   // nothing left to play
                pos = snap.LoopStart + (pos - snap.LoopStart) % Math.Max(1, snap.LoopEnd - snap.LoopStart);
            }
            else if (pos >= snap.Length)
                pos = _mode == MODE_MED ? 0 : snap.Looped ? snap.LoopStart : snap.Length - 1;

            double inc = _mode == MODE_FT2 ? FtHz(per) / _engineRate : Clk * k.Fold / (per * _engineRate);
            bool sounding = v.Active && v.CurrentGain > 1e-3f;
            _triggerSuccess++;

            bool sus = _mode == MODE_IT && k.SusArm;
            v.PendingSus = sus; v.Swap = false;
            if (k.SynOn) { var h = k.Ins.Shapes; pos = Math.Min(h[0], snap.Length - 1); if (h[1] > 0) { v.PendingSus = true; v.PendingSusPing = false; v.PendingSusStart = h[0]; v.PendingSusEnd = h[1]; } }
            if (sus) { v.PendingSusStart = k.Ins.WaveSusStart; v.PendingSusEnd = k.Ins.WaveSusEnd; v.PendingSusPing = k.Ins.WaveSusPing != 0; }
            if (sounding && RetriggerParam == 0)
            {
                // Soft: Render() fades the old note over 64 samples, then fires.
                v.HasPendingTrigger = true;
                v.PendingSnap = snap; v.PendingMidi = k.NoteMidi; v.PendingPos = pos; v.PendingInc = inc; v.PendingVol = v.Volume;
                v.TargetGain = 0f;
                return;
            }

            v.TakePendingSus();
            v.Snap = snap;
            v.LastNoteMidi = k.NoteMidi; v.CurrentMidi = k.NoteMidi;
            v.Pos = pos; v.PingPongDir = 1; v.InLoop = false; v.Wrapped = false;
            v.Increment = v.BaseIncrement = inc;
            v.HasPendingTrigger = false; v.PendingSnap = null;
            v.Active = true;
            v.TargetGain = 1f;
            k.PanFresh = true;
            v.PortaActive = v.VibratoActive = false;
            if (sounding)
            {
                // Instant: the next sample is the new note's, like Paula.  The
                // converter state is kept, so the DAC path steps from the old
                // level to the new one.
                v.CurrentGain = 1f;
                v.Dac.IdxLast = int.MinValue;
                v.Dac.Since = 0;
            }
            else
            {
                v.CurrentGain = RetriggerParam == 0 ? 0f : 1f;
                v.Dac.NeedsReset = true;
                v.DacFallback = false;
                v.OnDac = _emulation && snap.Device != null;
                v.XfLeft = 0;
            }
        }

        // ── Ticks ────────────────────────────────────────────────────────────
        static readonly int[] PtSine =
        {
            0, 24, 49, 74, 97, 120, 141, 161, 180, 197, 212, 224, 235, 244, 250, 253,
            255, 253, 250, 244, 235, 224, 212, 197, 180, 161, 141, 120, 97, 74, 49, 24,
        };

        // A ProTracker oscillator: 0..255 for the half cycle, and its sign.
        static int PtWave(int wave, int pos)
        {
            int i = pos & 31;
            int a = (wave & 3) == 0 ? PtSine[i] : (wave & 3) == 1 ? (pos < 32 ? i * 8 : 255 - i * 8) : 255;
            return pos < 32 ? a : -a;
        }

        // OctaMED's sine: one cycle over 32 steps, peak 127.
        static int MedSine(int pos) => (int)Math.Round(127.0 * Math.Sin(((pos >> 1) & 31) * Math.PI / 16.0));

        double Whole(TrackState k, double p) => k.Per == Math.Floor(k.Per) ? Math.Round(p) : p;

        void SlideVol(TrackState k, int a)
        {
            k.Vol = (a >> 4) > 0 ? Math.Min(64, k.Vol + (a >> 4)) : Math.Max(0, k.Vol - (a & 15));
        }

        void SlidePorta(TrackState k)
        {
            if (k.Target <= 0) return;
            if (k.Per < k.Target) { k.Per += k.PortaSpeed; if (k.Per >= k.Target) { k.Per = k.Target; k.Target = 0; } }
            else                  { k.Per -= k.PortaSpeed; if (k.Per <= k.Target) { k.Per = k.Target; k.Target = 0; } }
        }

        void SlideUp(TrackState k, int a)   => k.Per = _mode == MODE_FT1 ? Math.Max(28.0, k.Per - a) : _mode == MODE_MED ? Math.Max(113.0, k.Per - a) : Math.Max(Math.Min(113.0, k.Per), k.Per - a);
        void SlideDown(TrackState k, int a) => k.Per = _mode == MODE_MED || _mode == MODE_FT1 ? k.Per + a : Math.Min(Math.Max(856.0, k.Per), k.Per + a);

        void RunTick(Voice v, int n)
        {
            if (_mode == MODE_FT2) { FtTick(v, n); return; }
            var k = v.Trk;
            if (_mode == MODE_MED && k.HoldLeft >= 0 && !k.KeepHold && --k.HoldLeft < 0)
            {
                if (k.SynOn) { k.SynPos[0] = k.Decay; k.SynWait[0] = 0; }
                else if (k.Decay > 0) k.Fade = k.Decay;
                else v.TargetGain = 0f;
            }
            if (k.Fade > 0) { k.Vol -= k.Fade; if (k.Vol < 0) { k.Vol = 0; k.Fade = 0; } }

            k.Bend = k.BendArp = k.BendVib = 0; k.TempVol = -1; k.ArpPer = 0; k.OutPan = Math.Clamp(k.Pan + k.Brello, 0, 256);
            if (n > 0 && n == k.DelayTick && !k.DelayRetrig)
            {
                int oldVol = k.Vol;
                if (k.DelayVol >= 0) { k.Vol = k.DelayVol; k.DelayVol = -1; }
                if (!Letters || k.DelayNote) { if (_mode == MODE_IT) { RingOn(v, oldVol, k.ChanVol); ItStart(v); } if (_mode == MODE_MED) MedAgain(v, k, n); else Fire(v); }
            }

            for (int s = 0; s < Voice.CMD_SLOTS; s++)
            {
                int c = v.ActiveCmd[s], a = v.ActiveArg[s];
                PanCommand(k, n, c, a, a >> 4, a & 15);
                if (_mode == MODE_IT)
                {
                    // SDx delays the row's other command as well.
                    int late = k.DelayTick > 0 && c != S_ ? k.DelayTick : 0;
                    if (n >= late) ItTick(v, k, n - late, c, a, a >> 4, a & 15);
                    continue;
                }
                if (_mode == MODE_S3M) { S3mTick(v, k, n, c, a, a >> 4, a & 15); continue; }
                if (c == 0 && a == 0) continue;
                if (_mode == MODE_MED) MedTick(v, k, n, c, a, a >> 4, a & 15);
                else PtTick(v, k, n, c, a, a >> 4, a & 15);
            }

            Heard(v, k);
        }

        // Hand the tick's pitch and volume to the renderer.
        void Heard(Voice v, TrackState k)
        {
            double per = (k.ArpPer > 0 ? k.ArpPer : k.Per) + k.Bend;
            double factor = 1.0;
            if (_mode == MODE_IT)
            {
                per = ItPeriod(k, per);
                factor = ItInstrumentTick(v, out double bend);
                if (bend != 0.0) per *= Math.Pow(2.0, -bend / 12.0);
            }
            else if (_mode == MODE_MED)
            {
                var tv = _trackVol;
                if (tv != null && v.Track < tv.Length) factor = tv[v.Track] / 64.0;
                if (k.SynOn) { per = k.Per; factor *= MedSoundTick(v, k, ref per); per += k.Bend; }
            }
            if (per > 0 && k.Fold > 0)
            {
                double inc = Clk * k.Fold / (Math.Max(_mode == MODE_IT ? 1.0 : _mode == MODE_S3M ? 64.0 : 28.0, per) * _engineRate);
                v.BaseIncrement = inc;
                if (v.HasPendingTrigger) v.PendingInc = inc; else v.Increment = inc;
            }
            // While the old note is still fading out it keeps its own volume.
            float vol = (k.TempVol >= 0 && !k.SynOn ? k.TempVol : k.Vol) / 64f * k.Gain;     // no tremolo on synth sounds
            if (_mode == MODE_IT)
            {
                vol *= k.ChanVol / 64f;
                if (k.Ins != null)
                {
                    // Ramped, as in FastTracker 2 mode: envelopes move on every tick.
                    k.VolTo = vol * (float)factor; k.VolStep = 0; k.VolLeft = 0;
                    if (v.HasPendingTrigger) v.PendingVol = k.VolTo;
                    else if (RetriggerParam != 0 || v.CurrentGain < 1e-3f) v.Volume = k.VolTo;
                    else k.VolStep = Math.Abs(k.VolTo - v.Volume) * FT_CHUNK / Math.Max(FT_CHUNK, (float)_engineRate / 200f);
                    return;
                }
            }
            if (factor != 1.0) vol *= (float)factor;           // OctaMED: the track's volume, the synth sound's
            if (v.HasPendingTrigger) v.PendingVol = vol; else v.Volume = vol;
        }

        void Arpeggio(TrackState k, int semis)
        {
            if (semis <= 0) return;
            // ProTracker and FastTracker 1 look the notes up in the period table.
            int i = (_mode == MODE_PT || _mode == MODE_FT1) && k.Fold == 1 && k.Per == Math.Floor(k.Per) ? Array.IndexOf(Std, (int)k.Per) : -1;
            if (i >= 0 && i + semis < Std.Length) k.ArpPer = Std[i + semis];
            else k.ArpPer = Whole(k, k.Per * Math.Pow(2.0, -semis / 12.0));
        }

        void PtTick(Voice v, TrackState k, int n, int c, int a, int x, int y)
        {
            switch (c)
            {
                case 0x00: if (n % 3 != 0) Arpeggio(k, n % 3 == 1 ? x : y); break;
                case 0x01: if (n > 0) SlideUp(k, a); break;
                case 0x02: if (n > 0) SlideDown(k, a); break;
                case 0x03: if (n > 0) SlidePorta(k); break;
                case 0x05: if (n > 0) { SlidePorta(k); SlideVol(k, a); } break;
                case 0x04:
                case 0x06:
                    if (n == 0 && _mode != MODE_FT1) break;
                    if (c == 0x04) { if (x > 0) k.VibSpeed = x; if (y > 0) k.VibDepth = y; }
                    int w = PtWave(k.VibWave, k.VibPos) * k.VibDepth;
                    k.Bend += w >= 0 ? w >> 7 : -(-w >> 7);
                    if (n == 0) break;                      // FastTracker 1 only: heard, but not moved yet
                    k.VibPos = (k.VibPos + k.VibSpeed) & 63;
                    if (c == 0x06) SlideVol(k, a);
                    break;
                case 0x07:
                    if (n == 0 && _mode != MODE_FT1) break;
                    if (x > 0) k.TremSpeed = x; if (y > 0) k.TremDepth = y;
                    int m = PtWave(k.TremWave, k.TremPos) * k.TremDepth;
                    k.TempVol = Math.Clamp(k.Vol + (m >= 0 ? m >> 6 : -(-m >> 6)), 0, 64);
                    if (n > 0) k.TremPos = (k.TremPos + k.TremSpeed) & 63;
                    break;
                case 0x0A: if (n > 0) SlideVol(k, a); break;
                case 0x0E:
                    switch (x)
                    {
                        case 0x1: if (n == 0) SlideUp(k, y); break;
                        case 0x2: if (n == 0) SlideDown(k, y); break;
                        case 0x9: if (y > 0 && n > 0 && n % y == 0) Fire(v); break;
                        case 0xA: if (n == 0) k.Vol = Math.Min(64, k.Vol + y); break;
                        case 0xB: if (n == 0) k.Vol = Math.Max(0, k.Vol - y); break;
                        case 0xC: if (n == y) k.Vol = 0; break;
                    }
                    break;
            }
        }

        void MedTick(Voice v, TrackState k, int n, int c, int a, int x, int y)
        {
            bool slide = n > 0 || !MedSkipFirst;
            switch (c)
            {
                case 0x00:                              // x, y, note; as a distance from the note, so slides stay
                    if (n % 3 != 2 && k.NotePer > 0) MedBend(k, ref k.BendArp, MedArp(v, k.NoteMidi + (n % 3 == 0 ? x : y), k.Fold) - k.NotePer);
                    break;
                case 0x01: if (slide) SlideUp(k, a); break;
                case 0x02: if (slide) SlideDown(k, a); break;
                case 0x03: if (slide) SlidePorta(k); break;
                case 0x05: if (slide) { SlideVol(k, a); SlidePorta(k); } break;
                case 0x04:
                case 0x14:
                case 0x06:
                    if (c == 0x06) { if (!slide) break; SlideVol(k, a); }
                    else
                    {
                        k.VibShift = c == 0x14 ? 6 : 5;
                        if (n == 0) { if (y > 0) k.VibDepth = y; if (x > 0) k.VibSpeed = x; }
                    }
                    MedBend(k, ref k.BendVib, (MedSine(k.VibPos) * k.VibDepth) >> k.VibShift);
                    k.VibPos = (k.VibPos + k.VibSpeed) & 63;
                    break;
                case 0x07:
                    if (n == 0) { if (y > 0) k.TremDepth = y; if (x > 0) k.TremSpeed = x; }
                    k.TempVol = Math.Clamp(k.Vol + ((MedSine(k.TremPos) * k.TremDepth) >> 7), 0, 64);
                    k.TremPos = (k.TremPos + k.TremSpeed) & 63;
                    break;
                case 0x0A:
                case 0x0D: if (slide) SlideVol(k, a); break;
                case 0x0F:
                    if ((a == 0xF1 && n == 3) || (a == 0xF3 && n > 0 && (n & 1) == 0)) MedAgain(v, k, n);
                    else if (a == 0xFE && n == 0) { v.TargetGain = 0f; k.SynOn = false; }
                    break;
                case 0x0E: if (n == 0 && k.SynOn) k.SynPos[1] = a; break;
                case 0x11: if (n == 0) k.Per = Math.Max(28.0, k.Per - a); break;
                case 0x12: if (n == 0) SlideDown(k, a); break;
                case 0x13: if (n < 3) MedBend(k, ref k.BendVib, -a); break;
                case 0x18: if (n == a) k.Vol = 0; break;
                case 0x1A: if (n == 0) k.Vol = Math.Min(64, k.Vol + a); break;
                case 0x1B: if (n == 0) k.Vol = Math.Max(0, k.Vol - a); break;
                case 0x1F:
                    if (k.NoteMidi < 0 || n < x) break;
                    if (n == x || y > 0 && n % y == 0) MedAgain(v, k, n);
                    break;
            }
        }

        // ── Scream Tracker 3 ─────────────────────────────────────────────────
        // Commands are letters: 01 = A ... 1A = Z.  Slides move four period
        // units a step, except the extra fine ones.
        static readonly int[] St3Notes = { 1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 907 };
        static readonly int[] St3C2 =
            { 7895, 7941, 7985, 8046, 8107, 8169, 8232, 8280, 8363, 8413, 8463, 8529, 8581, 8651, 8723, 8757 };

        // D E F I J K L Q R S share one memory; G, H/U and O have their own.
        static bool UsesMem(int c) => (c >= 0x04 && c <= 0x06) || (c >= 0x09 && c <= 0x0C) || (c >= 0x11 && c <= 0x13);

        // semis = distance from C-4, where the wave plays at its rate c2.
        static double St3Period(int semis, double c2)
        {
            int oct = (int)Math.Floor(semis / 12.0);
            return Math.Max(1.0, Math.Floor(8363.0 * St3Notes[semis - oct * 12] * Math.Pow(2.0, -oct) / c2));
        }

        void S3mVolSlide(TrackState k, int n, int x, int y)
        {
            int d = 0;
            if (y == 15 && x > 0) { if (n == 0) d = x; }                    // DxF fine up
            else if (x == 15 && y > 0) { if (n == 0) d = -y; }              // DFx fine down
            else if (n > 0 || x == 15 || y == 15) d = y > 0 ? -y : x;       // D0F and DF0 also run on tick 0
            k.Vol = Math.Clamp(k.Vol + d, 0, 64);
        }

        void S3mSlide(TrackState k, int n, int a, int sign)
        {
            int d = a >= 0xF0 ? (n == 0 ? (a & 15) * 4 : 0) : a >= 0xE0 ? (n == 0 ? a & 15 : 0) : n > 0 ? a * 4 : 0;
            if (d > 0) k.Per = Math.Clamp(k.Per + sign * d, 64.0, 32767.0);
        }

        void S3mPorta(TrackState k)
        {
            if (k.Target <= 0) return;
            double d = k.PortaSpeed * 4;
            k.Per = k.Per < k.Target ? Math.Min(k.Target, k.Per + d) : Math.Max(k.Target, k.Per - d);
            if (k.Per == k.Target) k.Target = 0;
        }

        void S3mVibrato(TrackState k, int shift)
        {
            int w = PtWave(k.VibWave, k.VibPos) * k.VibDepth;
            k.Bend += w >= 0 ? w >> shift : -(-w >> shift);
            k.VibPos = (k.VibPos + k.VibSpeed) & 63;
        }

        static int RetrigVol(int v, int x) => Math.Clamp(x switch
        {
            1 => v - 1, 2 => v - 2, 3 => v - 4, 4 => v - 8, 5 => v - 16, 6 => v * 2 / 3, 7 => v / 2,
            9 => v + 1, 10 => v + 2, 11 => v + 4, 12 => v + 8, 13 => v + 16, 14 => v * 3 / 2, 15 => v * 2, _ => v,
        }, 0, 64);

        void S3mTick(Voice v, TrackState k, int n, int c, int a, int x, int y)
        {
            switch (c)
            {
                case 0x04: S3mVolSlide(k, n, x, y); break;
                case 0x05: S3mSlide(k, n, a, +1); break;
                case 0x06: S3mSlide(k, n, a, -1); break;
                case 0x07: if (n > 0) S3mPorta(k); break;
                case 0x08:
                case 0x15:
                    if (n == 0) { if (x > 0) k.VibSpeed = x; if (y > 0) k.VibDepth = y; }
                    else S3mVibrato(k, c == 0x08 ? 5 : 7);
                    break;
                case 0x09:
                    if (--k.TremorCnt < 0) { k.TremorOn = !k.TremorOn; k.TremorCnt = k.TremorOn ? x : y; }
                    if (!k.TremorOn) k.TempVol = 0;
                    break;
                case 0x0A: if (n % 3 != 0) Arpeggio(k, n % 3 == 1 ? x : y); break;
                case 0x0B: if (n > 0) S3mVibrato(k, 5); S3mVolSlide(k, n, x, y); break;
                case 0x0C: if (n > 0) S3mPorta(k); S3mVolSlide(k, n, x, y); break;
                case 0x11:
                    if (y == 0) break;
                    if (k.RetrigCnt > 0 && k.RetrigCnt % y == 0) { k.Vol = RetrigVol(k.Vol, x); k.StartPos = 0; Fire(v); }
                    k.RetrigCnt++;
                    break;
                case 0x12:
                    if (n == 0) break;
                    int m = PtWave(k.TremWave, k.TremPos) * y;
                    k.TempVol = Math.Clamp(k.Vol + (m >= 0 ? m >> 6 : -(-m >> 6)), 0, 64);
                    k.TremPos = (k.TremPos + x) & 63;
                    break;
                case 0x13: if (x == 0xC && y > 0 && n == y) k.Vol = 0; break;
            }
        }

        // ── Rendering between ticks ──────────────────────────────────────────
        bool ModeRender(float[][] L, float[][] R, int n, Interp interp)
        {
            bool emulate = _emulation, needDac = emulate, any = false;
            for (int t = 0; !needDac && t < MAX_VOICES; t++)
                needDac = _voices[t].Active && (_voices[t].OnDac || (_voices[t].XfLeft > 0 && _shadow[t].OnDac));
            DacBlock dac = needDac || RingingOnDac() ? MakeDacBlock(n) : default;

            for (int at = 0; at < n;)
            {
                if (_trying && _rowPos >= _rowLen) ModeRow(true);       // a try note: the song stands still (InstrumentEdit.cs)
                while (_tick + 1 < _speedNow && _rowPos >= TickStart(_tick + 1))
                {
                    _tick++;
                    foreach (var v in _voices) RunTick(v, _tick);
                    RingTick();
                }
                int len = n - at;
                if (_tick + 1 < _speedNow) len = Math.Min(len, TickStart(_tick + 1) - _rowPos);
                else if (_trying) len = Math.Min(len, _rowLen - _rowPos);

                for (int t = 0; t < MAX_VOICES; t++)
                {
                    var v = _voices[t];
                    if (!v.Active) continue;
                    any = true;
                    int hold = FadeLeft(v);
                    if (_mode == MODE_FT2 || (_mode == MODE_IT && v.Trk.Ins != null)) FtRender(t, v, L[t], R[t], len, interp, emulate, in dac, at);
                    else RenderVoice(t, v, L[t], R[t], len, interp, emulate, in dac, at);
                    if (_mode == MODE_IT) ItFilter(v.Trk, L[t], R[t], at, len);
                    ApplyPan(v, L[t], R[t], at, len, hold);
                }
                any |= RingRender(L, R, at, len, interp, emulate, in dac);
                at += len;
                _rowPos = Math.Min(_rowPos + len, int.MaxValue / 2);
            }
            return any;
        }

        // ── Command names for the status bar ─────────────────────────────────
        static readonly string[] PtCmds =
        {
            "Arpeggio", "Slide up", "Slide down", "Tone portamento", "Vibrato", "Portamento + volume slide",
            "Vibrato + volume slide", "Tremolo", "Pan 00-FE", "Sample offset (x256)", "Volume slide",
            "Position jump (ignored)", "Set volume 00-40", "Pattern break (ignored)", "Extended", "Speed 01-1F (tempo ignored)",
        };
        static readonly string[] MedCmds =
        {
            "Arpeggio", "Slide up", "Slide down", "Portamento", "Vibrato", "Portamento + volume slide",
            "Vibrato + volume slide", "Tremolo", "Decay / hold", "Ticks per row", "Volume slide", "Position jump (ignored)",
            "Set volume", "Volume slide", "Synth sound: jump to a line of the waveform list", "Misc: F1 twice, F2 delay, F3 three times, FD pitch only, FE stop note",
            "(MIDI, ignored)", "Slide up once", "Slide down once", "Pitch up on ticks 0-2", "Vibrato (ProTracker depth)", "Finetune",
            "Loop (ignored)", "(no effect)", "Cut note at tick", "Sample offset (x256)", "Volume up once", "Volume down once",
            "(MIDI, ignored)", "Next block (ignored)", "Replay line (ignored)", "Delay / retrigger",
        };

        static readonly string[] S3mCmds =
        {
            "(no effect)", "A  Speed", "B  Position jump (ignored)", "C  Pattern break (ignored)", "D  Volume slide", "E  Slide down",
            "F  Slide up", "G  Tone portamento", "H  Vibrato", "I  Tremor", "J  Arpeggio", "K  Vibrato + volume slide",
            "L  Portamento + volume slide", "M  (no effect)", "N  (no effect)", "O  Sample offset (x256)", "P  (no effect)",
            "Q  Retrigger + volume", "R  Tremolo", "S  Extended", "T  Tempo (ignored)", "U  Fine vibrato",
            "V  Global volume (ignored)", "W  (no effect)", "X  Pan 00-80", "Y  (no effect)", "Z  (no effect)",
        };

        string DescribeModeCmd(int cmd)
        {
            var names = _mode == MODE_MED ? MedCmds : _mode == MODE_S3M ? S3mCmds : _mode == MODE_IT ? ItCmds : _mode == MODE_FT2 ? FtCmds : PtCmds;
            string s = cmd < names.Length ? names[cmd] : _mode == MODE_MED && cmd == 0x2E ? "Pan: F0 left, 00 centre, 10 right" : _mode == MODE_MED && cmd == 0x38 ? "Keep the note held on this row (from Pedal ReTracker)" : "(no effect)";
            if (s.Contains("Pan") && !PanCommandsParam) s += " (Pan Commands is off)";
            return string.Format("{0:X2}  {1}", cmd, s);
        }
    }
}

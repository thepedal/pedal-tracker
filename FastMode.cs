// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - FastTracker 2 mode (v2.4).
//
// Uses the row and tick engine of TrackerModes.cs.  Commands are the numbers
// an .xm file holds: 00-0F as in ProTracker, then the letters G = 10 ... X = 21.
//
//   - Pitch is a FastTracker period: with linear periods, 64 to the semitone;
//     with Amiga periods, four times finer than the Amiga's.
//   - Volume column: 00-40 sets the volume, 60-FE are effects (see FtVolume).
//   - Note-off is a key off: the note goes through the rest of its envelope
//     and its fade-out.  Without an envelope it stops.
//   - Volume envelope, fade-out and auto-vibrato belong to a wave.  They are
//     kept in the machine's state (Instruments.cs) and saved with the song.
//   - With Retrigger at Soft, volume changes are ramped over 5 ms, as in
//     FastTracker 2 itself.
//
// Panning is in Panning.cs.  Not here: the song-wide commands.

using System;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        const double FT_CLOCK = 8363.0 * 1712.0;
        bool _ftPlaying;

        double FtHz(double per)
            => FtAmiga ? FT_CLOCK / Math.Max(1.0, per) : 8363.0 * Math.Pow(2.0, (4608.0 - per) / 768.0);

        const int FT_NOFINE = 999;                  // k.Fine: no E5x on this row

        // Semitones above C-4 at 8363 Hz -> period.
        double FtOf(double st) => FtAmiga ? FtAmigaPeriod(st) : Math.Max(1.0, 4608.0 - 64.0 * st);

        // fine: E5x's tuning in 1/128 semitones (it replaces the wave's own), or FT_NOFINE
        double FtPeriod(WaveSnapshot s, int midi, int fine)
        {
            // .xm files tune in 1/128 semitones.  If one lies within the rounding of
            // SampleRate, it is what the module had, and FastTracker plays it to the
            // 1/16 below.  Any other wave keeps its exact pitch.
            double st = 12.0 * Math.Log2(s.SampleRate / 8363.0), w = Math.Round(st * 128.0) / 128.0;
            if (Math.Abs(st - w) <= 0.51 / s.SampleRate * 17.4 + 1e-6) st = Math.Floor(w * 16.0) / 16.0;
            if (fine != FT_NOFINE) st = Math.Round(st) + Math.Floor(fine / 8.0) / 16.0;
            _ftSemi = st + midi - s.RootNote;
            return FtOf(_ftSemi);
        }

        // FastTracker's Amiga periods: one octave, interpolated for finetunes; the
        // other octaves are halved, with the fractions dropped.
        static readonly int[] FtNotes = { 1712, 1616, 1524, 1440, 1356, 1280, 1208, 1140, 1076, 1016, 960, 906, 856 };
        double _ftSemi;

        static double FtAmigaPeriod(double st)
        {
            st = double.IsFinite(st) ? Math.Clamp(st, -240.0, 240.0) : 0.0;
            int oct = (int)Math.Floor(st / 12.0);
            double r = st - oct * 12.0;
            int i = Math.Min(11, (int)r);
            return Math.Max(1.0, Math.Floor((FtNotes[i] + (FtNotes[i + 1] - FtNotes[i]) * (r - i)) * Math.Pow(2.0, -oct) + 1e-6));
        }

        // ── Row data (tick 0) ────────────────────────────────────────────────
        // Two pitches and two volumes: Per and Vol are where slides work, OutPer
        // and OutVol are what is heard.  Vibrato, arpeggio, tremolo and tremor only
        // write the second pair, and what they leave there stays until something
        // else sets it.
        void FtRow(Voice v)
        {
            var k = v.Trk;
            k.FtNote = v.HasNewNote ? v.PendingNote : 0;       v.HasNewNote = false;
            k.FtVc   = v.HasNewVolume ? v.PendingVolume : -1;  v.HasNewVolume = false;
            k.FtIns  = v.HasNewWave;                           v.HasNewWave = false;
            if (k.FtIns) v.ActiveWaveSlot = v.PendingWave;
            k.DelayTick = -1; k.Fine = FT_NOFINE; k.StartPos = 0; k.FtVk = 0;

            bool porta = false, off = false, again = false, vib = false, arp = false;
            int offset = -1;
            for (int s = 0; s < Voice.CMD_SLOTS; s++)
            {
                int c = v.ActiveCmd[s], a = v.ActiveArg[s], x = a >> 4, y = a & 15;
                switch (c)
                {
                    case 0x00: arp |= a > 0; break;
                    case 0x03: porta = true; if (a > 0) k.PortaSpeed = a * 4; break;
                    case 0x05: porta = true; break;
                    case 0x04: case 0x06: vib = true; break;
                    case 0x09: offset = a; break;
                    case 0x0E:
                        if (x == 0x5) k.Fine = y * 16 - 128;
                        else if (x == 0xD && y > 0) k.DelayTick = y;
                        else if (a == 0x90) again = true;
                        break;
                    case 0x14: off |= a == 0; break;
                }
            }

            // An arpeggio always lets go of the pitch, vibrato when it isn't continued.
            if (k.FtArp || (k.FtVib && !vib)) k.OutPer = k.Per;
            k.FtArp = arp; k.FtVib = vib;

            if (k.FtNote > 0 && k.FtNote != 0xFF && offset >= 0) k.StartPos = Recall(k, 0x09, offset) * 256;
            if (k.DelayTick >= 0) return;

            int note = k.FtNote;
            if (!again)
            {
                bool vp = k.FtVc >= 0xF0;
                if (vp && (k.FtVc & 15) > 0) k.PortaSpeed = (k.FtVc & 15) * 64;
                // The very first note plays even with a portamento.
                if ((vp || porta) && k.NotePer > 0)
                {
                    if (note == 0xFF) FtKeyOff(v);
                    else if (note > 0 && k.FtSnap != null)
                    {
                        k.Target = FtPeriod(k.FtSnap, MidiFromBuzzNote((byte)note), k.FtFine);
                        k.PortaDir = k.Target == k.Per ? 0 : k.Target > k.Per ? 1 : 2;
                    }
                    if (k.FtIns) { FtResetVolume(k); if (note != 0xFF) FtResetInstrument(k); }
                    return;
                }
                if (off) { FtKeyOff(v); if (k.FtIns) FtResetVolume(k); return; }
                if (note == 0)
                {
                    if (k.FtIns) { FtResetVolume(k); FtResetInstrument(k); }
                    return;
                }
            }
            if (note == 0xFF) FtKeyOff(v); else FtFire(v, note);
            if (k.FtIns) { FtResetVolume(k); if (note != 0xFF) FtResetInstrument(k); }
        }

        static int Recall(TrackState k, int m, int a) { if (a > 0) k.FtMem[m] = a; return k.FtMem[m]; }
        static void FtSetVol(TrackState k, int vol) => k.OutVol = k.Vol = Math.Clamp(vol, 0, 64);
        static void FtSetPer(TrackState k, double per) => k.OutPer = k.Per = Math.Clamp(per, 1.0, 31999.0);
        void FtResetVolume(TrackState k)
        {
            FtSetVol(k, k.DefVol);
            if (PanCommandsParam && k.DefPan >= 0) k.Pan = k.DefPan;
        }

        // Starts a note (0 = the last one again) with the wave of the last wave number.
        void FtFire(Voice v, int note)
        {
            var k = v.Trk;
            if (note > 0) k.NoteMidi = MidiFromBuzzNote((byte)note);
            if (k.NoteMidi < 0) return;
            var snap = WavetableAccess.PickLayerForNote(EnsureWaveSnapshots(v.ActiveWaveSlot), k.NoteMidi);
            if (snap == null) { Fire(v); return; }              // counts the miss
            var ins = _ftInst;
            k.Ins = ins != null && v.ActiveWaveSlot < ins.Length ? ins[v.ActiveWaveSlot] : null;
            if (k.Ins != null && (k.Ins.It != 0 || k.Ins.Med != 0)) k.Ins = null;
            k.DefPan = k.Ins?.Pan ?? -1;
            k.DefVol = Math.Clamp((int)Math.Round(snap.Volume * 64.0), 0, 64);
            k.FtSnap = snap; k.FtFine = k.Fine;
            Fire(v);
            k.NoteSemi = _ftSemi; k.OutPer = k.Per;
        }

        // A wave number restarts the envelope, the fade-out and the oscillators.
        static void FtResetInstrument(TrackState k)
        {
            var i = k.Ins;
            k.KeyOff = false; k.FadeVol = 32768; k.FadeSpeed = i?.Fadeout ?? 0;
            if (i != null && i.HasEnvelope) { k.EnvTick = 0xFFFF; k.EnvPos = 0; }
            if (i != null && i.PanEnvelope.Length >= 2) { k.PanTick = 0xFFFF; k.PanPos = 0; }
            if ((k.VibWave & 4) == 0) k.VibPos = 0;
            if ((k.TremWave & 4) == 0) k.TremPos = 0;
            k.RetrigCnt = 0; k.TremorCnt = 0; k.TremorOn = false;
            k.AvPos = 0; k.AvSweep = 0; k.AvAmp = 0;
            if (i == null || i.VibDepth <= 0) return;
            if (i.VibSweep > 0) k.AvSweep = i.VibDepth * 256 / i.VibSweep; else k.AvAmp = i.VibDepth * 256;
        }

        void FtKeyOff(Voice v)
        {
            var k = v.Trk;
            k.KeyOff = true;
            if (k.Ins == null || !k.Ins.HasEnvelope) FtSetVol(k, 0);
            else
            {
                int x = k.Ins.X(Math.Min(k.EnvPos, k.Ins.Points - 1));
                if (k.EnvTick >= x) k.EnvTick = (x - 1) & 0xFFFF;
            }
            // No ticks run while the song is stopped, so nothing would fade.
            if (!_ftPlaying) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
        }

        // ── Ticks ────────────────────────────────────────────────────────────
        void FtTick(Voice v, int n)
        {
            var k = v.Trk;
            bool delayed = k.DelayTick >= 0;
            if (n > 0 || !delayed) FtVolume(k, n);
            FtPanColumn(k, n);
            if (n > 0 && n == k.DelayTick)
            {
                if (k.FtNote == 0xFF) FtKeyOff(v); else FtFire(v, k.FtNote);
                if (k.FtIns) FtResetVolume(k);
                FtResetInstrument(k);                           // here also without a wave number
                if (k.FtVc >= 0 && k.FtVc <= 0x40) FtSetVol(k, k.FtVc);
                if (k.FtVc >> 4 == 0xC && PanCommandsParam && (k.FtNote != 0xFF || k.FtIns)) k.Pan = (k.FtVc & 15) << 4;
                if (k.RowPan >= 0) k.Pan = k.RowPan;
            }
            for (int s = 0; s < Voice.CMD_SLOTS; s++)
            {
                FtCmd(v, k, n, v.ActiveCmd[s], v.ActiveArg[s], v.ActiveArg[s] >> 4, v.ActiveArg[s] & 15);
                FtPanCommand(k, n, v.ActiveCmd[s], v.ActiveArg[s]);
            }
            FtOutPan(k);

            double env = FtEnvelope(k), per = k.OutPer + FtAutoVibrato(k), vol = k.OutVol / 64.0 * env * (k.FadeVol / 32768.0);
            if (per >= 32000.0 || per < 0.0) vol = 0.0;         // past either end FastTracker stops the wave
            if (k.Per > 0)
            {
                double inc = FtHz(Math.Max(1.0, per)) / _engineRate;
                v.BaseIncrement = inc;
                if (v.HasPendingTrigger) v.PendingInc = inc; else v.Increment = inc;
            }
            k.VolTo = (float)vol * k.Gain; k.VolLeft = 0;
            if (v.HasPendingTrigger) { v.PendingVol = k.VolTo; k.VolStep = 0; }
            else if (RetriggerParam != 0 || v.CurrentGain < 1e-3f) { v.Volume = k.VolTo; k.VolStep = 0; }
            else k.VolStep = Math.Abs(k.VolTo - v.Volume) * FT_CHUNK / Math.Max(FT_CHUNK, (float)_engineRate / 200f);
        }

        // The volume column: 6x down, 7x up, 8x fine down, 9x fine up,
        // Ax vibrato speed, Bx vibrato, Fx tone portamento.
        // FtVk: what FastTracker has in a register afterwards.  Rxy skips tick 0
        // unless it is 0.
        void FtVolume(TrackState k, int n)
        {
            int c = k.FtVc, y = c & 15;
            if (c < 0) return;
            if (c <= 0x40) { if (n == 0) { FtSetVol(k, c); k.FtVk = c; } return; }
            if (n == 0) k.FtVk = c;
            switch (c >> 4)
            {
                case 0x6: if (n > 0) FtSetVol(k, k.Vol - y); break;
                case 0x7: if (n > 0) FtSetVol(k, k.Vol + y); break;
                case 0x8: if (n == 0) { FtSetVol(k, k.Vol - y); k.FtVk = k.Vol; } break;
                case 0x9: if (n == 0) { FtSetVol(k, k.Vol + y); k.FtVk = k.Vol; } break;
                case 0xA: if (n == 0) { k.FtVk = y; if (y > 0) k.VibSpeed = y; } break;
                case 0xB: if (n > 0) { if (y > 0) k.VibDepth = y; FtVibrato(k); } break;
                case 0xC: if (n == 0) k.FtVk = y; break;
                case 0xF: if (n > 0) FtPorta(k); break;
            }
        }

        // A wave number 0..3, at position 0..63: 0 sine, 1 ramp, 2 and 3 square.
        static int FtWave(int wave, int pos, bool negative)
        {
            int i = pos & 31;
            return (wave & 3) == 0 ? PtSine[i] : (wave & 3) == 1 ? (negative ? 255 - i * 8 : i * 8) : 255;
        }

        static void FtVibrato(TrackState k)
        {
            bool neg = k.VibPos >= 32;
            int d = FtWave(k.VibWave, k.VibPos, neg) * k.VibDepth >> 5;
            k.OutPer = k.Per + (neg ? -d : d);
            k.VibPos = (k.VibPos + k.VibSpeed) & 63;
        }

        void FtPorta(TrackState k)
        {
            if (k.PortaDir == 0) return;
            if (k.PortaDir == 2)
            {
                k.Per -= k.PortaSpeed;
                if (k.Per <= k.Target) { k.PortaDir = 1; k.Per = k.Target; }
            }
            else
            {
                k.Per += k.PortaSpeed;
                if (k.Per >= k.Target) k.Per = k.Target;
            }
            k.OutPer = k.Gliss ? FtSemitone(k, 0) : k.Per;
        }

        // The nearest semitone in the note's tuning, then `up` semitones higher.
        // FastTracker looks no further than its note B-7.
        double FtSemitone(TrackState k, int up)
        {
            if (!(k.Per > 0 && k.NotePer > 0)) return k.Per;        // no note yet
            double fine = k.NoteSemi - Math.Round(k.NoteSemi);
            double at = FtAmiga ? 12.0 * Math.Log2(1712.0 / k.Per) : (4608.0 - k.Per) / 64.0;
            int m = Math.Clamp((int)Math.Round(at - fine) + 1, -48, 47);
            while (m > -48 && k.Per >= FtOf(m - 0.5 + fine)) m--;
            return FtOf(Math.Min(m + up + fine, 47.9375));
        }

        static void FtSlideVol(TrackState k, int a)
        {
            a = Recall(k, 0x0A, a);
            FtSetVol(k, a > 15 ? k.Vol + (a >> 4) : k.Vol - a);
        }

        void FtCmd(Voice v, TrackState k, int n, int c, int a, int x, int y)
        {
            if (n == 0)
            {
                if (k.DelayTick >= 0 && c == 0x0E && x == 0xD) return;
                switch (c)
                {
                    case 0x0C: FtSetVol(k, a); break;
                    case 0x0E:
                        switch (x)
                        {
                            case 0x1: FtSetPer(k, k.Per - 4 * Recall(k, 0x22, y)); break;
                            case 0x2: FtSetPer(k, k.Per + 4 * Recall(k, 0x23, y)); break;
                            case 0x3: k.Gliss = y != 0; break;
                            case 0x4: k.VibWave = y; break;
                            case 0x7: k.TremWave = y; break;
                            case 0xA: FtSetVol(k, k.Vol + Recall(k, 0x24, y)); break;
                            case 0xB: FtSetVol(k, k.Vol - Recall(k, 0x25, y)); break;
                            case 0xC: if (y == 0) FtSetVol(k, 0); break;
                        }
                        break;
                    case 0x0F: if (a > 0 && a < 0x20) _speedNow = a; break;
                    case 0x15: FtSetEnvelope(k, a); break;
                    case 0x1B:
                        if (y > 0) k.RetrigTicks = y;
                        Recall(k, 0x1B, x);
                        if (k.FtVk == 0) FtRetrig(v, k);
                        break;
                    case 0x21:
                        if (x == 1) FtSetPer(k, k.Per - Recall(k, 0x26, y));
                        else if (x == 2) FtSetPer(k, k.Per + Recall(k, 0x27, y));
                        break;
                }
                return;
            }
            switch (c)
            {
                case 0x00:                                              // counts down from the end of the row
                    if (a == 0) break;
                    int left = _speedNow - n, t = left < 16 ? left % 3 : left == 16 ? 0 : 2;
                    k.OutPer = t == 0 ? k.Per : FtSemitone(k, t == 1 ? x : y);
                    break;
                case 0x01: FtSetPer(k, k.Per - 4 * Recall(k, 0x01, a)); break;
                case 0x02: FtSetPer(k, k.Per + 4 * Recall(k, 0x02, a)); break;
                case 0x03: FtPorta(k); break;
                case 0x04:
                    if (y > 0) k.VibDepth = y;
                    if (x > 0) k.VibSpeed = x;
                    FtVibrato(k);
                    break;
                case 0x05: FtPorta(k); FtSlideVol(k, a); break;
                case 0x06: FtVibrato(k); FtSlideVol(k, a); break;
                case 0x07:
                    if (y > 0) k.TremDepth = y;
                    if (x > 0) k.TremSpeed = x;
                    // The ramp looks at vibrato's half of the wave, as FastTracker does.
                    int d = FtWave(k.TremWave, k.TremPos, k.VibPos >= 32) * k.TremDepth >> 6;
                    k.OutVol = Math.Clamp(k.Vol + (k.TremPos >= 32 ? -d : d), 0, 64);
                    k.TremPos = (k.TremPos + k.TremSpeed) & 63;
                    break;
                case 0x0A: FtSlideVol(k, a); break;
                case 0x0E:
                    if (x == 0x9 && y > 0 && n % y == 0) { FtAgain(v, k); FtResetInstrument(k); }
                    else if (x == 0xC && n == y) FtSetVol(k, 0);
                    break;
                case 0x14: if (n == (a & 31)) FtKeyOff(v); break;
                case 0x1B: FtRetrig(v, k); break;
                case 0x1D:
                    a = Recall(k, 0x1D, a);
                    if (--k.TremorCnt < 0) { k.TremorOn = !k.TremorOn; k.TremorCnt = k.TremorOn ? a >> 4 : a & 15; }
                    k.OutVol = k.TremorOn ? k.Vol : 0;
                    break;
            }
        }

        // Plays the last note again, from the start and without E5x.
        void FtAgain(Voice v, TrackState k)
        {
            k.StartPos = 0; k.Fine = FT_NOFINE;
            FtFire(v, 0);
        }

        void FtRetrig(Voice v, TrackState k)
        {
            if (++k.RetrigCnt < k.RetrigTicks) return;
            k.RetrigCnt = 0;
            int vol = k.Vol, x = k.FtMem[0x1B];
            FtSetVol(k, x == 6 ? (vol >> 1) + (vol >> 3) + (vol >> 4) : RetrigVol(vol, x));
            if (k.FtVc >= 0 && k.FtVc <= 0x40) FtSetVol(k, k.FtVc);
            FtAgain(v, k);
        }

        // ── Instrument: envelope, fade-out, auto-vibrato ─────────────────────
        // EnvAmp and EnvStep are the envelope's value and slope, times 256.
        static double FtEnvelope(TrackState k)
        {
            var i = k.Ins;
            if (k.KeyOff)
            {
                if (k.FadeSpeed > k.FadeVol) k.FadeVol = k.FadeSpeed = 0;
                else k.FadeVol -= k.FadeSpeed;
            }
            if (i == null || !i.HasEnvelope) return 1.0;

            return EnvRun(i.Envelope, i.Sustain, i.LoopStart, i.LoopEnd, k.KeyOff, ref k.EnvTick, ref k.EnvPos, ref k.EnvAmp, ref k.EnvStep);
        }

        // One tick of an envelope, 0..1.  sustain and loopEnd: point numbers, -1 = none.
        static double EnvRun(int[] e, int sustain, int loopStart, int loopEnd, bool keyOff, ref int tick, ref int pos, ref int amp, ref int step)
        {
            int points = e.Length / 2, p = Math.Min(pos, points - 1), val;
            tick = (tick + 1) & 0xFFFF;
            if (tick == e[p * 2])
            {
                amp = e[p * 2 + 1] * 256;
                if (loopEnd >= 0 && p == loopEnd && !(sustain >= 0 && p == sustain && keyOff))
                {
                    p = loopStart; tick = e[p * 2]; amp = e[p * 2 + 1] * 256;
                }
                step = 0;
                if (++p < points && !(sustain >= 0 && !keyOff && p - 1 == sustain))
                {
                    pos = p;
                    int dx = e[p * 2] - e[p * 2 - 2];
                    if (dx > 0) step = (e[p * 2 + 1] - e[p * 2 - 1]) * 256 / dx;
                }
                val = amp;
            }
            else
            {
                val = amp += step;
                if (val < 0 || val >= 65 * 256) { val = val < 0 ? 0 : 64 * 256; step = 0; }
            }
            return Math.Min(val, 64 * 256) / 16384.0;
        }

        static void FtSetEnvelope(TrackState k, int tick)
        {
            var i = k.Ins;
            if (i == null) return;
            if (i.HasEnvelope) EnvSeek(i.Envelope, tick, ref k.EnvTick, ref k.EnvPos, ref k.EnvAmp, ref k.EnvStep);
            // FastTracker looks at the volume envelope's sustain switch here.
            if (i.HasSustain && i.PanEnvelope.Length >= 2) EnvSeek(i.PanEnvelope, tick, ref k.PanTick, ref k.PanPos, ref k.PanAmp, ref k.PanStep);
        }

        static void EnvSeek(int[] e, int tick, ref int at, ref int pos, ref int amp, ref int step)
        {
            int points = e.Length / 2, p = 1;
            at = (tick - 1) & 0xFFFF;
            while (p < points && tick >= e[p * 2]) p++;
            if (p < points && tick == e[p * 2 - 2]) { pos = p - 1; return; }      // the point itself comes next
            if (p < points && e[p * 2] > e[p * 2 - 2])
            {
                step = (e[p * 2 + 1] - e[p * 2 - 1]) * 256 / (e[p * 2] - e[p * 2 - 2]);
                amp = e[p * 2 - 1] * 256 + step * (tick - e[p * 2 - 2] - 1);
                pos = p;
                return;
            }
            pos = p - 1; step = 0; amp = e[p * 2 - 1] * 256;
        }

        static double FtAutoVibrato(TrackState k)
        {
            var i = k.Ins;
            if (i == null || i.VibDepth <= 0) return 0;
            int amp = k.AvAmp;
            if (k.AvSweep > 0)
            {
                amp = k.AvSweep;
                if (!k.KeyOff)
                {
                    amp += k.AvAmp;
                    if (amp >> 8 > i.VibDepth) { amp = i.VibDepth << 8; k.AvSweep = 0; }
                    k.AvAmp = amp;
                }
            }
            k.AvPos = (k.AvPos + i.VibRate) & 255;
            int w = i.VibType == 1 ? (k.AvPos > 127 ? 64 : -64)
                  : i.VibType == 2 ? (((k.AvPos >> 1) + 64) & 127) - 64
                  : i.VibType == 3 ? ((-(k.AvPos >> 1) + 64) & 127) - 64
                  : (int)Math.Round(-64.0 * Math.Sin(k.AvPos * Math.PI / 128.0));
            return w * amp >> 14;
        }

        // ── Rendering, with the volume ramp ──────────────────────────────────
        const int FT_CHUNK = 16;

        void FtRender(int t, Voice v, float[] L, float[] R, int n, Interp interp, bool emulate, in DacBlock dac, int at, Voice shadow = null)
        {
            var k = v.Trk;
            while (n > 0 && k.VolStep > 0 && !v.HasPendingTrigger && (k.VolLeft > 0 || v.Volume != k.VolTo))
            {
                // A step can run on into the next block, so the ramp doesn't depend on where blocks end.
                if (k.VolLeft <= 0) { k.VolLeft = FT_CHUNK; v.Volume = v.Volume < k.VolTo ? Math.Min(k.VolTo, v.Volume + k.VolStep) : Math.Max(k.VolTo, v.Volume - k.VolStep); }
                int m = Math.Min(n, k.VolLeft);
                RenderVoice(t, v, L, R, m, interp, emulate, in dac, at, shadow);
                at += m; n -= m; k.VolLeft -= m;
            }
            if (n > 0) RenderVoice(t, v, L, R, n, interp, emulate, in dac, at, shadow);
        }

        // ── Status bar ───────────────────────────────────────────────────────
        static readonly string[] FtCmds =
        {
            "Arpeggio", "Slide up", "Slide down", "Tone portamento", "Vibrato", "Portamento + volume slide",
            "Vibrato + volume slide", "Tremolo", "Pan 00-FE", "Sample offset (x256)", "Volume slide",
            "Position jump (ignored)", "Set volume 00-40", "Pattern break (ignored)", "Extended", "Speed 01-1F (tempo ignored)",
            "G  Global volume (ignored)", "H  Global volume slide (ignored)", "(no effect)", "(no effect)", "K  Key off at tick",
            "L  Envelope position", "(no effect)", "(no effect)", "(no effect)", "P  Pan slide", "(no effect)",
            "R  Retrigger + volume", "(no effect)", "T  Tremor", "(no effect)", "(no effect)", "(no effect)", "X  Extra fine slide",
        };

        static string DescribeFtVolume(int c)
        {
            string s = (c >> 4) switch
            {
                0x6 => "Volume down", 0x7 => "Volume up", 0x8 => "Fine volume down", 0x9 => "Fine volume up",
                0xA => "Vibrato speed", 0xB => "Vibrato depth", 0xF => "Tone portamento",
                0xC => "Pan", 0xD => "Pan slide left", 0xE => "Pan slide right", _ => "(no effect)",
            };
            return $"{c:X2}  {s}";
        }
    }
}

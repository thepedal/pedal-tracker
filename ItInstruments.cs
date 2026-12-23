// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - Impulse Tracker instruments (v2.6).
//
// Volume, pan and pitch (or filter) envelopes, fade-out, auto-vibrato, filter
// settings and sustain loops.  They belong to a wave, like FastTracker 2's, and
// are kept in the same list (Instruments.cs) with It = 1.  A wave without them
// plays as in 2.3: a note-off stops the note.
//
//   - A note-off lets go of the sustain points and the sustain loop.  The note
//     fades out if it has no volume envelope, if that envelope loops, or once
//     the envelope has reached its end.
//   - A note restarts the envelopes, with or without a wave number.  With Carry
//     they go on where they were, unless the last note was let go.
//   - Command 1B stands for the notes ReBuzz doesn't have: 00 cut, 01 fade.
//
// Notes that ring on under the next one are in Ringing.cs.

using System;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        XmInstrument ItInstrumentOf(int wave)
        {
            var a = _ftInst;
            var i = a != null && wave > 0 && wave < a.Length ? a[wave] : null;
            return i != null && i.It != 0 ? i : null;
        }

        // A new note.  keepSample: goes on with the sample as it is; keepEnv: a portamento without Compatible Gxx.
        void ItStart(Voice v, bool keepSample = false, bool keepEnv = false)
        {
            var k = v.Trk; var i = ItInstrumentOf(v.ActiveWaveSlot); var was = k.Ins;
            k.Ins = i;
            if (i == null) { k.NewNote = NNA_CUT; return; }
            bool same = was != null && was.Group == i.Group && (v.Active || k.RungOn) && !k.KeyOff;
            k.RungOn = false;
            if (!(keepEnv || same && i.VolCarry != 0)) k.EnvPos = -1;
            if (!(keepEnv || same && i.PanCarry != 0)) k.PanPos = -1;
            if (!(keepEnv || same && i.PitchCarry != 0)) k.PitPos = -1;
            k.KeyOff = false; k.Fading = false; k.FadeVol = 1024;
            k.EnvHold = false; k.PanHold = false; k.PitHold = false;
            if (i.Cutoff >= 0) { k.Cutoff = i.Cutoff; k.FltDirty = true; }
            if (i.Resonance >= 0) { k.Resonance = i.Resonance; k.FltDirty = true; }
            if (keepSample) return;
            k.NewNote = i.NewNote;
            k.AvPos = 0; k.AvAmp = 0;
            k.SusArm = i.WaveSusEnd > i.WaveSusStart;
        }

        void ItKeyOff(Voice v)
        {
            var k = v.Trk; var i = k.Ins;
            if (i == null) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; return; }
            k.OffNow = !k.KeyOff;
            k.KeyOff = true; k.SusArm = false;
            if (v.SusOn) { v.SusOn = false; v.PingPongDir = 1; v.Wrapped = false; }
            if (!i.HasEnvelope || i.Loop) k.Fading = true;
            // No ticks run while the song is stopped, so nothing would fade.
            if (!_ftPlaying) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
        }

        // One tick: the position moves first, then the point is read.
        static double ItEnvelope(int[] e, int sus, int susEnd, int ls, int le, bool off, bool offNow, bool hold, ref int pos, out bool end)
        {
            int last = e.Length / 2 - 1;
            if (!hold) pos++;
            // Let go on the very tick the sustain loop ends, it goes round once more.
            if (sus >= 0 && (!off || offNow)) { if (pos > e[susEnd * 2]) pos = e[sus * 2]; }
            else if (le >= 0) { if (pos > e[le * 2]) pos = e[ls * 2]; }
            end = pos > e[last * 2] && !(sus >= 0 && !off) && le < 0;
            if (pos > e[last * 2]) { pos = e[last * 2] + 1; return e[last * 2 + 1]; }
            // Of two points on one tick the first counts there, the second from then on.
            int p = 0;
            while (e[p * 2] < pos) p++;
            if (e[p * 2] == pos || p == 0) return e[p * 2 + 1];
            return e[p * 2 - 1] + (double)(e[p * 2 + 1] - e[p * 2 - 1]) * (pos - e[p * 2 - 2]) / (e[p * 2] - e[p * 2 - 2]);
        }

        // Runs once a tick.  Returns the factor for the volume; bend is in semitones.
        double ItInstrumentTick(Voice v, out double bend)
        {
            var k = v.Trk; var i = k.Ins; bend = 0;
            if (i == null) return 1.0;
            bool off = k.KeyOff, now = k.OffNow; k.OffNow = false;
            double vol = i.Level / 8192.0;

            // An envelope paused on the note's own row hasn't started: it does nothing.
            if (i.HasEnvelope && !(k.EnvHold && k.EnvPos < 0))
            {
                double y = ItEnvelope(i.Envelope, i.Sustain, i.SustainEnd, i.LoopStart, i.LoopEnd, off, now, k.EnvHold, ref k.EnvPos, out bool end);
                vol *= y / 64.0;
                if (end) { k.Fading = true; if (y <= 0) k.FadeVol = 0; }
            }
            if (k.Fading) k.FadeVol = Math.Max(0, k.FadeVol - i.Fadeout);
            if (k.FadeVol <= 0) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
            vol *= k.FadeVol / 1024.0;

            if (i.PanEnvelope.Length >= 2 && !(k.PanHold && k.PanPos < 0))
            {
                double y = ItEnvelope(i.PanEnvelope, i.PanSustain, i.PanSustainEnd, i.PanLoopStart, i.PanLoopEnd, off, now, k.PanHold, ref k.PanPos, out _) - 32.0;
                if (PanCommandsParam) k.OutPan = Math.Clamp(k.OutPan + (int)Math.Round(y * (k.OutPan >= 128 ? 256 - k.OutPan : k.OutPan) / 32.0), 0, 256);
            }

            double cut = 64.0;
            if (i.PitchEnvelope.Length >= 2 && !(k.PitHold && k.PitPos < 0))
            {
                double y = ItEnvelope(i.PitchEnvelope, i.PitchSustain, i.PitchSustainEnd, i.PitchLoopStart, i.PitchLoopEnd, off, now, k.PitHold, ref k.PitPos, out _);
                if (i.PitchIsFilter != 0) cut = y; else bend = (y - 32.0) / 2.0;
            }
            if (cut != k.FltEnv) { k.FltEnv = cut; k.FltDirty = true; }

            if (i.VibDepth > 0 && i.VibRate > 0)
            {
                k.AvAmp = Math.Min(i.VibDepth * 256, k.AvAmp + i.VibSweep * 2);
                k.AvPos = (k.AvPos + i.VibRate) & 255;
                int w = i.VibType == 1 ? 64 - (k.AvPos + 1) / 2 : i.VibType == 2 ? (k.AvPos < 128 ? 64 : 0) : i.VibType == 3 ? ItWave(3, k.AvPos) : ItWave(0, k.AvPos);
                bend += w * (double)k.AvAmp / (64.0 * 256.0 * 64.0);
            }
            return vol;
        }

        void ItSwitch(Voice v, TrackState k, int y)          // S7x
        {
            switch (y)
            {
                case 0x0: case 0x1: case 0x2: RingActionAll(v, y); break;
                case 0x3: case 0x4: case 0x5: case 0x6: k.NewNote = y - 3; break;
                case 0x7: k.EnvHold = true; break;  case 0x8: k.EnvHold = false; break;
                case 0x9: k.PanHold = true; break;  case 0xA: k.PanHold = false; break;
                case 0xB: k.PitHold = true; break;  case 0xC: k.PitHold = false; break;
            }
        }
    }
}

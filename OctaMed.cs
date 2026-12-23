// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - OctaMED sounds (v2.8): synth and hybrid instruments, and the
// hold and decay that an instrument brings along.
//
// They belong to a wave, like the instruments of the other trackers, and are kept
// in the same list (Instruments.cs) with Med = 1.  The waveforms of a synth sound
// lie one after the other in its wave.  Two small programs run while a note plays:
//
//   - The volume list: a volume 00-40, or a command.  F0 speed, F1 wait, F2/F3
//     volume down/up at every step, F4/F5 a waveform as the envelope, once or
//     looping, F6 no envelope, FA jump in the other list, FB halt, FE jump, FF end.
//   - The waveform list: a waveform's number, or a command.  F0, F1, FA, FB, FE and
//     FF as above, F2/F3 pitch down/up at every step, F4/F5 vibrato depth and speed,
//     F6 pitch back to the note's, F7 vibrato waveform, FC ... FD an arpeggio.
//
// As on the Amiga, a new waveform starts when the old one has gone round.
//
// In OctaMED a note stays held while the row below has its instrument number and no
// note.  A pattern can't look ahead, so Pedal ReTracker writes command 38 on the rows
// where that matters: the hold doesn't run on such a row.

using System;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        XmInstrument MedSoundOf(int wave)
        {
            var a = _ftInst;
            var i = a != null && wave > 0 && wave < a.Length ? a[wave] : null;
            return i != null && i.Med != 0 ? i : null;
        }

        void MedStart(TrackState k, int wave)
        {
            var i = k.Ins = MedSoundOf(wave);
            k.SynOn = i != null && i.Synth;
            if (!k.SynOn) return;
            k.SynFresh = true;
            for (int s = 0; s < 2; s++) { k.SynPos[s] = k.SynCount[s] = k.SynWait[s] = 0; k.SynSpeed[s] = s == 0 ? i.VolSpeed : i.WaveSpeed; }
            k.SynShape = 0;                 // the volume stays where the last synth note left it
            k.SynVolStep = k.SynPer = k.SynPerStep = 0;
            k.SynEnv = k.SynArp = k.SynVibShape = -1;
            k.SynEnvPos = k.SynArpPos = k.SynVibPos = k.SynVibSpeed = k.SynVibDepth = 0; k.SynEnvLoop = false;
        }

        // The note on tick n, late or once more.  Its hold goes on, and longer: OctaMED adds the number of the tick.
        void MedAgain(Voice v, TrackState k, int n)
        {
            int hold = k.HoldLeft;
            Fire(v);
            if (hold >= 0) k.HoldLeft = hold + n;
        }

        // Of two vibratos on a row, or two arpeggios, only the second is heard.
        static void MedBend(TrackState k, ref double part, double x) { k.Bend += x - part; part = x; }

        // A point of a waveform, -128..127.
        static int ShapePoint(Voice v, XmInstrument i, int shape, int at)
        {
            var snap = v.HasPendingTrigger ? v.PendingSnap : v.Snap;
            if (snap == null || shape * 2 >= i.Shapes.Length) return 0;
            int x = i.Shapes[shape * 2] + at, end = i.Shapes[shape * 2 + 1] > 0 ? i.Shapes[shape * 2 + 1] : snap.Length;
            return x < end && x < snap.Length ? Math.Clamp((int)Math.Round(snap.L[snap.PadHead + x] * 128f), -128, 127) : 0;
        }

        void SetShape(Voice v, TrackState k, int shape)
        {
            var h = k.Ins.Shapes;
            if (shape * 2 >= h.Length || shape == k.SynShape) return;
            var snap = v.HasPendingTrigger ? v.PendingSnap : v.Snap;
            int start = h[shape * 2], end = h[shape * 2 + 1];
            if (snap == null || start >= snap.Length || end > snap.Length) return;
            k.SynShape = shape;
            if (v.HasPendingTrigger)
            {
                v.PendingPos = start; v.PendingSus = end > 0; v.PendingSusPing = false; v.PendingSusStart = start; v.PendingSusEnd = end;
                return;
            }
            v.Swap = true; v.SwapStart = start; v.SwapEnd = end;
            // At once when the note has only just begun, or a sample without a loop has ended.
            bool over = !v.Active || v.TargetGain <= 0f;
            if (!k.SynFresh && !over) return;
            v.Pos = v.TakeSwap(); v.InLoop = false;
            if (over) { v.Active = true; v.CurrentGain = v.TargetGain = 1f; v.Dac.IdxLast = int.MinValue; v.Dac.Since = 0; }
        }

        // One step of a list, when its time has come.
        void MedListStep(Voice v, TrackState k, XmInstrument i, int s)
        {
            if (--k.SynCount[s] > 0) return;
            k.SynCount[s] = k.SynSpeed[s];

            if (s == 0)
            {
                k.SynVol = Math.Clamp(k.SynVol + k.SynVolStep, 0, 64);
                if (k.SynEnv >= 0)
                {
                    k.SynVol = Math.Clamp((ShapePoint(v, i, k.SynEnv, k.SynEnvPos) + 128) >> 2, 0, 64);
                    if (k.SynEnvPos < 127) k.SynEnvPos++; else if (k.SynEnvLoop) k.SynEnvPos = 0; else k.SynEnv = -1;
                }
            }
            else k.SynPer -= k.SynPerStep;
            if (k.SynWait[s] > 0 && --k.SynWait[s] > 0) return;

            var list = s == 0 ? i.VolList : i.WaveList;
            int Next() { int p = k.SynPos[s]++; return p < list.Length ? list[p] : 0; }      // OctaMED's lists have 128 lines, the rest of them 0
            for (int guard = 0; guard < 300; guard++)
            {
                if (k.SynPos[s] >= 128) return;
                int b = Next();
                switch (b)
                {
                    case 0xFF: case 0xFB: k.SynPos[s]--; return;
                    case 0xFE: k.SynPos[s] = Next(); guard += 25; continue;     // a jump that leads nowhere
                    case 0xFA: { int o = 1 - s; k.SynPos[o] = Next(); k.SynWait[o] = 0; continue; }
                    case 0xF1: k.SynWait[s] = Next(); return;
                    case 0xF0: k.SynSpeed[s] = Next(); continue;
                }
                if (s == 0)
                {
                    switch (b)
                    {
                        case 0xF5: case 0xF4: k.SynEnv = Next(); k.SynEnvPos = 0; k.SynEnvLoop = b == 0xF5; continue;
                        case 0xF3: k.SynVolStep = Next(); continue;
                        case 0xF2: k.SynVolStep = -Next(); continue;
                        case 0xF6: k.SynEnv = -1; continue;
                    }
                    if (b < 0x80) k.SynVol = Math.Min(b, 64);
                    return;
                }
                switch (b)
                {
                    case 0xFD: continue;
                    case 0xFC:
                        k.SynArp = k.SynArpPos = k.SynPos[s];
                        if (k.SynArp >= list.Length || list[k.SynArp] >= 0x80) k.SynArp = -1;
                        while (k.SynPos[s] < list.Length && list[k.SynPos[s]] < 0x80) k.SynPos[s]++;
                        if (k.SynPos[s] < list.Length) k.SynPos[s]++;
                        continue;
                    case 0xF7: k.SynVibShape = Next(); continue;
                    case 0xF6: k.SynPer = 0; continue;
                    case 0xF5: k.SynVibSpeed = Next() + 1; continue;
                    case 0xF4: k.SynVibDepth = Next(); continue;
                    case 0xF3: k.SynPerStep = Next(); continue;
                    case 0xF2: k.SynPerStep = -Next(); continue;
                }
                if (b >= 0x80) return;
                SetShape(v, k, b);
                return;
            }
        }

        // The period of a note in an arpeggio.  OctaMED's tables end at B-3 and then repeat
        // their last octave, so what lies above that sounds an octave or more lower.
        double MedArp(Voice v, int midi, int fold)
        {
            // By the wave that is playing: a wave number alone may have come after it.
            var k = v.Trk; int slot = v.ActiveWaveSlot, fine = k.Fine; v.ActiveWaveSlot = k.SndWave; k.Fine = k.SndFine;
            double p = PeriodOf(v, midi, out var snap, fold);
            double root = snap != null && snap.SampleRate > 0 ? PAL / snap.SampleRate : 0;      // an Amiga sample's root is C-2: 428, and 407 to 453 with finetune
            if (root > 406.0 && root < 454.0 && midi - snap.RootNote > 23) p = PeriodOf(v, snap.RootNote + 12 + (midi - snap.RootNote) % 12, out _, fold);
            v.ActiveWaveSlot = slot; k.Fine = fine;
            return p;
        }

        // Runs once a tick.  Changes the period and returns the factor for the volume.
        double MedSoundTick(Voice v, TrackState k, ref double per)
        {
            var i = k.Ins;
            MedListStep(v, k, i, 0);
            MedListStep(v, k, i, 1);
            k.SynFresh = false;

            if (k.SynArp >= 0)
            {
                // These notes take the place of the note itself, slides included.
                per = MedArp(v, k.SndMidi + i.WaveList[k.SynArpPos], k.Fold);
                if (++k.SynArpPos >= i.WaveList.Length || i.WaveList[k.SynArpPos] >= 0x80) k.SynArpPos = k.SynArp;
            }
            int bend = k.SynPer;
            if (k.SynVibDepth > 0)
            {
                int at = (k.SynVibPos >> 4) & 31;
                bend += ((k.SynVibShape < 0 ? MedSine(at * 2) : ShapePoint(v, i, k.SynVibShape, at)) * k.SynVibDepth) >> 8;
                k.SynVibPos = (k.SynVibPos + k.SynVibSpeed) & 0xFFFF;
            }
            per += bend * Math.Max(1, k.Fold);
            int vol = Math.Max(1, k.Vol);
            return (double)((k.SynVol * vol) >> 6) / vol;
        }
    }
}

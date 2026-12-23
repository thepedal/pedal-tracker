// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - track panning (v2.5).
//
// Every track has a pan, 0 (left) to 256 (right), 128 = centre.  The Pan column
// sets it in every mode.  In the tracker modes the modules' own pan commands set
// it too, but only with Pan Commands on: songs made before 2.5 may hold such
// commands, which did nothing then.
//
// Pan is applied to a track after it is rendered, piece by piece between ticks,
// so it reaches both the master mix and the track's own output.  A track in the
// centre is not touched at all.

using System;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        // The gains of the two sides; both are 1 in the centre, whatever the law.
        void PanGains(int pan, out float l, out float r)
        {
            double x = Math.Clamp(pan, 0, 256) / 128.0 - 1.0;
            switch (PanLawParam)
            {
                case 1:  l = (float)Math.Sqrt(1.0 - x); r = (float)Math.Sqrt(1.0 + x); break;
                case 2:  l = (float)(1.0 - x);          r = (float)(1.0 + x);          break;
                default: l = (float)Math.Min(1.0, 1.0 - x); r = (float)Math.Min(1.0, 1.0 + x); break;
            }
        }

        // The Pan column's value: 00 left, 80 centre, FE (its highest) right.
        static int PanOfColumn(int v) => v >= 0xFE ? 256 : v;

        // Samples until Render() reaches the pending note: it fades out first.
        static int FadeLeft(Voice v) => v.HasPendingTrigger ? Math.Max(0, (int)Math.Ceiling(v.CurrentGain * 64f) - 1) : 0;

        // hold: samples at the start that still belong to the previous note, which
        // keeps its place.  After them the new note starts at its own.
        void ApplyPan(Voice v, float[] L, float[] R, int at, int n, int hold)
        {
            var k = v.Trk;
            if (k.OutPan == 128 && k.PanL == 1f && k.PanR == 1f) { k.PanFresh = false; return; }
            PanGains(k.OutPan, out float tl, out float tr);
            int i = at, end = at + n;
            if (hold > 0)
            {
                for (int stop = Math.Min(end, at + hold); i < stop; i++) { L[i] *= k.PanL; R[i] *= k.PanR; }
                if (hold >= n) return;
                k.PanFresh = true;
            }
            if (k.PanFresh || (RetriggerParam != 0 && _mode != MODE_MATILDE)) { k.PanL = tl; k.PanR = tr; k.PanFresh = false; }
            // A change under a sounding note takes 64 samples a full side.
            const float STEP = 1f / 64f;
            for (; i < end && (k.PanL != tl || k.PanR != tr); i++)
            {
                k.PanL += Math.Clamp(tl - k.PanL, -STEP, STEP); k.PanR += Math.Clamp(tr - k.PanR, -STEP, STEP);
                L[i] *= k.PanL; R[i] *= k.PanR;
            }
            if (tl != 1f || tr != 1f) for (; i < end; i++) { L[i] *= tl; R[i] *= tr; }
        }

        // ── The modules' commands ────────────────────────────────────────────
        static int Nibble(int y) => y * 17;                                     // 0..F -> 0..255
        static void SetPan(TrackState k, int pan) => k.OutPan = k.Pan = Math.Clamp(pan, 0, 256);

        void PanCommand(TrackState k, int n, int c, int a, int x, int y)
        {
            if (!PanCommandsParam) return;
            switch (_mode)
            {
                case MODE_PT:
                case MODE_FT1:
                    if (n > 0) break;
                    if (c == 0x08) SetPan(k, a); else if (c == 0x0E && x == 0x8) SetPan(k, Nibble(y));
                    break;
                case MODE_MED:
                    if (n == 0 && c == 0x2E && Math.Abs((int)(sbyte)a) <= 16) SetPan(k, 128 + (sbyte)a * 8);
                    break;
                case MODE_S3M:
                    if (n > 0) break;
                    if (c == 0x13 && x == 0x8) SetPan(k, Nibble(y));
                    else if (c == 0x18) { if (a <= 0x80) SetPan(k, a * 2); else if (a == 0xA4) SetPan(k, 128); }     // XA4: surround
                    break;
                case MODE_IT:
                    if (c == 0x13 && x == 0x8 && n == 0) { k.Brello = 0; SetPan(k, Nibble(y)); }
                    else if (c == 0x18 && n == 0) { k.Brello = 0; SetPan(k, a); }
                    else if (c == 0x10)
                    {
                        int d = 0;
                        if (y == 15 && x > 0) { if (n == 0) d = -x; }           // PxF fine left
                        else if (x == 15 && y > 0) { if (n == 0) d = y; }       // PFx fine right
                        else if (n > 0 && (x == 0 || y == 0)) d = y - x;        // P0x right, Px0 left
                        if (d != 0) SetPan(k, k.Pan + d * 4);
                        k.OutPan = Math.Clamp(k.Pan + k.Brello, 0, 256);
                    }
                    else if (c == 0x19)
                    {
                        // The offset stays after the command, until the pan is set or a note starts.
                        k.Brello = ItWave(k.BrelloWave, k.BrelloPos) * k.BrelloDepth + 2 >> 3;
                        k.BrelloPos = (k.BrelloPos + k.BrelloSpeed) & 255;
                        k.OutPan = Math.Clamp(k.Pan + k.Brello, 0, 256);
                    }
                    break;
            }
        }

        // FastTracker 2: the volume column, 8xx, Pxy, and the instrument's pan envelope.
        void FtPanColumn(TrackState k, int n)
        {
            int c = k.FtVc, y = c & 15;
            if (!PanCommandsParam || c < 0xC0 || c >= 0xF0 || (n == 0 && k.DelayTick >= 0)) return;
            switch (c >> 4)
            {
                case 0xC: if (n == 0) k.Pan = y << 4; break;
                case 0xD: if (n > 0) k.Pan = y == 0 ? 0 : Math.Max(0, k.Pan - y); break;      // D0 jumps to the left, as in FastTracker
                case 0xE: if (n > 0) k.Pan = Math.Min(255, k.Pan + y); break;
            }
        }

        void FtPanCommand(TrackState k, int n, int c, int a)
        {
            if (!PanCommandsParam) return;
            if (c == 0x08 && n == 0) k.Pan = a;
            else if (c == 0x19 && n > 0)
            {
                a = Recall(k, 0x19, a);
                k.Pan = a > 15 ? Math.Min(255, k.Pan + (a >> 4)) : Math.Max(0, k.Pan - a);
            }
        }

        // What is heard: the track's pan, moved by the envelope as far as there is room.
        void FtOutPan(TrackState k)
        {
            k.OutPan = k.Pan;
            var i = k.Ins;
            if (!PanCommandsParam || i == null || i.PanEnvelope.Length < 2) return;
            int val = (int)Math.Round(64 * 256 * EnvRun(i.PanEnvelope, i.PanSustain, i.PanLoopStart, i.PanLoopEnd, k.KeyOff, ref k.PanTick, ref k.PanPos, ref k.PanAmp, ref k.PanStep));
            k.OutPan = Math.Clamp(k.Pan + ((val - 32 * 256) * (128 - Math.Abs(k.Pan - 128)) >> 13), 0, 256);
        }

        static string DescribePan(int v)
        {
            int p = PanOfColumn(v);
            return p == 128 ? "80  (centre)" : string.Format("{0:X2}  ({1} {2:0} %)", v, p < 128 ? "left" : "right", Math.Abs(p - 128) / 1.28);
        }
    }
}

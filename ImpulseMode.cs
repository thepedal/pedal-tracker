// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - Impulse Tracker mode (v2.3).
//
// Uses the row and tick engine of TrackerModes.cs.  Commands are letters:
// 01 = A ... 1A = Z.  What differs from Scream Tracker 3:
//
//   - Every command remembers its own last argument (D K L share one, so do
//     E F, and G joins them unless Compatible Gxx is set).
//   - Slides are linear: 64 steps to the semitone, whatever the pitch.  The
//     Amiga slides option moves the period instead.
//   - Vibrato, tremolo and tremor run on the first tick too, unless Old
//     Effects is set.
//   - Mxx and Nxx set a channel volume on top of the note's volume.
//   - Zxx drives a resonant low-pass filter on the track.
//
// k.Per is a period on Scream Tracker's clock, not rounded, so Period and
// pitch can both be slid.
//
// Instruments are in ItInstruments.cs.  A track plays one note at a time, so
// there are no new note actions.

using System;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        const int A = 1, D = 4, E = 5, F = 6, G = 7, H = 8, I = 9, J = 10, K_ = 11, L_ = 12, M_ = 13, N_ = 14, O_ = 15, P_ = 16,
                  Q = 17, R_ = 18, S_ = 19, U = 21, Y_ = 25, Z = 26;

        // Row data: memories, and what has to be known before the note starts.
        void ItRow(Voice v, TrackState k, int slot, int c, int a, ref bool porta, ref int offset)
        {
            int m = c == K_ || c == L_ ? D : c == F ? E : c;
            if (m == D || m == E || m == I || m == J || m == N_ || m == O_ || m == Q || m == S_ || m == P_)
            {
                if (a > 0) k.ItMem[m] = a; else a = k.ItMem[m];
                v.ActiveArg[slot] = (byte)a;
            }
            int x = a >> 4, y = a & 15;
            switch (c)
            {
                case A: if (a > 0) _speedNow = a; break;
                case E:
                case F: if (!ItCompatG) k.PortaSpeed = a; break;
                case G:
                    if (a > 0) { k.PortaSpeed = a; if (!ItCompatG) k.ItMem[E] = a; }
                    porta = true;
                    break;
                case L_: porta = true; break;
                case H:
                case U:
                    if (x > 0) k.VibSpeed = x;
                    if (y > 0) k.VibDepth = c == H ? y * 4 : y;
                    break;
                case R_:
                    if (x > 0) k.TremSpeed = x;
                    if (y > 0) k.TremDepth = y;
                    break;
                case M_: if (a <= 64) k.ChanVol = a; break;
                case O_: offset = a * 256 + k.OffMem; break;
                case S_:
                    if (x == 0x1) k.Gliss = y != 0;
                    else if (x == 0x3) k.VibWave = y & 3;
                    else if (x == 0x4) k.TremWave = y & 3;
                    else if (x == 0x5) { k.BrelloWave = y & 3; k.BrelloPos = 0; }
                    else if (x == 0xA) k.OffMem = y * 65536;
                    else if (x == 0xD) k.DelayTick = Math.Max(1, y);
                    break;
                case Y_:
                    if (x > 0) k.BrelloSpeed = x;
                    if (y > 0) k.BrelloDepth = y;
                    break;
            }
        }

        // d in 1/64 semitones, up when positive (or in quarter periods).
        double ItSlid(double per, double d)
            => ItAmiga ? Math.Max(1.0, per - d) : per * Math.Pow(2.0, -d / 768.0);

        void ItSlide(TrackState k, int n, int a, int sign)
        {
            int d = a >= 0xF0 ? (n == 0 ? (a & 15) * 4 : 0) : a >= 0xE0 ? (n == 0 ? a & 15 : 0) : n > 0 ? a * 4 : 0;
            if (d > 0) k.Per = ItSlid(k.Per, sign * d);
        }

        void ItPorta(TrackState k)
        {
            if (k.Target <= 0 || k.PortaSpeed == 0) return;
            k.Per = k.Per > k.Target ? Math.Max(k.Target, ItSlid(k.Per, k.PortaSpeed * 4))
                                     : Math.Min(k.Target, ItSlid(k.Per, -k.PortaSpeed * 4));
            if (k.Per == k.Target) k.Target = 0;
        }

        static int ItVolSlide(int vol, int n, int x, int y)
        {
            int d = 0;
            if (y == 15 && x > 0) { if (n == 0) d = x; }                    // DxF fine up
            else if (x == 15 && y > 0) { if (n == 0) d = -y; }              // DFx fine down
            else if (x > 0 && y > 0) { }                                    // both: nothing
            else if (n > 0 || x == 15 || y == 15) d = x - y;                // D0F and DF0 also run on tick 0
            return Math.Clamp(vol + d, 0, 64);
        }

        // -64..64; 256 positions to the cycle.
        static int ItWave(int wave, int pos)
            => wave == 0 ? (int)Math.Round(64.0 * Math.Sin(pos * Math.PI / 128.0))
             : wave == 1 ? 64 - (pos + 1) / 2
             : wave == 2 ? (pos < 128 ? 64 : 0)
             : (int)((uint)(pos * 1103515245 + 12345) >> 16) % 129 - 64;    // random

        void ItVibrato(TrackState k, int n)
        {
            // The position moves first.  Old Effects holds it on tick 0, doubles
            // the depth and turns it upside down.
            if (n > 0 || !ItOld) k.VibPos = (k.VibPos + k.VibSpeed * 4) & 255;
            int d = ItWave(k.VibWave, k.VibPos) * k.VibDepth / (ItOld ? -32 : 64);
            if (!ItAmiga && Math.Abs(d) >= 16) d = d / 4 * 4;      // its fine slide table stops at 15
            k.Bend += ItSlid(k.Per, d) - k.Per;
        }

        void ItTick(Voice v, TrackState k, int n, int c, int a, int x, int y)
        {
            switch (c)
            {
                case 0x1B:                              // the special notes: 00 cut, 01 fade
                    if (n > 0) break;
                    if (a == 0) { k.HardCut = true; v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
                    else if (a == 1) k.Fading = true;
                    break;
                case D: k.Vol = ItVolSlide(k.Vol, n, x, y); break;
                case E: ItSlide(k, n, a, -1); break;
                case F: ItSlide(k, n, a, +1); break;
                case G: if (n > 0) ItPorta(k); break;
                case H:
                case U: ItVibrato(k, n); break;
                case I:
                    if (--k.TremorCnt <= 0)
                    {
                        k.TremorOn = !k.TremorOn;
                        k.TremorCnt = k.TremorOn ? x : y;
                        k.TremorCnt = ItOld ? k.TremorCnt + 1 : Math.Max(1, k.TremorCnt);
                    }
                    if (!k.TremorOn) k.TempVol = 0;
                    break;
                case J: if (n % 3 != 0) Arpeggio(k, n % 3 == 1 ? x : y); break;
                case K_: ItVibrato(k, n); k.Vol = ItVolSlide(k.Vol, n, x, y); break;
                case L_: if (n > 0) ItPorta(k); k.Vol = ItVolSlide(k.Vol, n, x, y); break;
                case N_: k.ChanVol = ItVolSlide(k.ChanVol, n, x, y); break;
                case Q:
                    // A new note restarts the count; otherwise it runs on across rows.
                    if (n == 0 && k.RowNote) { k.RetrigCnt = Math.Max(1, y); break; }
                    if (--k.RetrigCnt > 0) break;
                    k.RetrigCnt = Math.Max(1, y);
                    if (!v.HasPendingTrigger && (!v.Active || v.TargetGain <= 0f)) break;      // a note that has ended stays ended
                    k.Vol = RetrigVol(k.Vol, x); k.StartPos = 0;
                    Fire(v);
                    break;
                case R_:
                    k.TempVol = Math.Clamp(k.Vol + ItWave(k.TremWave, k.TremPos) * k.TremDepth / 32, 0, 64);
                    if (n > 0 || !ItOld) k.TremPos = (k.TremPos + k.TremSpeed * 4) & 255;
                    break;
                case Z:                                 // after the instrument's own setting
                    if (n > 0) break;
                    if (a < 0x80) k.Cutoff = a;
                    else if (a < 0x90) k.Resonance = y * 8;
                    k.FltDirty = true;
                    break;
                case S_:
                    if (x == 0x7 && n == 0) ItSwitch(k, y);
                    if (x == 0xC && n == Math.Max(1, y)) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
                    break;
            }
        }

        // Glissando rounds a portamento up to the next semitone.
        double ItPeriod(TrackState k, double per)
            => k.Gliss && k.Target > 0 ? k.NotePer * Math.Pow(2.0, Math.Floor(12.0 * Math.Log2(per / k.NotePer) + 1e-6) / 12.0) : per;

        // ── The filter: two poles, resonant ──────────────────────────────────
        void ItFilter(TrackState k, float[] L, float[] R, int at, int n)
        {
            double cutoff = k.Cutoff * k.FltEnv / 64.0;
            if (cutoff >= 127 && k.Resonance == 0) { k.FltL1 = k.FltL2 = k.FltR1 = k.FltR2 = 0; k.FltDirty = true; return; }
            if (k.FltDirty)
            {
                k.FltDirty = false;
                double hz = Math.Min(110.0 * Math.Pow(2.0, 0.25 + cutoff / 24.0), _engineRate * 0.45);
                double damp = Math.Pow(10.0, -k.Resonance * 24.0 / 128.0 / 20.0);
                double r = _engineRate / (2.0 * Math.PI * hz), d = damp * r + damp - 1.0, e = r * r, g = 1.0 / (1.0 + d + e);
                k.FltA = g; k.FltB = (d + e + e) * g; k.FltC = -e * g;
            }
            double a = k.FltA, b = k.FltB, c = k.FltC, l1 = k.FltL1, l2 = k.FltL2, r1 = k.FltR1, r2 = k.FltR2;
            for (int i = at; i < at + n; i++)
            {
                double y = L[i] * a + l1 * b + l2 * c; l2 = l1; l1 = y; L[i] = (float)y;
                y = R[i] * a + r1 * b + r2 * c;        r2 = r1; r1 = y; R[i] = (float)y;
            }
            // Keep a dying tail out of the slow denormal range.
            if (Math.Abs(l1) + Math.Abs(r1) + Math.Abs(l2) + Math.Abs(r2) < 1e-20) l1 = l2 = r1 = r2 = 0;
            k.FltL1 = l1; k.FltL2 = l2; k.FltR1 = r1; k.FltR2 = r2;
        }

        static readonly string[] ItCmds =
        {
            "(no effect)", "A  Speed", "B  Position jump (ignored)", "C  Pattern break (ignored)", "D  Volume slide", "E  Slide down",
            "F  Slide up", "G  Tone portamento", "H  Vibrato", "I  Tremor", "J  Arpeggio", "K  Vibrato + volume slide",
            "L  Portamento + volume slide", "M  Channel volume 00-40", "N  Channel volume slide", "O  Sample offset (x256)",
            "P  Pan slide", "Q  Retrigger + volume", "R  Tremolo", "S  Extended", "T  Tempo (ignored)", "U  Fine vibrato",
            "V  Global volume (ignored)", "W  Global volume slide (ignored)", "X  Pan 00-FE", "Y  Panbrello",
            "Z  Filter: 00-7F cutoff, 80-8F resonance", "Note: 00 cut, 01 fade",
        };
    }
}

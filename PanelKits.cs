// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - painting the panel.
//
// The title row and the machine list look the same for every machine.  The
// rest is the face of the selected machine: its theme (Themes.cs) names one
// of seven kits.  A kit has a layout (Arrange), a face (Paint) and a level
// display (Levels):
//
//   Clean      a printed page: the interpolation kernels, no machine
//   Blueprint  Custom: the converter as a signal-flow drawing
//   Rack       a rack unit: glass display, turned knobs
//   Drum       a drum machine: long faders, sixteen pads that show the level
//   Keys       a keyboard sampler: wide display, segment rows, lit keys
//   Desk       a home computer: windows and slider gadgets
//   Toy        a toy sampler: fat coloured knobs, a speaker that lights up
//
// Everything but the levels is drawn into a cached picture and only redrawn
// when a setting changes, so a moving meter costs little.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WDE.PedalTracker
{
    internal sealed partial class DacPanel
    {
        const double RAIL_W = 212, TOP = 44;
        const double FX = RAIL_W, FW = W - RAIL_W, FR = W;      // the face
        const int RAIL_NONE = -2, RAIL_CLEAN = -1;

        static readonly Typeface UiFace   = Face("Segoe UI", FontWeights.Normal);
        static readonly Typeface BoldFace = Face("Segoe UI", FontWeights.Bold);
        static readonly Typeface HeadFace = Face("Segoe UI Black, Segoe UI", FontWeights.Black);
        static readonly Typeface MonoFace = Face("Consolas, Courier New", FontWeights.Normal);
        static readonly Typeface MonoBold = Face("Consolas, Courier New", FontWeights.Bold);

        // The list and the title row
        const uint INK = 0x121212, PAPER = 0xF2EEE3, GREY = 0x9C978B, FAINT = 0x3A3935;

        DrawingGroup _face;
        double _dip = 1.0;
        Theme _th = Themes.Clean;
        int _arranged = int.MinValue;
        Rect _levelRect;

        static Theme ThemeOf(PedalTrackerMachine m) => m.EmulationParam ? Themes.For(m.ModelParam) : Themes.Clean;

        protected override void OnRender(DrawingContext dc)
        {
            var m = M;
            if (m == null)
            {
                dc.DrawRectangle(B(INK), null, new Rect(0, 0, W, H));
                Text(dc, "Waiting for the machine...", UiFace, 13, GREY, 40, 160);
                return;
            }
            try
            {
                double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                if (dip != _dip) { _dip = dip; _face = null; }
            }
            catch { }

            Arrange(m);
            if (_face == null)
            {
                var g = new DrawingGroup();
                using (var c = g.Open()) PaintAll(c, m);
                g.Freeze();
                _face = g;
            }
            dc.DrawDrawing(_face);
            if (_insPage) PageHeads(dc, m); else Levels(dc);
        }

        void PaintAll(DrawingContext dc, PedalTrackerMachine m)
        {
            // Anything a kit draws past the edge stays out of the window.
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H)));
            if (_insPage) { PaintPage(dc, m); PaintTitle(dc, m); dc.Pop(); return; }
            Box(dc, _th.Face, new Rect(FX, TOP, FW, H - TOP));
            switch (_th.Kit)
            {
                case Kit.Clean:     PaintClean(dc, m); break;
                case Kit.Blueprint: PaintBlueprint(dc, m); break;
                case Kit.Rack:      PaintRack(dc, m); break;
                case Kit.Drum:      PaintDrum(dc, m); break;
                case Kit.Keys:      PaintKeys(dc, m); break;
                case Kit.Desk:      PaintDesk(dc, m); break;
                case Kit.Toy:       PaintToy(dc, m); break;
            }
            PaintRail(dc, m);
            PaintTitle(dc, m);
            dc.Pop();
        }

        // ── Title row ────────────────────────────────────────────────────────
        void PaintTitle(DrawingContext dc, PedalTrackerMachine m)
        {
            Box(dc, INK, new Rect(0, 0, W, TOP));
            uint hot = Hot(_th);
            var t1 = Ft("pedal", HeadFace, 21, PAPER);
            dc.DrawText(t1, new Point(14, 6));
            var t2 = Ft("tracker", HeadFace, 21, hot);
            dc.DrawText(t2, new Point(14 + t1.Width, 6));
            Text(dc, "v" + PedalTrackerMachine.Version, MonoFace, 11, GREY, 22 + t1.Width + t2.Width, 17);

            foreach (var c in _controls)
            {
                if (c.Group != Group.Always || !(c is Selector s)) continue;
                bool usable = s.ParamName == "Mode" || m.ModeParam != 0;
                var r = s.Bounds;
                RightText(dc, s.Label, BoldFace, 10, GREY, r.Left - 8, r.Top + 6);
                Box(dc, usable ? 0x2A2926 : INK, r, FAINT);
                Fit(dc, OptionsOf(s, m)[Math.Clamp(s.Get(m), 0, s.Options.Length - 1)], BoldFace, 12, usable ? PAPER : 0x77736A, r.Left + 9, r.Top + 4, r.Width - 28);
                Down(dc, r.Right - 13, r.Top + 11, usable ? GREY : FAINT);
            }
            Box(dc, _insPage ? PAPER : 0x2A2926, _insButton, _insPage ? PAPER : GREY);
            Centre(dc, "INSTRUMENTS", BoldFace, 11, _insPage ? INK : PAPER, _insButton);
            bool on = m.EmulationParam;
            Box(dc, on ? hot : 0x2A2926, _emuButton, on ? hot : GREY);
            Centre(dc, on ? "EMULATION ON" : "EMULATION OFF", BoldFace, 11, on ? On(hot) : PAPER, _emuButton);
        }

        // ── The machine list, as a tracker pattern ───────────────────────────
        static readonly (string head, int from, int to)[] RailGroups =
            { ("BY HAND", 0, 0), ("SAMPLERS", 1, 15), ("COMPUTERS", 16, 19), ("BUDGET", 20, 24) };
        const double ROW = 19.6, HEAD = 18;

        static IEnumerable<(int model, string head, double y)> RailRows()
        {
            double y = TOP + 8;
            yield return (RAIL_CLEAN, null, y); y += ROW;
            foreach (var g in RailGroups)
            {
                yield return (RAIL_NONE, g.head, y); y += HEAD;
                for (int i = g.from; i <= g.to; i++) { yield return (i, null, y); y += ROW; }
            }
        }

        static int RailHit(Point p)
        {
            if (p.X >= RAIL_W || p.Y < TOP) return RAIL_NONE;
            foreach (var (model, head, y) in RailRows())
                if (head == null && p.Y >= y && p.Y < y + ROW) return model;
            return RAIL_NONE;
        }

        void PaintRail(DrawingContext dc, PedalTrackerMachine m)
        {
            Box(dc, 0x1A1917, new Rect(0, TOP, RAIL_W, H - TOP));
            uint hot = Hot(_th);
            int playing = m.EmulationParam ? m.ModelParam : RAIL_CLEAN;
            foreach (var (model, head, y) in RailRows())
            {
                if (head != null)
                {
                    Text(dc, head, BoldFace, 9, 0x8A857A, 12, y + 4);
                    dc.DrawLine(P(FAINT, 1), new Point(84, y + 11.5), new Point(RAIL_W - 12, y + 11.5));
                    continue;
                }
                bool sel = model == playing, chosen = model == m.ModelParam && !sel;
                if (sel) Box(dc, hot, new Rect(0, y, RAIL_W, ROW));
                uint ink = sel ? On(hot) : 0xD9D4C7, dim = sel ? On(hot) : 0x8A857A;
                string name = model == RAIL_CLEAN ? "Clean" : Models.All[model].Name.Replace("Commodore ", "").Replace(" Dr. Sample", "");
                string year = model == RAIL_CLEAN ? "" : Models.All[model].Year;
                Text(dc, model == RAIL_CLEAN ? "--" : model.ToString("X2"), MonoFace, 11, dim, 12, y + 3);
                Fit(dc, name, sel ? MonoBold : MonoFace, 12, ink, 34, y + 2.5, year.Length == 0 ? 160 : 142);
                if (year.Length > 2) Text(dc, year.Substring(2), MonoFace, 11, dim, RAIL_W - 24, y + 3);
                if (chosen) Box(dc, 0x8A857A, new Rect(4, y + 4, 3, ROW - 8));     // comes back with EMULATION ON
            }
        }

        // ── Layout ───────────────────────────────────────────────────────────
        void Arrange(PedalTrackerMachine m)
        {
            int key = m.EmulationParam ? m.ModelParam : RAIL_CLEAN;
            if (key == _arranged) return;
            _arranged = key;
            _th = ThemeOf(m);
            _face = null; _preview = null;
            foreach (var c in _controls) c.Shown = c.Group == Group.Always;

            bool f = _th.Flip;
            switch (_th.Kit)
            {
                case Kit.Clean:
                    Put(Group.Clean, "Interpolation", 244, 414, 704, 96);
                    _scopeRect = new Rect(244, 170, 704, 190);
                    _levelRect = new Rect(244, 624, 704, 14);
                    break;

                case Kit.Blueprint:
                {
                    string[][] boxes =
                    {
                        new[] { "ADC Gain", "ADC Filter", "Emphasis", "Mono" }, new[] { "Sample Rate", "Bits", "Quantizer", "Dither" },
                        new[] { "Clock", "Jitter", "DAC Noise" }, new[] { "Recon Filter", "Cutoff", "Resonance", "Track" }, new[] { "Drive", "DAC Level", "Dry/Wet" },
                    };
                    for (int b = 0; b < 5; b++)
                        for (int i = 0; i < boxes[b].Length; i++)
                        {
                            var r = BlueBox(b);
                            Put(Group.Custom, boxes[b][i], r.Left + 12, r.Top + 34 + i * 41, r.Width - 24, 38);
                        }
                    _scopeRect = new Rect(228, 512, 580, 132);
                    _levelRect = new Rect(824, 512, 136, 132);
                    break;
                }

                case Kit.Rack:
                {
                    double sx = f ? 508 : 250, kx = f ? 250 : 700;
                    _scopeRect = new Rect(sx + 14, 124, 406, 112);
                    Put(Group.Model, "Rate", kx + 50, 66, 144, 150);
                    Put(Group.Model, "Variant", kx + 4, 244, 236, 28);
                    string[] k = { "Tone", "Reso", "Grit", "Age", "Dry/Wet", "DAC Level" };
                    for (int i = 0; i < 6; i++) Put(Group.Model, k[i], 250 + i * 99, 322, 92, 104);
                    Put(Group.Model, "Stereo", 850, 356, 92, 32);
                    _levelRect = new Rect(700, 474, 242, 34);
                    break;
                }

                case Kit.Drum:
                {
                    double lx = f ? 494 : 236, px = f ? 236 : 722;
                    _scopeRect = new Rect(lx + 12, 116, 442, 96);
                    string[] k = { "Rate", "Tone", "Reso", "Grit", "Age", "Dry/Wet", "DAC Level" };
                    for (int i = 0; i < 7; i++) Put(Group.Model, k[i], lx + i * 67, 270, 64, 256);
                    _levelRect = new Rect(px, 66, 234, 234);
                    Put(Group.Model, "Variant", px, 346, 234, 30);
                    Put(Group.Model, "Stereo", px, 392, 234, 34);
                    break;
                }

                case Kit.Keys:
                {
                    _scopeRect = f ? new Rect(248, 76, 340, 140) : new Rect(604, 76, 340, 140);
                    string[] k = { "Rate", "Tone", "Reso", "Grit", "Age", "Dry/Wet", "DAC Level", "Stereo" };
                    for (int i = 0; i < 8; i++) Put(Group.Model, k[i], 232 + (i / 4) * 370, 252 + (i % 4) * 40, 356, 34);
                    Put(Group.Model, "Variant", 232, 432, 356, 28);
                    _levelRect = new Rect(FX, 572, FW, H - 572);
                    break;
                }

                case Kit.Desk:
                {
                    double a = f ? 604 : 228, b = f ? 228 : 604;
                    _scopeRect = new Rect(b + 6, 108, 348, 172);
                    string[] k = { "Rate", "Tone", "Reso", "Grit", "Age", "Dry/Wet", "DAC Level" };
                    double sx = f ? 462 : 228;
                    for (int i = 0; i < 7; i++) Put(Group.Model, k[i], sx + 12, 340 + i * 28, 474, 26);
                    Put(Group.Model, "Variant", sx + 112, 541, 238, 26);
                    Put(Group.Model, "Stereo", sx + 366, 541, 108, 26);
                    _levelRect = new Rect((f ? 228 : 742) + 14, 346, 194, 116);
                    break;
                }

                case Kit.Toy:
                {
                    _levelRect = f ? new Rect(738, 74, 216, 170) : new Rect(236, 74, 216, 170);
                    _scopeRect = f ? new Rect(252, 128, 440, 92) : new Rect(500, 128, 440, 92);
                    string[] k = { "Rate", "Tone", "Reso", "Grit", "Age", "Dry/Wet", "DAC Level" };
                    for (int i = 0; i < 7; i++) Put(Group.Model, k[i], 232 + i * 104, 268, 100, 130);
                    Put(Group.Model, "Variant", 236, 424, 300, 34);
                    Put(Group.Model, "Stereo", 552, 424, 110, 34);
                    break;
                }
            }
        }

        void Put(Group g, string param, double x, double y, double w, double h)
        {
            foreach (var c in _controls)
                if (c.Group == g && c.ParamName == param) { c.Bounds = new Rect(x, y, w, h); c.Shown = true; return; }
        }

        IEnumerable<(Control c, bool usable)> Shown(PedalTrackerMachine m)
        {
            var md = m.CurrentModel;
            foreach (var c in _controls)
                if (c.Shown && c.Group != Group.Always)
                    yield return (c, !(c.ParamName == "Reso" && !md.Resonant)
                                  && !(c.ParamName == "Stereo" && !md.Mono)
                                  && !(c is Selector s && OptionsOf(s, m).Length == 0));
        }

        double Norm(Knob k, PedalTrackerMachine m)
            => Math.Clamp(k.ModelRate ? RateNorm(m.CurrentModel, k.Get(m)) : k.ToNorm(k.Get(m)), 0.0, 1.0);

        static string ValueOf(Knob k, PedalTrackerMachine m, bool usable)
            => !usable ? "none" : k.Format(k.Get(m));

        // Some machines have a single sample rate.
        static string Label(Knob k, PedalTrackerMachine m)
            => k.ModelRate && m.CurrentModel.Rates != null && m.CurrentModel.Rates.Length == 1 ? "FIXED RATE" : k.Label;

        string[] OptionsOf(Selector s, PedalTrackerMachine m) => s.Options ?? m.CurrentModel.Variants;

        string Choice(Selector s, PedalTrackerMachine m)
        {
            var o = OptionsOf(s, m);
            return o.Length == 0 ? "no variants" : o[Math.Clamp(s.Get(m), 0, o.Length - 1)];
        }

        // ── What the machine does, in words ──────────────────────────────────
        static (string rec, string play, string filt) Facts(PedalTrackerMachine m)
        {
            var md = m.CurrentModel;
            var s = m.CurrentAdc;
            var b = m.DescribeBlock();
            string rec = s == null ? "" : s.Quantizer >= 5
                ? string.Format(CultureInfo.InvariantCulture, "{0}, YM2149 volume levels ({1}){2}", md.RateText(s.SampleRate),
                                s.Quantizer == 5 ? "16, one channel" : "three channels summed", s.Mono ? ", mono" : ", stereo")
                : string.Format(CultureInfo.InvariantCulture, "{0}, {1}-bit{2}{3}",
                s.AsWave ? "each sample at its own rate" : md.RateText(s.SampleRate), s.Bits, s.Quantizer == 4 ? " non-linear" : " linear", s.Mono ? ", mono" : ", stereo");
            string play = b.PeriodClock > 0 ? "period clock: 3.55 MHz / whole periods, 64-step volume" + (m.PerTrack ? ", hard panned" : ", centred")
                        : b.Clock == 0 ? "variable clock (pitch moves the clock)"
                        : (b.Clock == 1 ? "drop-sample" : b.Clock == 2 ? "linear" : "4-point") + " at a fixed "
                          + md.RateText((int)b.FixedClock);
            string filt = FilterUnit.TypeNames[Math.Clamp(b.ReconType, 0, 8)] + (b.ReconType > 0 && b.ReconTrack && b.Clock == 0 ? " tracking" : "")
                        + (b.VoiceType > 0 ? "; voice filter " + FilterUnit.TypeNames[Math.Clamp(b.VoiceType, 0, 8)] : "");
            if (m.ModelParam == Models.SP1200) filt = "per channel (see Variant)";
            return (rec, play, filt);
        }

        static string Status(PedalTrackerMachine m)
        {
            int n = m.AdcPending;
            return !m.EmulationParam ? "Clean playback" : n > 0 ? $"Re-recording {n} layer{(n == 1 ? "" : "s")}..." : "Ready";
        }

        // Records / plays / filters, one under the other.
        double FactList(DrawingContext dc, PedalTrackerMachine m, double x, double y, double w, uint ink, uint dim, Typeface body, double size = 11)
        {
            var (rec, play, filt) = Facts(m);
            foreach (var (h, t) in new[] { ("RECORDS", rec), ("PLAYS", play), ("FILTERS", filt) })
            {
                Text(dc, h, BoldFace, 9, dim, x, y);
                y += 12 + Wrap(dc, t, body, size, ink, x, y + 12, w, 34) + 5;
            }
            return y;
        }

        // Records / plays / filters, side by side.
        void FactRow(DrawingContext dc, PedalTrackerMachine m, double x, double y, double w, uint ink, uint dim, Typeface body, double size = 11)
        {
            var (rec, play, filt) = Facts(m);
            double cw = w / 3; int i = 0;
            foreach (var (h, t) in new[] { ("RECORDS", rec), ("PLAYS", play), ("FILTERS", filt) })
            {
                Text(dc, h, BoldFace, 9, dim, x + cw * i, y);
                Wrap(dc, t, body, size, ink, x + cw * i, y + 12, cw - 14, 45);
                i++;
            }
        }

        const string Help = "Drag to adjust, Shift for fine. Wheel to step. Double-click to reset.";

        // ── Clean: a printed page ────────────────────────────────────────────
        static readonly string[] InterpNotes =
        {
            "steps, no smoothing", "straight lines", "smooth curve", "softer curve", "near-perfect", "mastering quality",
        };

        void PaintClean(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th;
            Text(dc, "Clean", HeadFace, 58, t.Ink, 240, 50);
            Wrap(dc, "Nothing between the wave and the output. Pick a machine from the list to play your samples through it.",
                 UiFace, 13, t.Dim, 470, 78, 440, 60);
            Box(dc, t.A, new Rect(244, 134, 704, 5));
            Text(dc, "1 kHz TEST TONE", BoldFace, 10, t.Dim, 244, 150);

            var r = _scopeRect;
            for (int i = 0; i <= 8; i++) dc.DrawLine(P(t.Line, 1), new Point(r.Left, r.Top + r.Height * i / 8), new Point(r.Right, r.Top + r.Height * i / 8));
            Traces(dc, m, t.Line, t.B, t.A, 3.5);

            foreach (var (c, _) in Shown(m))
            {
                if (!(c is Selector s)) continue;
                var b = s.Bounds; double w = b.Width / 6; int cur = s.Get(m);
                Text(dc, "INTERPOLATION", BoldFace, 10, t.Dim, b.Left, b.Top - 20);
                for (int i = 0; i < 6; i++)
                {
                    var q = new Rect(b.Left + i * w, b.Top, w - 8, b.Height);
                    bool on = i == cur; uint fg = on ? t.Face : t.Ink;
                    Box(dc, on ? t.Ink : t.Panel, q);
                    Kernel(dc, i, new Rect(q.Left + 12, q.Top + 12, q.Width - 24, 34), on ? t.A : t.B);
                    Fit(dc, Interpolation.InterpNames[i], BoldFace, 13, fg, q.Left + 10, q.Top + 52, q.Width - 14);
                    Fit(dc, InterpNotes[i], UiFace, 10, on ? 0xCFC9BB : t.Dim, q.Left + 10, q.Top + 72, q.Width - 12);
                }
            }
            Wrap(dc, "This setting also plays the dry side of Dry/Wet when a machine is on.", UiFace, 12, t.Dim, 244, 528, 700, 20);
            Text(dc, "LEVEL", BoldFace, 10, t.Dim, 244, 604);
        }

        // The six kernels, as the shape each gives a rising and falling sample.
        static void Kernel(DrawingContext dc, int kind, Rect r, uint col)
        {
            double[] s = { 0.1, 0.35, 0.95, 0.6, 0.15, 0.5, 0.3 };
            int n = 60; var pts = new Point[n];
            for (int i = 0; i < n; i++)
            {
                double x = i * 4.0 / (n - 1); int k = Math.Min(3, (int)x); double f = x - k, a = s[k], b = s[k + 1], c = s[k + 2], d = s[Math.Min(6, k + 3)];
                double y = kind == 0 ? b : kind == 1 ? b + (c - b) * f
                    : kind == 3 ? (a * (1 - f) * (1 - f) * (1 - f) + b * (3 * f * f * f - 6 * f * f + 4) + c * (-3 * f * f * f + 3 * f * f + 3 * f + 1) + d * f * f * f) / 6
                    : b + 0.5 * f * (c - a + f * (2 * a - 5 * b + 4 * c - d + f * (3 * (b - c) + d - a)));
                pts[i] = new Point(r.Left + r.Width * i / (n - 1), r.Bottom - y * r.Height);
            }
            Poly(dc, P(col, 2), pts);
            for (int k = 0; k <= 4; k++) dc.DrawEllipse(B(col), null, new Point(r.Left + r.Width * k / 4, r.Bottom - s[k + 1] * r.Height), kind >= 4 ? 3 : 2.2, kind >= 4 ? 3 : 2.2);
        }

        // ── Blueprint: Custom ────────────────────────────────────────────────
        static Rect BlueBox(int i) => i < 3 ? new Rect(228 + i * 249, 88, 234, 202) : new Rect(228 + (i - 3) * 249, 304, 234, 202);

        void PaintBlueprint(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th;
            for (double x = FX; x < FR; x += 12) dc.DrawLine(P(((int)((x - FX) / 12)) % 5 == 0 ? 0x24508Fu : 0x1A4384u, 1), new Point(x, TOP), new Point(x, H));
            for (double y = TOP; y < H; y += 12) dc.DrawLine(P(((int)((y - TOP) / 12)) % 5 == 0 ? 0x24508Fu : 0x1A4384u, 1), new Point(FX, y), new Point(FR, y));
            Text(dc, "Your own converter", BoldFace, 17, t.Ink, 228, 52);
            RightText(dc, "Status: " + Status(m), MonoFace, 12, m.AdcPending > 0 ? t.A : t.Dim, 960, 58);

            string[] name = { "1  INPUT", "2  CONVERT", "3  CLOCK", "4  FILTER", "5  OUTPUT" };
            for (int b = 0; b < 5; b++)
            {
                var r = BlueBox(b);
                Box(dc, t.Face, r, t.Ink, 1.5);
                Text(dc, name[b], MonoBold, 13, b < 2 ? t.A : t.B, r.Left + 12, r.Top + 9);
                Text(dc, b == 0 ? "analogue" : b == 1 ? "once per wave" : b == 2 ? "every step" : b == 3 ? "smooths the steps" : "last stage", MonoFace, 11, t.Dim, r.Left + 118, r.Top + 11);
                if (b < 2) Arrow(dc, t.Ink, r.Right, r.Top + 101, r.Right + 15);
                if (b == 3) Arrow(dc, t.Ink, r.Right, r.Top + 101, r.Right + 15);
            }
            // Clock (3) wraps round to the filter (4).
            var pen = P(t.Ink, 1.5);
            dc.DrawLine(pen, new Point(843, 290), new Point(843, 297)); dc.DrawLine(pen, new Point(843, 297), new Point(345, 297));
            Arrow(dc, t.Ink, 345, 297, 345, 304);

            // Notes, where the sixth box would be
            Text(dc, "NOTES", MonoBold, 13, t.Ink, 726, 313);
            Wrap(dc, "Boxes 1 and 2 re-record your waves in the background when you change them. The rest act straight away.\n\nRound, truncate, mu-law or A-law sets how each sample is rounded off. " + Help,
                 UiFace, 12, t.Dim, 726, 334, 232, 170);

            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds;
                Text(dc, c.Label, MonoFace, 11, t.Dim, r.Left, r.Top + 1);
                if (c is Knob k)
                {
                    RightText(dc, ValueOf(k, m, usable), MonoBold, 13, t.Ink, r.Right, r.Top - 1);
                    double n = Norm(k, m), y = r.Top + 26, x = r.Left + n * r.Width;
                    dc.DrawLine(P(t.Dim, 1), new Point(r.Left, y), new Point(r.Right, y));
                    for (int i = 0; i <= 10; i++) dc.DrawLine(P(t.Dim, 1), new Point(r.Left + r.Width * i / 10, y - 3), new Point(r.Left + r.Width * i / 10, y + 3));
                    dc.DrawLine(P(t.Ink, 3), new Point(r.Left, y), new Point(x, y));
                    Tri(dc, t.A, x, y + 1, 6);
                }
                else
                {
                    string v = c is Selector s ? Choice(s, m) : c.Get(m) != 0 ? "on" : "off";
                    var q = new Rect(r.Right - 112, r.Top + 4, 112, 24);
                    bool on = c is Selector || c.Get(m) != 0;
                    Box(dc, on ? t.Scr : t.Face, q, t.Dim);
                    Fit(dc, v, MonoBold, 12, on ? t.Ink : t.Dim, q.Left + 8, q.Top + 4, 84);
                    if (c is Selector) Down(dc, q.Right - 12, q.Top + 10, t.Dim);
                    Text(dc, c is Selector ? "click: next" : "click: switch", UiFace, 9, t.Dim, r.Left, r.Top + 15);
                }
            }
            Box(dc, t.Scr, _scopeRect, t.Ink, 1.5);
            Traces(dc, m, t.Line, t.A, t.B, 2.2);
            Legend(dc, m, t.Dim, t.A, t.B, MonoFace);
            Box(dc, t.Scr, _levelRect, t.Ink, 1.5);
            Text(dc, "LEVEL", MonoFace, 11, t.Dim, _levelRect.Left + 8, _levelRect.Top + 5);
        }

        // ── Rack ─────────────────────────────────────────────────────────────
        void PaintRack(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th; var md = m.CurrentModel;
            // Ears, with slots for the rack screws
            foreach (double x in new[] { FX, FR - 24 })
            {
                Box(dc, t.Panel, new Rect(x, TOP, 24, H - TOP));
                foreach (double y in new[] { 72.0, 284, 456, 632 }) dc.DrawRoundedRectangle(B(0x101010), null, new Rect(x + 6, y - 5, 12, 10), 5, 5);
            }
            foreach (double y in new[] { 300.0, 438 })
            {
                dc.DrawLine(P(t.Line, 2), new Point(FX, y), new Point(FR, y));
                dc.DrawLine(P(Mix(t.Face, 0xFFFFFF, 0.25), 1), new Point(FX, y + 1.5), new Point(FR, y + 1.5));
            }

            // Display
            double sx = _scopeRect.Left - 14;
            var g = new Rect(sx, 62, 434, 222);
            dc.DrawRoundedRectangle(B(0x0B0B0C), null, new Rect(g.Left - 6, g.Top - 6, g.Width + 12, g.Height + 12), 6, 6);
            Box(dc, t.Scr, g);
            Box(dc, t.ScrInk, new Rect(g.Left + 8, g.Top + 8, g.Width - 16, 26));
            Fit(dc, md.Name, MonoBold, 18, t.Scr, g.Left + 16, g.Top + 9, 330);
            RightText(dc, md.Year, MonoBold, 18, t.Scr, g.Right - 16, g.Top + 9);
            Fit(dc, "1 kHz test tone" + (m.ModelParam == Models.SP1200 ? ", channel 1" : ""), MonoFace, 11, t.ScrDim, g.Left + 14, g.Top + 42, 260);
            GridDots(dc, _scopeRect, Mix(t.Scr, t.ScrInk, 0.3));
            Traces(dc, m, Mix(t.Scr, t.ScrInk, 0.3), t.ScrDim, t.ScrInk, 2.2);
            // Soft keys under the trace
            string[] soft = { Rec(m), Status(m), Interpolation.InterpNames[Math.Clamp(m.InterpParam, 0, 5)] + " dry" };
            double[] at = { 0, 0.42, 0.75, 1 };
            for (int i = 0; i < 3; i++)
            {
                var q = new Rect(g.Left + 8 + (g.Width - 16) * at[i], g.Bottom - 34, (g.Width - 16) * (at[i + 1] - at[i]) - 4, 24);
                Box(dc, t.Scr, q, t.ScrDim);
                Fit(dc, soft[i], MonoFace, 12, t.ScrInk, q.Left + 6, q.Top + 4, q.Width - 10);
            }

            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds; uint ink = usable ? t.Ink : Mix(t.Face, t.Dim, 0.6);
                if (c is Knob k)
                {
                    bool big = k.ParamName == "Rate"; double rad = big ? 46 : 25;
                    Centre(dc, Label(k, m), BoldFace, big ? 13 : 11, ink, new Rect(r.Left, r.Top, r.Width, 16));
                    Turned(dc, new Point(r.Left + r.Width / 2, r.Top + 16 + (big ? 58 : 38)), rad, Norm(k, m), usable, big ? 21 : 11);
                    Centre(dc, ValueOf(k, m, usable), MonoBold, big ? 15 : 12, usable ? t.Ink : ink, new Rect(r.Left, r.Bottom - (big ? 18 : 24), r.Width, 18));
                }
                else if (c is Selector s) { Text(dc, "VARIANT", BoldFace, 11, ink, r.Left, r.Top - 18); Pick(dc, r, Choice(s, m), usable, 3); }
                else Lamp(dc, r, c.Label, c.Get(m) != 0 && usable, usable, 3);
            }

            FactRow(dc, m, 250, 454, 436, t.Ink, t.Dim, UiFace);
            Text(dc, "ABOUT", BoldFace, 9, t.Dim, 250, 520);
            Wrap(dc, md.Notes, UiFace, 12, t.Ink, 250, 533, 430, 112);
            Text(dc, "LEVEL", BoldFace, 11, t.Ink, 700, 454);
            // Vent slots: only decoration
            for (int i = 0; i < 9; i++) dc.DrawRoundedRectangle(B(Mix(t.Face, 0x000000, 0.45)), null, new Rect(700, 532 + i * 8, 242, 3.5), 1.7, 1.7);
            Wrap(dc, Help, UiFace, 10, t.Dim, 700, 616, 242, 30);
        }

        static string Rec(PedalTrackerMachine m)
        {
            var s = m.CurrentAdc; if (s == null) return "";
            return (s.AsWave ? "wave rate" : (s.SampleRate / 1000.0).ToString("0.0#", CultureInfo.InvariantCulture) + "k") + (s.Quantizer >= 5 ? " YM levels" : " " + s.Bits + "-bit") + (s.Mono ? " mono" : " st");
        }

        // A turned metal knob: skirt, cap and pointer, with a printed scale.
        void Turned(DrawingContext dc, Point c, double r, double n, bool usable, int ticks)
        {
            var t = _th;
            uint cap = usable ? t.Cap : Mix(t.Face, t.Cap, 0.35);
            for (int i = 0; i < ticks; i++)
            {
                double a = (135 + 270.0 * i / (ticks - 1)) * Math.PI / 180; bool past = i <= n * (ticks - 1) + 0.01;
                dc.DrawLine(P(usable && past ? t.A : t.Line, r > 40 ? 3 : 2), new Point(c.X + Math.Cos(a) * (r + 3), c.Y + Math.Sin(a) * (r + 3)), new Point(c.X + Math.Cos(a) * (r + (r > 40 ? 11 : 8)), c.Y + Math.Sin(a) * (r + (r > 40 ? 11 : 8))));
            }
            dc.DrawEllipse(B(Mix(cap, 0x000000, 0.4)), null, new Point(c.X, c.Y + 1.5), r, r);
            dc.DrawEllipse(B(cap), null, c, r - 1, r - 1);
            dc.DrawEllipse(B(Mix(cap, 0xFFFFFF, 0.12)), P(Mix(cap, 0xFFFFFF, 0.28), 1), c, r * 0.68, r * 0.68);
            double g = (135 + 270 * n) * Math.PI / 180;
            dc.DrawLine(P(usable ? t.Mark : t.Line, r > 40 ? 5 : 3.5), new Point(c.X + Math.Cos(g) * r * 0.42, c.Y + Math.Sin(g) * r * 0.42), new Point(c.X + Math.Cos(g) * (r - 3), c.Y + Math.Sin(g) * (r - 3)));
        }

        // ── Drum machine ─────────────────────────────────────────────────────
        void PaintDrum(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th; var md = m.CurrentModel;
            double lx = _scopeRect.Left - 12;
            Box(dc, t.A, new Rect(FX, TOP, FW, 6));
            var g = new Rect(lx, 66, 466, 158);
            dc.DrawRoundedRectangle(B(Mix(t.Face, 0x000000, 0.55)), null, new Rect(g.Left - 5, g.Top - 5, g.Width + 10, g.Height + 10), 4, 4);
            Box(dc, t.Scr, g);
            Fit(dc, md.Name.ToUpperInvariant(), MonoBold, 24, t.ScrInk, g.Left + 12, g.Top + 8, 330);
            RightText(dc, md.Year, MonoFace, 24, t.ScrDim, g.Right - 12, g.Top + 8);
            Traces(dc, m, Mix(t.Scr, t.ScrInk, 0.25), t.ScrDim, t.ScrInk, 2.4);
            Text(dc, Rec(m), MonoFace, 11, t.ScrDim, g.Left + 12, g.Bottom - 16);
            RightText(dc, Status(m), MonoFace, 11, t.ScrInk, g.Right - 12, g.Bottom - 16);

            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds; uint ink = usable ? t.Ink : Mix(t.Face, t.Dim, 0.6);
                if (c is Knob k)
                {
                    double x = r.Left + r.Width / 2, y0 = r.Top + 34, y1 = r.Bottom - 34, n = Norm(k, m);
                    Centre(dc, ValueOf(k, m, usable), BoldFace, 11, ink, new Rect(r.Left - 6, r.Top, r.Width + 12, 16));
                    for (int i = 0; i <= 10; i++)
                    {
                        double y = y1 + (y0 - y1) * i / 10, l = i % 5 == 0 ? 22 : 16;
                        dc.DrawLine(P(t.Line, 1.5), new Point(x - l, y), new Point(x + l, y));
                    }
                    dc.DrawRoundedRectangle(B(0x0C0D0F), null, new Rect(x - 4, y0 - 8, 8, y1 - y0 + 16), 4, 4);
                    double cy = y1 + (y0 - y1) * n;
                    if (usable) Box(dc, t.A, new Rect(x - 1.5, cy, 3, Math.Max(0, y1 - cy + 4)));
                    uint cap = usable ? t.Cap : Mix(t.Face, t.Cap, 0.4);
                    dc.DrawRoundedRectangle(B(Mix(cap, 0x000000, 0.45)), null, new Rect(x - 18, cy - 9, 36, 21), 3, 3);
                    dc.DrawRoundedRectangle(B(cap), null, new Rect(x - 18, cy - 11, 36, 19), 3, 3);
                    Box(dc, usable ? t.Mark : t.Line, new Rect(x - 18, cy - 3, 36, 3));
                    Centre(dc, Label(k, m), BoldFace, 11, ink, new Rect(r.Left - 4, r.Bottom - 16, r.Width + 8, 16));
                }
                else if (c is Selector s) { Text(dc, "VARIANT", BoldFace, 11, ink, r.Left, r.Top - 18); Pick(dc, r, Choice(s, m), usable, 2); }
                else Lamp(dc, r, c.Label, c.Get(m) != 0 && usable, usable, 2);
            }
            double px = _levelRect.Left;
            Text(dc, "PADS SHOW THE LEVEL, LEFT AND RIGHT", BoldFace, 9, t.Dim, px, 303);
            Wrap(dc, Help, UiFace, 11, t.Dim, px, 444, 234, 60);
            dc.DrawLine(P(t.Line, 2), new Point(FX, 540), new Point(FR, 540));
            FactRow(dc, m, 236, 550, 724, t.Ink, t.Dim, UiFace);
            Wrap(dc, md.Notes, UiFace, 11, t.Ink, 236, 600, 720, 50);
        }

        // ── Keyboard sampler ─────────────────────────────────────────────────
        void PaintKeys(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th; var md = m.CurrentModel; bool f = t.Flip;
            var g = new Rect(232, 60, 728, 172);
            dc.DrawRoundedRectangle(B(t.Scr), P(t.Line, 2), g, 8, 8);
            double tx = f ? 612 : 250;
            Fit(dc, md.Name, MonoBold, 25, t.ScrInk, tx, 74, 330);
            Text(dc, md.Year + "  " + Rec(m), MonoFace, 13, t.ScrDim, tx, 106);
            Text(dc, Status(m), MonoFace, 13, t.ScrInk, tx, 124);
            FactLine(dc, m, tx, 150, 330, t.ScrInk, t.ScrDim);
            GridDots(dc, _scopeRect, Mix(t.Scr, t.ScrInk, 0.28));
            Traces(dc, m, Mix(t.Scr, t.ScrInk, 0.3), t.ScrDim, t.ScrInk, 2.4);

            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds; uint ink = usable ? t.Ink : Mix(t.Face, t.Dim, 0.7);
                if (c is Knob k)
                {
                    dc.DrawRoundedRectangle(B(t.Panel), null, r, 5, 5);
                    Text(dc, Label(k, m), BoldFace, 11, ink, r.Left + 10, r.Top + 9);
                    const int seg = 26; double n = Norm(k, m), x0 = r.Left + 82, sw = 7;
                    int lit = (int)Math.Round(n * (seg - 1));
                    for (int i = 0; i < seg; i++)
                        Box(dc, !usable ? Mix(t.Panel, t.Line, 0.5) : i < lit ? Mix(t.Panel, t.A, 0.62) : i == lit ? t.A : t.Line,
                            new Rect(x0 + i * sw, i == lit ? r.Top + 6 : r.Top + 11, 5, i == lit ? 22 : 12));
                    RightText(dc, ValueOf(k, m, usable), MonoBold, 12, ink, r.Right - 8, r.Top + 9);
                }
                else if (c is Selector s) Pick(dc, r, "Variant: " + Choice(s, m), usable, 5);
                else Lamp(dc, r, c.Label, c.Get(m) != 0 && usable, usable, 5);
            }
            Fit(dc, Help, UiFace, 11, t.Dim, 602, 438, 356);
            Text(dc, "ABOUT", BoldFace, 9, t.Dim, 232, 472);
            Wrap(dc, md.Notes, UiFace, 12, t.Ink, 232, 485, 724, 74);
            Box(dc, t.A, new Rect(FX, 566, FW, 6));
        }

        void FactLine(DrawingContext dc, PedalTrackerMachine m, double x, double y, double w, uint ink, uint dim)
        {
            var (_, play, filt) = Facts(m);
            Text(dc, "PLAYS", MonoFace, 10, dim, x, y); Wrap(dc, play, MonoFace, 11, ink, x + 50, y - 1, w - 50, 30);
            Text(dc, "FILTERS", MonoFace, 10, dim, x, y + 32); Wrap(dc, filt, MonoFace, 11, ink, x + 50, y + 31, w - 50, 30);
        }

        // ── Home computer ────────────────────────────────────────────────────
        void PaintDesk(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th; var md = m.CurrentModel; bool f = t.Flip;
            Box(dc, t.Panel, new Rect(FX, TOP, FW, 24));
            Text(dc, md.Name, MonoBold, 14, t.Ink, 222, 47);
            RightText(dc, md.Year, MonoFace, 14, t.Ink, 966, 47);

            double a = f ? 604 : 228, b = f ? 228 : 604, sx = f ? 462 : 228, lx = f ? 228 : 742;
            Win(dc, new Rect(a, 80, 360, 208), "Machine");
            double y = FactList(dc, m, a + 12, 110, 336, t.Ink, t.Dim, UiFace, 12);
            Win(dc, new Rect(b, 80, 360, 208), "Test tone, 1 kHz");
            Box(dc, t.Scr, _scopeRect);
            Traces(dc, m, Mix(t.Scr, t.ScrInk, 0.35), t.ScrDim, t.ScrInk, 2.4);
            Win(dc, new Rect(sx, 304, 502, 340), "Sound");
            Win(dc, new Rect(lx, 304, 222, 172), "Level");
            Win(dc, new Rect(lx, 492, 222, 152), Status(m));
            Wrap(dc, Help + (md.Amiga ? "\n\nRate all the way down keeps each sample at its own rate." : ""), UiFace, 12, t.Ink, lx + 12, 522, 198, 116);

            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds; uint ink = usable ? t.Ink : Mix(t.Panel, t.Dim, 0.6);
                if (c is Knob k)
                {
                    Text(dc, Label(k, m), MonoBold, 13, ink, r.Left, r.Top + 5);
                    var tr = new Rect(r.Left + 76, r.Top + 4, 286, 18);
                    Box(dc, usable ? Mix(t.Panel, t.Face, 0.35) : t.Panel, tr, t.Line, 1.5);
                    double gx = tr.Left + 3 + Norm(k, m) * (tr.Width - 40);
                    Box(dc, usable ? t.Cap : Mix(t.Panel, t.Dim, 0.4), new Rect(gx, tr.Top + 3, 34, tr.Height - 6));
                    Text(dc, ValueOf(k, m, usable), MonoFace, 13, ink, tr.Right + 12, r.Top + 5);
                }
                else
                {
                    bool on = c is Toggle && c.Get(m) != 0 && usable;
                    // Two-pixel drop edge, as desktop buttons have
                    Box(dc, t.Line, new Rect(r.Left + 2, r.Top + 2, r.Width, r.Height));
                    Box(dc, on ? t.Ink : t.Panel, r, t.Line, 1.5);
                    if (c is Selector s)
                    {
                        Text(dc, "VARIANT", MonoBold, 13, ink, r.Left - 100, r.Top + 5);
                        Fit(dc, Choice(s, m), MonoFace, 13, ink, r.Left + 9, r.Top + 5, r.Width - 32);
                        if (usable) Down(dc, r.Right - 14, r.Top + 11, t.Ink);
                    }
                    else Centre(dc, usable ? (on ? "Stereo on" : "Stereo off") : "Stereo", MonoBold, 13, on ? t.Panel : ink, r);
                }
            }
            Wrap(dc, md.Notes, UiFace, 10, t.Dim, sx + 12, 577, 478, 62);
        }

        void Win(DrawingContext dc, Rect r, string title)
        {
            var t = _th;
            Box(dc, Mix(t.Face, 0x000000, 0.4), new Rect(r.Left + 4, r.Top + 4, r.Width, r.Height));
            Box(dc, t.Panel, r, t.Line, 2);
            for (int i = 0; i < 4; i++) Box(dc, t.A, new Rect(r.Left + 28, r.Top + 6 + i * 4, r.Width - 34, 2));
            Box(dc, t.Panel, new Rect(r.Left + 6, r.Top + 6, 14, 14), t.Line, 2);
            Box(dc, t.A, new Rect(r.Left + 11, r.Top + 11, 4, 4));
            var ft = Ft(title, MonoBold, 13, t.Ink);
            Box(dc, t.Panel, new Rect(r.Left + 34, r.Top + 3, ft.Width + 12, 19));
            dc.DrawText(ft, new Point(r.Left + 40, r.Top + 5));
            dc.DrawLine(P(t.Line, 2), new Point(r.Left, r.Top + 25), new Point(r.Right, r.Top + 25));
        }

        // ── Toy ──────────────────────────────────────────────────────────────
        void PaintToy(DrawingContext dc, PedalTrackerMachine m)
        {
            var t = _th; var md = m.CurrentModel;
            dc.DrawRoundedRectangle(B(Mix(t.Face, 0x000000, 0.18)), null, new Rect(224, 60, 744, 196), 26, 26);
            double sx = _scopeRect.Left - 16;
            Fit(dc, md.Name, HeadFace, 25, On(t.Face), sx + 6, 70, 380);
            RightText(dc, md.Year, HeadFace, 25, On(t.Face), sx + 466, 70);
            dc.DrawRoundedRectangle(B(t.Scr), P(t.Panel, 5), new Rect(sx, 114, 472, 124), 16, 16);
            Traces(dc, m, Mix(t.Scr, t.ScrInk, 0.3), t.ScrDim, t.ScrInk, 3.2);
            Text(dc, Rec(m), MonoFace, 11, t.ScrDim, sx + 18, 218);
            RightText(dc, Status(m), MonoFace, 11, t.ScrInk, sx + 456, 218);

            uint[] caps = { t.B, t.A, t.Panel, t.B, t.A, t.Panel, t.B };
            int i = 0;
            foreach (var (c, usable) in Shown(m))
            {
                var r = c.Bounds;
                if (c is Knob k)
                {
                    uint cap = usable ? caps[i % 7] : Mix(t.Face, t.Ink, 0.12); i++;
                    var o = new Point(r.Left + r.Width / 2, r.Top + 46); double n = Norm(k, m), g = (135 + 270 * n) * Math.PI / 180;
                    for (int j = 0; j < 11; j++)
                    {
                        double q = (135 + 27.0 * j) * Math.PI / 180;
                        dc.DrawEllipse(B(usable && j <= n * 10 + 0.01 ? t.Panel : Mix(t.Face, 0x000000, 0.3)), null, new Point(o.X + Math.Cos(q) * 44, o.Y + Math.Sin(q) * 44), 2.8, 2.8);
                    }
                    dc.DrawEllipse(B(t.Ink), null, new Point(o.X, o.Y + 4), 35, 35);
                    dc.DrawEllipse(B(cap), P(t.Ink, 3), o, 34, 34);
                    dc.DrawEllipse(B(usable ? t.Ink : t.Line), null, new Point(o.X + Math.Cos(g) * 22, o.Y + Math.Sin(g) * 22), 6, 6);
                    Centre(dc, Label(k, m), HeadFace, 13, On(t.Face), new Rect(r.Left, r.Bottom - 38, r.Width, 18));
                    Centre(dc, ValueOf(k, m, usable), BoldFace, 12, On(t.Face), new Rect(r.Left, r.Bottom - 20, r.Width, 16));
                }
                else
                {
                    bool on = c is Selector ? usable : c.Get(m) != 0 && usable;
                    uint fill = c is Selector ? t.Panel : on ? t.B : t.Panel;
                    dc.DrawRoundedRectangle(B(t.Ink), null, new Rect(r.Left, r.Top + 4, r.Width, r.Height), 17, 17);
                    dc.DrawRoundedRectangle(B(usable ? fill : Mix(t.Face, t.Panel, 0.45)), P(t.Ink, 2.5), r, 17, 17);
                    if (c is Selector s) { Fit(dc, Choice(s, m), BoldFace, 13, t.Ink, r.Left + 18, r.Top + 8, r.Width - 46); if (usable) Down(dc, r.Right - 22, r.Top + 15, t.Ink); }
                    else Centre(dc, on ? "STEREO ON" : "STEREO", HeadFace, 12, usable ? On(fill) : t.Ink, r);
                }
            }
            dc.DrawRoundedRectangle(B(t.Panel), P(t.Ink, 2.5), new Rect(236, 476, 720, 118), 16, 16);
            FactRow(dc, m, 254, 486, 690, t.Ink, t.Dim, UiFace, 12);
            Wrap(dc, md.Notes, UiFace, 11, t.Ink, 254, 538, 684, 52);

            // Mini keys: only decoration
            double kw = FW / 24;
            for (int k = 0; k < 24; k++)
            {
                dc.DrawRoundedRectangle(B(0xFFFFFF), P(t.Ink, 2), new Rect(FX + k * kw, 612, kw, 60), 6, 6);
                int n7 = k % 7; if (n7 == 0 || n7 == 3) dc.DrawEllipse(B(n7 == 0 ? t.A : t.B), null, new Point(FX + (k + 0.5) * kw, 648), 5, 5);
            }
            for (int k = 0; k < 23; k++) if (k % 7 != 2 && k % 7 != 6) dc.DrawRoundedRectangle(B(t.Ink), null, new Rect(FX + (k + 1) * kw - 8, 612, 16, 24), 3, 3);
        }

        // ── Levels: drawn live over the cached face ──────────────────────────
        static double LevelNorm(float peak)
            => peak > 1e-6f ? Math.Clamp((20.0 * Math.Log10(peak) + 60.0) / 66.0, 0.0, 1.0) : 0.0;     // -60 .. +6 dBFS

        void Levels(DrawingContext dc)
        {
            var t = _th; var r = _levelRect;
            double l = LevelNorm(_meterL), q = LevelNorm(_meterR);
            const double full = 60.0 / 66.0;                                                           // 0 dBFS
            switch (t.Kit)
            {
                case Kit.Clean:
                    Box(dc, t.Panel, r);
                    Box(dc, l > full ? t.A : t.Ink, new Rect(r.Left, r.Top, r.Width * l, 6));
                    Box(dc, q > full ? t.A : t.Ink, new Rect(r.Left, r.Top + 8, r.Width * q, 6));
                    break;
                case Kit.Blueprint:
                    for (int c = 0; c < 2; c++)
                    {
                        double n = c == 0 ? l : q, x = r.Left + 22 + c * 52, h = r.Height - 36;
                        dc.DrawRectangle(null, P(t.Dim, 1), new Rect(x, r.Top + 26, 40, h));
                        for (double y = 0; y < h * n; y += 5) dc.DrawLine(P(n > full ? t.A : t.B, 2), new Point(x + 2, r.Top + 25 + h - y), new Point(x + 38, r.Top + 25 + h - y));
                    }
                    break;
                case Kit.Rack:
                    for (int c = 0; c < 2; c++)
                        for (int i = 0; i < 22; i++)
                        {
                            bool on = i < (c == 0 ? l : q) * 22 - 0.05;
                            dc.DrawEllipse(B(on ? i > 19 ? 0xFF3B30u : i > 15 ? 0xFFD60Au : 0x46E06Du : Mix(t.Face, 0x000000, 0.6)), null, new Point(r.Left + 6 + i * 11, r.Top + 8 + c * 18), 4, 4);
                        }
                    break;
                case Kit.Drum:
                    for (int i = 0; i < 16; i++)
                    {
                        int col = i % 4, row = 3 - i / 4, step = row * 2 + (col & 1);
                        double n = Math.Clamp((col < 2 ? l : q) * 8 - step, 0, 1), s = (r.Width - 24) / 4;
                        var p = new Rect(r.Left + col * (s + 8), r.Top + (i / 4) * (s + 8), s, s);
                        uint pad = Mix(t.Face, t.Cap, 0.35);
                        dc.DrawRoundedRectangle(B(Mix(t.Face, 0x000000, 0.5)), null, new Rect(p.Left, p.Top + 2, s, s), 5, 5);
                        dc.DrawRoundedRectangle(B(Mix(pad, step >= 7 ? t.B : t.A, n)), null, new Rect(p.Left, p.Top, s, s - 1), 5, 5);
                    }
                    break;
                case Kit.Keys:
                {
                    const int white = 28; double kw = r.Width / white;
                    for (int i = 0; i < white; i++)
                    {
                        double d = i < 14 ? 13 - i : i - 14;                       // from the middle outwards
                        bool on = d < (i < 14 ? l : q) * 14 - 0.05;
                        dc.DrawRoundedRectangle(B(on ? d > 12 ? t.B : t.A : 0xF4F1E8), P(0x101010, 1.5), new Rect(r.Left + i * kw, r.Top, kw, r.Height + 8), 3, 3);
                    }
                    for (int i = 0; i < white - 1; i++)
                        if (i % 7 != 2 && i % 7 != 6) dc.DrawRoundedRectangle(B(0x141414), null, new Rect(r.Left + (i + 1) * kw - 8, r.Top, 16, r.Height * 0.6), 2, 2);
                    break;
                }
                case Kit.Desk:
                    for (int c = 0; c < 2; c++)
                    {
                        double n = c == 0 ? l : q, y = r.Top + 8 + c * 54;
                        Text(dc, c == 0 ? "Left" : "Right", MonoFace, 13, t.Ink, r.Left, y);
                        for (int i = 0; i < 16; i++) dc.DrawRectangle(i < n * 16 - 0.05 ? B(i > 14 ? 0xD62828 : t.Cap) : B(Mix(t.Panel, t.Dim, 0.18)), null, new Rect(r.Left + i * 12, y + 20, 10, 18));
                    }
                    break;
                case Kit.Toy:
                    for (int y = 0; y < 9; y++)
                        for (int x = 0; x < 11; x++)
                        {
                            double dx = (x - 5) / 5.4, dy = (y - 4) / 4.4, d = Math.Sqrt(dx * dx + dy * dy);
                            if (d > 1.02) continue;
                            bool on = d < (x < 5 ? l : x > 5 ? q : Math.Max(l, q)) * 1.02 && Math.Max(l, q) > 0.02;
                            dc.DrawEllipse(B(on ? d > 0.93 ? t.A : t.B : t.Ink), null, new Point(r.Left + r.Width / 2 + (x - 5) * 18.5, r.Top + r.Height / 2 + (y - 4) * 18.5), 6, 6);
                        }
                    break;
            }
        }

        // ── Shared pieces ────────────────────────────────────────────────────
        void Traces(DrawingContext dc, PedalTrackerMachine m, uint input, uint held, uint output, double w)
        {
            var r = _scopeRect;
            if (_preview == null) BuildPreview(m, r);
            dc.PushClip(new RectangleGeometry(r));
            Poly(dc, P(input, 1.2), _previewSine);
            if (m.EmulationParam) Poly(dc, P(held, 1.4), _previewStair);
            Poly(dc, P(output, w), _preview);
            dc.Pop();
        }

        void Legend(DrawingContext dc, PedalTrackerMachine m, uint input, uint held, uint output, Typeface f)
        {
            var r = _scopeRect; double y = r.Bottom - 17;
            Text(dc, "1 kHz test tone", f, 11, input, r.Left + 8, y);
            RightText(dc, "input", f, 11, input, r.Right - 112, y);
            RightText(dc, "held", f, 11, held, r.Right - 66, y);
            RightText(dc, "output", f, 11, output, r.Right - 10, y);
        }

        static void GridDots(DrawingContext dc, Rect r, uint col)
        {
            for (int y = 0; y <= 4; y++)
                for (int x = 0; x <= 20; x++) Box(dc, col, new Rect(r.Left + r.Width * x / 20 - 0.5, r.Top + r.Height * y / 4 - 0.5, 1.5, 1.5));
        }

        void Pick(DrawingContext dc, Rect r, string text, bool usable, double radius)
        {
            var t = _th;
            dc.DrawRoundedRectangle(B(t.Panel), P(t.Line, 1.5), r, radius, radius);
            Fit(dc, text, BoldFace, 12, usable ? t.Ink : Mix(t.Panel, t.Dim, 0.75), r.Left + 10, r.Top + (r.Height - 16) / 2, r.Width - 34);
            if (usable) Down(dc, r.Right - 15, r.Top + r.Height / 2 - 2, t.Dim);
        }

        void Lamp(DrawingContext dc, Rect r, string text, bool on, bool usable, double radius)
        {
            var t = _th;
            dc.DrawRoundedRectangle(B(on ? t.A : t.Panel), P(t.Line, 1.5), r, radius, radius);
            uint ink = on ? On(t.A) : usable ? t.Ink : Mix(t.Panel, t.Dim, 0.75);
            dc.DrawEllipse(B(on ? On(t.A) : Mix(t.Panel, 0x000000, 0.45)), null, new Point(r.Left + 14, r.Top + r.Height / 2), 4, 4);
            Text(dc, text, BoldFace, 12, ink, r.Left + 26, r.Top + (r.Height - 16) / 2);
        }

        static void Arrow(DrawingContext dc, uint col, double x0, double y, double x1) => Arrow(dc, col, x0, y, x1, y);
        static void Arrow(DrawingContext dc, uint col, double x0, double y0, double x1, double y1)
        {
            dc.DrawLine(P(col, 1.5), new Point(x0, y0), new Point(x1, y1));
            double ux = Math.Sign(x1 - x0), uy = Math.Sign(y1 - y0);
            Fill(dc, col, new Point(x1, y1), new Point(x1 - ux * 6 - uy * 4, y1 - uy * 6 - ux * 4), new Point(x1 - ux * 6 + uy * 4, y1 - uy * 6 + ux * 4));
        }

        static void Tri(DrawingContext dc, uint col, double x, double y, double s)
            => Fill(dc, col, new Point(x, y), new Point(x - s, y + s * 1.5), new Point(x + s, y + s * 1.5));

        static void Down(DrawingContext dc, double x, double y, uint col)
            => Fill(dc, col, new Point(x - 4, y), new Point(x + 4, y), new Point(x, y + 5));

        static void Fill(DrawingContext dc, uint col, params Point[] pts)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], true, true);
                for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i], true, false);
            }
            g.Freeze();
            dc.DrawGeometry(B(col), null, g);
        }

        static void Box(DrawingContext dc, uint fill, Rect r) => dc.DrawRectangle(B(fill), null, r);
        static void Box(DrawingContext dc, uint fill, Rect r, uint line, double w = 1) => dc.DrawRectangle(B(fill), P(line, w), r);

        // ── Colour ───────────────────────────────────────────────────────────
        static readonly Dictionary<uint, Brush> _brushes = new Dictionary<uint, Brush>();
        static readonly Dictionary<(uint, double), Pen> _pens = new Dictionary<(uint, double), Pen>();

        static Brush B(uint rgb)
        {
            if (_brushes.TryGetValue(rgb, out var b)) return b;
            if (_brushes.Count > 2000) _brushes.Clear();
            var n = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            n.Freeze();
            return _brushes[rgb] = n;
        }

        static Pen P(uint rgb, double w)
        {
            if (_pens.TryGetValue((rgb, w), out var p)) return p;
            if (_pens.Count > 2000) _pens.Clear();
            var n = new Pen(B(rgb), w) { LineJoin = PenLineJoin.Round };
            n.Freeze();
            return _pens[(rgb, w)] = n;
        }

        internal static uint Mix(uint a, uint b, double f)
        {
            uint C(int s) { double x = (a >> s) & 255, y = (b >> s) & 255; return (uint)Math.Round(x + (y - x) * f); }
            return C(16) << 16 | C(8) << 8 | C(0);
        }

        internal static double Lum(uint c)
        {
            double L(int s) { double v = ((c >> s) & 255) / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
            return 0.2126 * L(16) + 0.7152 * L(8) + 0.0722 * L(0);
        }

        // The theme's colour in the list and title row; its face if the accent is black.
        static uint Hot(Theme t) => Bright(Lum(t.A) < 0.005 ? t.Face : t.A);

        // Black or white, whichever reads better on c.
        internal static uint On(uint c) => Lum(c) > 0.18 ? 0x121212u : 0xFFFFFFu;

        // An accent made light enough for the black list and title row.
        internal static uint Bright(uint c)
        {
            for (int i = 0; i < 12 && Lum(c) < 0.22; i++) c = Mix(c, 0xFFFFFF, 0.14);
            return c;
        }

        // ── Text ─────────────────────────────────────────────────────────────
        static Typeface Face(string family, FontWeight w) => new Typeface(new FontFamily(family), FontStyles.Normal, w, FontStretches.Normal);

        FormattedText Ft(string s, Typeface f, double size, uint col)
            => new FormattedText(s ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, size, B(col), _dip);

        void Text(DrawingContext dc, string s, Typeface f, double size, uint col, double x, double y) => dc.DrawText(Ft(s, f, size, col), new Point(x, y));

        void RightText(DrawingContext dc, string s, Typeface f, double size, uint col, double right, double y)
        {
            var t = Ft(s, f, size, col);
            dc.DrawText(t, new Point(right - t.Width, y));
        }

        void Centre(DrawingContext dc, string s, Typeface f, double size, uint col, Rect r)
        {
            var t = Ft(s, f, size, col);
            dc.DrawText(t, new Point(r.Left + (r.Width - t.Width) / 2, r.Top + (r.Height - t.Height) / 2));
        }

        // One line, cut with an ellipsis if it is too long.
        void Fit(DrawingContext dc, string s, Typeface f, double size, uint col, double x, double y, double w)
        {
            var t = Ft(s, f, size, col);
            t.MaxLineCount = 1; t.MaxTextWidth = w; t.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(t, new Point(x, y));
        }

        // Several lines; returns the height used.
        double Wrap(DrawingContext dc, string s, Typeface f, double size, uint col, double x, double y, double w, double h)
        {
            var t = Ft(s, f, size, col);
            t.MaxTextWidth = w; t.MaxTextHeight = h; t.Trimming = TextTrimming.WordEllipsis;
            dc.DrawText(t, new Point(x, y));
            return t.Height;
        }
    }
}

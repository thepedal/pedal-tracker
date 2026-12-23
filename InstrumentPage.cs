// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - the instrument page of the panel (v2.9).
//
// INSTRUMENTS in the title row turns the panel into an editor for the settings
// that belong to a wave (Instruments.cs): envelopes, fade-out, auto-vibrato and
// ringing notes for FastTracker 2 and Impulse Tracker modes, holds and synth
// sounds for OctaMED mode.  The list on the left becomes the waves of the song.
//
// Like the rest of the panel it is painted, not built from WPF controls.  What
// can be clicked is a list of Items, made again after every change; everything
// that edits goes through Change(), which hands the machine a new copy
// (InstrumentEdit.cs).  The moving parts, where the notes are in an envelope or
// a list, are drawn on top of the cached picture, as the level meters are.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace WDE.PedalTracker
{
    internal sealed partial class DacPanel
    {
        const double PX = 232, PW = 728, PR = PX + PW;              // the page inside its margins
        const double LIST_ROW = 17, LIST_ROWS = 15;
        const int VOL = 0, PAN = 1, PITCH = 2;

        /// <summary>Something on the page that can be clicked, dragged or turned with the wheel.</summary>
        sealed class Item
        {
            public Rect R;
            public Action Click, Menu, Reset;
            public Action<int> Wheel;
            public Func<Point, Action<Point>> Drag;                 // called at the start; what it returns follows the mouse
        }

        static readonly Rect _insButton = new Rect(234, 9, 102, 26);
        readonly List<Item> _items = new List<Item>();
        bool _insPage;
        int _wave = 1, _railTop, _env = VOL, _point = -1;
        int _list = -1, _line;                                      // the list with the keyboard, or -1
        bool _half;                                                 // one of two hex digits has been typed
        readonly int[] _listTop = new int[2];
        Rect _plot, _keys; readonly Rect[] _listRect = new Rect[2];
        double _viewEnd = 64;
        Action<Point> _pageDrag; bool _dragNew;
        int _tryKey = -1, _octave = 4; Key _tryDown = Key.None;
        List<(int slot, string name, int kind)> _waves = new List<(int, string, int)>();
        object _seen; int _wavesIn;
        readonly int[] _heads = new int[80]; int _headStamp;
        static XmInstrument _clip;                                  // shared by every Pedal Tracker

        // The page's own colours: the clean page, with an accent for each kind.
        static readonly uint[] KindColour = { 0x1F6F8B, 0x2E7D4F, 0xC93A25 };
        static readonly uint PG = 0xF2EEE3, PG2 = 0xE5DFD0, PINK = 0x1D1C1A, PDIM = 0x5E584E, PLINE = 0xC9C1AE;
        uint Accent => KindColour[Math.Max(0, InstrumentKit.KindOfMode(M?.ModeParam ?? 0))];

        XmInstrument Cur => M?.InstrumentOf(_wave);
        void Redraw() { _face = null; InvalidateVisual(); }

        void Change(Action<XmInstrument> f, bool keep = true)
        {
            var i = Cur?.Clean();
            if (i == null) return;
            f(i);
            M.EditInstrument(_wave, i, keep);
            Redraw();
        }

        // During a drag only the first change is a step for undo.
        void DragChange(Action<XmInstrument> f) { Change(f, _dragNew); _dragNew = false; }

        void OpenPage(bool on)
        {
            _insPage = on; _list = -1; _pageDrag = null; EndTry();
            if (on) { FindWaves(true); if (!_waves.Any(w => w.slot == _wave) && _waves.Count > 0) _wave = _waves[0].slot; ShowWave(); }
            Redraw();
        }

        void PickWave(int slot)
        {
            EndTry();
            if (slot == _wave) return;
            _wave = slot; _point = -1; _list = -1; _line = 0; _listTop[0] = _listTop[1] = 0;
            ShowWave(); Redraw();
        }

        // ── The waves on the left ────────────────────────────────────────────
        static double RailY => TOP + 8 + HEAD;
        static int RailRowsShown => (int)((H - RailY - 34) / ROW);

        bool FindWaves(bool now)
        {
            if (!now && --_wavesIn > 0) return false;
            _wavesIn = 30;                                          // about once a second
            var m = M; if (m == null) return false;
            var l = new List<(int, string, int)>(); var names = m.WaveNames();
            for (int i = 1; i < names.Length; i++)
            {
                string n = names[i]; int k = InstrumentKit.KindOf(m.InstrumentOf(i));
                if (n != null || k >= 0) l.Add((i, n ?? "(no wave)", k));
            }
            if (l.SequenceEqual(_waves)) return false;
            _waves = l;
            _railTop = Math.Clamp(_railTop, 0, Math.Max(0, l.Count - RailRowsShown));
            return true;
        }

        void ShowWave()
        {
            int at = _waves.FindIndex(w => w.slot == _wave);
            if (at < 0) return;
            if (at < _railTop) _railTop = at;
            if (at >= _railTop + RailRowsShown) _railTop = at - RailRowsShown + 1;
        }

        void PaintWaves(DrawingContext dc, PedalTrackerMachine m)
        {
            Box(dc, 0x1A1917, new Rect(0, TOP, RAIL_W, H - TOP));
            Text(dc, "WAVES", BoldFace, 9, 0x8A857A, 12, TOP + 12);
            dc.DrawLine(P(FAINT, 1), new Point(56, TOP + 19.5), new Point(RAIL_W - 12, TOP + 19.5));
            int kind = InstrumentKit.KindOfMode(m.ModeParam);
            if (_waves.Count == 0) Wrap(dc, "No waves yet. Load some into the wavetable.", UiFace, 12, 0x8A857A, 12, RailY + 4, RAIL_W - 24, 60);
            for (int r = 0; r < RailRowsShown && r + _railTop < _waves.Count; r++)
            {
                var (slot, name, k) = _waves[r + _railTop]; double y = RailY + r * ROW; bool sel = slot == _wave;
                if (sel) Box(dc, PAPER, new Rect(0, y, RAIL_W, ROW));
                uint ink = sel ? INK : 0xD9D4C7, dim = sel ? 0x5E584Eu : 0x8A857A;
                Text(dc, slot.ToString("X2"), MonoFace, 11, dim, 12, y + 3);
                Fit(dc, name, sel ? MonoBold : MonoFace, 12, ink, 34, y + 2.5, k >= 0 ? 138 : 166);
                if (k >= 0)
                {
                    uint c = k == kind ? (sel ? KindColour[k] : Bright(KindColour[k])) : dim;
                    RightText(dc, k == 0 ? "XM" : k == 1 ? "IT" : "MED", MonoBold, 10, c, RAIL_W - 8, y + 4);
                }
                int s = slot;
                Add(new Rect(0, y, RAIL_W, ROW), () => PickWave(s));
            }
            if (_waves.Count > RailRowsShown)
            {
                double h = RailRowsShown * ROW, k = h / _waves.Count;
                Box(dc, 0x55514A, new Rect(RAIL_W - 3, RailY + _railTop * k, 3, Math.Max(12, RailRowsShown * k)));
            }
            if (kind == InstrumentKit.KIND_MED)
                Button(dc, new Rect(8, H - 30, RAIL_W - 16, 24), "NEW SYNTH WAVEFORMS", true, () =>
                {
                    int slot = 0;
                    try { slot = m.MakeWaveforms(); } catch { }
                    if (slot > 0) { FindWaves(true); _wave = 0; PickWave(slot); }
                }, dark: true);
        }

        // ── The page ─────────────────────────────────────────────────────────
        void PaintPage(DrawingContext dc, PedalTrackerMachine m)
        {
            _items.Clear(); _plot = _keys = _listRect[0] = _listRect[1] = default;
            Box(dc, PG, new Rect(FX, TOP, FW, H - TOP));
            PaintWaves(dc, m);
            int kind = InstrumentKit.KindOfMode(m.ModeParam);
            if (kind < 0) { PaintNoMode(dc, m); return; }

            var i = Cur; string name = m.WaveName(_wave);
            Text(dc, _wave.ToString("X2"), MonoBold, 24, Accent, PX, TOP + 12);
            Fit(dc, name ?? "(no wave)", HeadFace, 18, PINK, PX + 40, TOP + 12, 250);
            double x = PR;
            void Top(string s, double w, bool ok, Action a) { x -= w; Button(dc, new Rect(x, TOP + 14, w, 24), s, ok, a); x -= 6; }
            Top("REDO", 50, m.CanRedo, () => { m.Redo(); Fresh(); });
            Top("UNDO", 50, m.CanUndo, () => { m.Undo(); Fresh(); });
            Top("CLEAR", 52, i != null, () => { m.EditInstrument(_wave, null); Fresh(); });
            Top("PASTE", 52, _clip != null, Paste);
            Top("COPY", 48, i != null, Copy);
            Top("START WITH...", 104, true, StartMenu);

            if (i == null) PaintStarts(dc, kind, m);
            else if (InstrumentKit.KindOf(i) != kind) PaintOther(dc, kind, i);
            else if (kind == InstrumentKit.KIND_MED) PaintMed(dc, m, i);
            else PaintEnvelopes(dc, m, i, kind);
            PaintKeyboard(dc, m);
        }

        void Fresh() { _point = -1; _half = false; FindWaves(true); Redraw(); }
        void Copy() { if (Cur != null) { _clip = Cur.Clean(); Redraw(); } }
        void Paste()
        {
            if (_clip == null) return;
            var i = _clip.Clean(); i.Wave = _wave;
            if (i.It != 0) i.Group = 1000 + _wave;
            if (i.Synth && M.WaveOf(_wave) is WaveSnapshot s && i.Shapes.Max() > s.Length) i.Shapes = InstrumentKit.Cut(s.Length, InstrumentKit.SHAPE_LEN);
            M.EditInstrument(_wave, i); Fresh();
        }

        void StartWith(int which)
        {
            M.EditInstrument(_wave, InstrumentKit.Start(InstrumentKit.KindOfMode(M.ModeParam), which, _wave, M.WaveOf(_wave)?.Length ?? 0));
            _env = which >= 7 ? PITCH : which == 6 ? PAN : VOL; Fresh();
        }

        void StartMenu()
        {
            var l = new List<(string, int, bool)>(); var s = InstrumentKit.Starts(InstrumentKit.KindOfMode(M.ModeParam));
            for (int k = 0; k < s.Length; k++) l.Add((s[k], k, false));
            ShowMenu(l, StartWith);
        }

        void PaintNoMode(DrawingContext dc, PedalTrackerMachine m)
        {
            Text(dc, PedalTrackerMachine.ModeNames[Math.Clamp(m.ModeParam, 0, 6)] + " mode has no instruments", HeadFace, 22, PINK, PX, 96);
            Wrap(dc, "Envelopes, ringing notes and synth sounds belong to three of the tracker modes. Pick one to use them. " +
                     "The mode also decides how the commands and volumes in this machine's patterns are read, so choose it before you write them, or use a second Pedal Tracker.",
                 UiFace, 14, PDIM, PX, 134, 620, 90);
            var modes = new[] { (PedalTrackerMachine.MODE_IT, "Volume, pan, and pitch or filter envelopes. Notes that ring on under the next one. Good for pads, plucks and pianos."),
                                (PedalTrackerMachine.MODE_FT2, "Volume and pan envelopes, fade-out and auto-vibrato, as in .xm songs."),
                                (PedalTrackerMachine.MODE_MED, "Holds and decays, and Amiga synth sounds made of small waveforms and two lists.") };
            for (int k = 0; k < 3; k++)
            {
                var (mode, text) = modes[k]; int kind = InstrumentKit.KindOfMode(mode);
                var r = new Rect(PX + k * 246, 250, 236, 150);
                Box(dc, PG2, r, PLINE); Box(dc, KindColour[kind], new Rect(r.Left, r.Top, r.Width, 5));
                Text(dc, InstrumentKit.KindName(kind), HeadFace, 16, PINK, r.Left + 14, r.Top + 16);
                Wrap(dc, text, UiFace, 12.5, PDIM, r.Left + 14, r.Top + 46, r.Width - 28, 90);
                Add(r, () => { SetParam("Mode", mode); Fresh(); });
            }
        }

        void PaintStarts(DrawingContext dc, int kind, PedalTrackerMachine m)
        {
            Text(dc, "This wave has no settings of its own. It plays as it is, and a note-off stops it.", UiFace, 14, PDIM, PX, 106);
            Text(dc, "START WITH", BoldFace, 10, PDIM, PX, 146);
            var s = InstrumentKit.Starts(kind);
            for (int k = 0; k < s.Length; k++)
            {
                int which = k; var r = new Rect(PX + k % 4 * 184, 166 + k / 4 * 104, 176, 94);
                Box(dc, PG2, r, PLINE);
                Text(dc, s[k], BoldFace, 13, PINK, r.Left + 12, r.Top + 8);
                var i = InstrumentKit.Start(kind, k, _wave, 128);
                var e = i.PitchEnvelope.Length > 0 ? i.PitchEnvelope : i.PanEnvelope.Length > 0 ? i.PanEnvelope : i.Envelope;
                if (kind == InstrumentKit.KIND_MED) e = i.Synth ? new[] { 0, 64, 8, 64, 9, 48, 20, 48, 34, 0 } : new[] { 0, 64, i.Hold, 64, i.Hold + (i.Decay > 0 ? 64 / i.Decay : 1), 0, 30, 0 };
                if (e.Length < 4) e = new[] { 0, 64, 30, 64 };
                double end = e[e.Length - 2];
                var p = new Point[e.Length / 2];
                for (int q = 0; q < p.Length; q++) p[q] = new Point(r.Left + 12 + (r.Width - 24) * e[q * 2] / end, r.Bottom - 12 - 46.0 * e[q * 2 + 1] / 64);
                Poly(dc, P(Accent, 2), p);
                Add(r, () => StartWith(which));
            }
        }

        void PaintOther(DrawingContext dc, int kind, XmInstrument i)
        {
            string was = InstrumentKit.KindName(InstrumentKit.KindOf(i)), now = InstrumentKit.KindName(kind);
            Text(dc, "Made for " + was, HeadFace, 20, PINK, PX, 110);
            Wrap(dc, $"These settings do nothing in {now} mode; the wave plays as it is. They can be changed to {now}'s kind, as far as it has the same things. Undo brings them back.",
                 UiFace, 14, PDIM, PX, 144, 600, 70);
            Button(dc, new Rect(PX, 220, 250, 30), "CHANGE TO " + now.ToUpperInvariant(), true, () => { M.EditInstrument(_wave, InstrumentKit.Convert(i, kind)); Fresh(); });
        }

        // ── Envelopes: FastTracker 2 and Impulse Tracker ─────────────────────
        static int[] Pts(XmInstrument i, int e) => e == VOL ? i.Envelope : e == PAN ? i.PanEnvelope : i.PitchEnvelope;
        static (int sus, int susEnd, int ls, int le) Marks(XmInstrument i, int e) => e == VOL ? (i.Sustain, i.SustainEnd, i.LoopStart, i.LoopEnd)
            : e == PAN ? (i.PanSustain, i.PanSustainEnd, i.PanLoopStart, i.PanLoopEnd) : (i.PitchSustain, i.PitchSustainEnd, i.PitchLoopStart, i.PitchLoopEnd);

        static void SetEnv(XmInstrument i, int e, int[] pts, (int sus, int susEnd, int ls, int le) k)
        {
            if (e == VOL) { i.Envelope = pts; i.Sustain = k.sus; i.SustainEnd = k.susEnd; i.LoopStart = k.ls; i.LoopEnd = k.le; }
            else if (e == PAN) { i.PanEnvelope = pts; i.PanSustain = k.sus; i.PanSustainEnd = k.susEnd; i.PanLoopStart = k.ls; i.PanLoopEnd = k.le; }
            else { i.PitchEnvelope = pts; i.PitchSustain = k.sus; i.PitchSustainEnd = k.susEnd; i.PitchLoopStart = k.ls; i.PitchLoopEnd = k.le; }
        }

        /// <summary>Adds a point (tick, value), or takes one out; the marks stay on their points.</summary>
        static int AddPoint(XmInstrument i, int e, int tick, int val)
        {
            var l = Pts(i, e).ToList(); int at = 0;
            while (at * 2 < l.Count && l[at * 2] < tick) at++;
            if (at == 0 || l.Count >= 50 || at * 2 < l.Count && l[at * 2] == tick) return -1;
            l.InsertRange(at * 2, new[] { tick, val });
            var k = Marks(i, e); int F(int p) => p >= at ? p + 1 : p;
            SetEnv(i, e, l.ToArray(), (F(k.sus), F(k.susEnd), F(k.ls), F(k.le)));
            return at;
        }

        static void RemovePoint(XmInstrument i, int e, int at)
        {
            var l = Pts(i, e).ToList();
            if (at <= 0 || l.Count <= 2 || at * 2 >= l.Count) return;           // the first point stays
            l.RemoveRange(at * 2, 2);
            int n = l.Count / 2; var k = Marks(i, e); int F(int p) => p > at || p >= n ? p - 1 : p;
            SetEnv(i, e, l.ToArray(), (F(k.sus), F(k.susEnd), F(k.ls), F(k.le)));
        }

        Point At(int tick, double val) => new Point(_plot.Left + _plot.Width * tick / _viewEnd, _plot.Bottom - _plot.Height * val / 64.0);
        int TickAt(double x) => (int)Math.Round((x - _plot.Left) / _plot.Width * _viewEnd);
        int ValAt(double y) => Math.Clamp((int)Math.Round((_plot.Bottom - y) / _plot.Height * 64.0), 0, 64);

        string EnvValue(XmInstrument i, int v) => _env == VOL ? "volume " + v
            : _env == PAN ? (v == 32 ? "centre" : v < 32 ? $"{(32 - v) * 100 / 32} % left" : $"{(v - 32) * 100 / 32} % right")
            : i.PitchIsFilter != 0 ? $"filter {v * 100 / 64} %" : v == 32 ? "the note's pitch" : ((v - 32) / 2.0).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + " semitones";

        string Secs(double ticks)
        {
            double s = ticks * (M?.TickSeconds ?? 0.02);
            return s < 1 ? (s * 1000).ToString("0", CultureInfo.InvariantCulture) + " ms" : s.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        void PaintEnvelopes(DrawingContext dc, PedalTrackerMachine m, XmInstrument i, int kind)
        {
            bool it = kind == InstrumentKit.KIND_IT; int e = _env;
            if (!it && e == PITCH) e = _env = VOL;
            string[] tabs = it ? new[] { "VOLUME", "PAN", i.PitchIsFilter != 0 ? "FILTER" : "PITCH" } : new[] { "VOLUME", "PAN" };
            double x = PX, y = 98;
            for (int k = 0; k < tabs.Length; k++)
            {
                int which = k; bool on = k == e; var r = new Rect(x, y, 84, 26);
                Box(dc, on ? INK : PG2, r);
                Centre(dc, tabs[k], BoldFace, 11, on ? PAPER : PDIM, new Rect(x, y, 76, 26));
                if (Pts(i, k).Length > 0) dc.DrawEllipse(B(on ? Bright(Accent) : Accent), null, new Point(r.Right - 10, y + 13), 3.5, 3.5);
                Add(r, () => { _env = which; _point = -1; Redraw(); });
                x += 86;
            }

            var pts = Pts(i, e); int n = pts.Length / 2; var mk = Marks(i, e);
            x = PR;
            void Tog(string s, double w, bool on, bool ok, Action a) { x -= w; Toggle_(dc, new Rect(x, y, w, 26), s, on, ok, a); x -= 6; }
            if (it) Tog("CARRY", 66, (e == VOL ? i.VolCarry : e == PAN ? i.PanCarry : i.PitchCarry) != 0, n > 0,
                () => Change(c => { if (e == VOL) c.VolCarry ^= 1; else if (e == PAN) c.PanCarry ^= 1; else c.PitchCarry ^= 1; }));
            int here = _point >= 0 && _point < n ? _point : Math.Max(0, n - 2);
            Tog("LOOP", 60, mk.le >= 0, n > 0, () => Change(c => SetEnv(c, e, Pts(c, e), mk.le >= 0 ? (mk.sus, mk.susEnd, -1, -1) : (mk.sus, mk.susEnd, Math.Min(here, Math.Max(0, n - 2)), n - 1))));
            Tog("SUSTAIN", 76, mk.sus >= 0, n > 0, () => Change(c => SetEnv(c, e, Pts(c, e), mk.sus >= 0 ? (-1, -1, mk.ls, mk.le) : (here, here, mk.ls, mk.le))));
            Tog("ON", 44, n > 0, true, () => { _point = -1; Change(c => SetEnv(c, e, n > 0 ? Array.Empty<int>() : e == VOL ? new[] { 0, 64, 8, 48, 48, 0 } : new[] { 0, 32, 48, 32 }, n > 0 || e != VOL ? (-1, -1, -1, -1) : (1, 1, -1, -1))); });
            if (e == PITCH) Tog(i.PitchIsFilter != 0 ? "ACTS ON FILTER" : "ACTS ON PITCH", 116, i.PitchIsFilter != 0, true, () => Change(c => c.PitchIsFilter ^= 1));

            // The graph.  Sustain has the strip above it, the loop the one below.
            var g = new Rect(PX, 130, PW, 246);
            Box(dc, INK, g);
            _plot = new Rect(g.Left + 16, g.Top + 24, g.Width - 32, g.Height - 60);
            if (_pageDrag == null) _viewEnd = Math.Max(32, (n > 0 ? pts[n * 2 - 2] : 48) * 1.12 + 2);
            double tickPx = _plot.Width / _viewEnd; int step = 1;
            foreach (int q in new[] { 1, 2, 4, 6, 12, 24, 48, 96, 192, 384, 768, 1536, 3072, 6144, 12288 }) { step = q; if (q * tickPx >= 40) break; }
            for (int q = 0; q <= _viewEnd; q += step)
            {
                double gx = At(q, 0).X;
                dc.DrawLine(P(0x2E2C29, 1), new Point(gx, _plot.Top), new Point(gx, _plot.Bottom));
                if (gx < _plot.Right - 50) Text(dc, q.ToString(CultureInfo.InvariantCulture), MonoFace, 10, 0x8A857A, gx + 3, _plot.Bottom + 16);
            }
            for (int q = 0; q <= 4; q++) { double gy = At(0, q * 16).Y; dc.DrawLine(P(q == 2 && e != VOL ? 0x55514Au : 0x2E2C29u, 1), new Point(_plot.Left, gy), new Point(_plot.Right, gy)); }
            RightText(dc, "ticks", MonoFace, 10, 0x8A857A, g.Right - 6, _plot.Bottom + 16);
            uint hot = Bright(Accent);

            if (n == 0)
            {
                Centre(dc, e == VOL ? "No volume envelope: the note keeps its volume" + (it ? "" : ", and a note-off cuts it") : e == PAN ? "No pan envelope" : "No pitch or filter envelope", UiFace, 14, 0xA8A294, _plot);
                Centre(dc, "ON draws one to start with", UiFace, 12, 0x8A857A, new Rect(_plot.Left, _plot.Top + 24, _plot.Width, _plot.Height));
            }
            else
            {
                if (mk.le >= 0)
                {
                    double a = At(pts[mk.ls * 2], 0).X, b = At(pts[mk.le * 2], 0).X;
                    Box(dc, 0x24221F, new Rect(a, _plot.Top, Math.Max(1, b - a), _plot.Height));
                    Box(dc, 0xF7C948, new Rect(a, _plot.Bottom + 5, Math.Max(2, b - a), 3));
                    Flag(dc, a, _plot.Bottom + 3, 0xF7C948, true); Flag(dc, b, _plot.Bottom + 3, 0xF7C948, false);
                    MarkDrag(a, true, _plot.Bottom, 16, (c, p) => { var z = Marks(c, e); SetEnv(c, e, Pts(c, e), (z.sus, z.susEnd, p, Math.Max(p, z.le))); });
                    MarkDrag(b, false, _plot.Bottom, 16, (c, p) => { var z = Marks(c, e); SetEnv(c, e, Pts(c, e), (z.sus, z.susEnd, Math.Min(p, z.ls), p)); });
                }
                if (mk.sus >= 0)
                {
                    int se = it ? mk.susEnd : mk.sus;
                    double a = At(pts[mk.sus * 2], 0).X, b = At(pts[se * 2], 0).X;
                    dc.DrawLine(P(hot, 1), new Point(a, _plot.Top - 10), new Point(a, _plot.Bottom));
                    if (b > a) { dc.DrawLine(P(hot, 1), new Point(b, _plot.Top - 10), new Point(b, _plot.Bottom)); Box(dc, hot, new Rect(a, _plot.Top - 9, b - a, 3)); }
                    Flag(dc, a, _plot.Top - 13, hot, true); if (it) Flag(dc, b, _plot.Top - 13, hot, false);
                    MarkDrag(a, true, _plot.Top - 18, 16, (c, p) => { var z = Marks(c, e); SetEnv(c, e, Pts(c, e), (p, it ? Math.Max(p, z.susEnd) : p, z.ls, z.le)); }, !it);
                    if (it) MarkDrag(b, false, _plot.Top - 18, 16, (c, p) => { var z = Marks(c, e); SetEnv(c, e, Pts(c, e), (Math.Min(p, z.sus), p, z.ls, z.le)); });
                }
                var line = new Point[n];
                for (int q = 0; q < n; q++) line[q] = At(pts[q * 2], pts[q * 2 + 1]);
                Poly(dc, P(PAPER, 2), line);
                dc.DrawLine(P(0x6B665C, 1), line[n - 1], new Point(_plot.Right, line[n - 1].Y));
                for (int q = 0; q < n; q++) dc.DrawEllipse(B(q == _point ? hot : INK), P(q == _point ? hot : PAPER, 2), line[q], 4.5, 4.5);
            }

            string say = "Double-click adds a point, a right-click takes it away. The wheel makes the envelope longer or shorter.";
            if (_point >= 0 && _point < n)
                say = $"Point {_point + 1} of {n}: tick {pts[_point * 2]} ({Secs(pts[_point * 2])}), {EnvValue(i, pts[_point * 2 + 1])}. The arrow keys move it.";
            if (e == PAN && !m.PanCommandsParam && n > 0) Button(dc, new Rect(PR - 172, 379, 172, 20), "TURN PAN COMMANDS ON", true, () => { SetParam("Pan Commands", 1); });
            Fit(dc, e == PAN && !m.PanCommandsParam && n > 0 && _point < 0 ? "Pan envelopes are only heard with the Pan Commands parameter on." : say, UiFace, 12, PDIM, PX, 380, e == PAN && !m.PanCommandsParam ? PW - 180 : PW);

            // The settings below it, four to a column.
            const double cy = 406;
            double Col(int c) => PX + c * 184;
            void Title(int c, string s) { Text(dc, s, BoldFace, 10, Accent, Col(c), cy); dc.DrawLine(P(PLINE, 1), new Point(Col(c), cy + 15.5), new Point(Col(c) + 172, cy + 15.5)); }
            Rect Row(int c, int r) => new Rect(Col(c), cy + 21 + r * 36, 172, 33);

            int s0 = it ? 1 : 0;
            Title(s0, "SOUND");
            int full = it ? 1024 : 32768;
            Slide(dc, Row(s0, 0), "FADE-OUT", i.Fadeout, 0, it ? 1024 : 4095, 0, i.Fadeout == 0 ? "never" : i.Fadeout >= full ? "at once" : Secs((double)full / i.Fadeout), (c, v) => c.Fadeout = v, 2.5);
            if (it)
            {
                Slide(dc, Row(1, 1), "LEVEL", i.Level, 0, 8192, 8192, (i.Level * 100.0 / 8192).ToString("0", CultureInfo.InvariantCulture) + " %", (c, v) => c.Level = v);
                Slide(dc, Row(1, 2), "CUTOFF", i.Cutoff, -1, 127, -1, i.Cutoff < 0 ? "as it is" : i.Cutoff.ToString("X2"), (c, v) => c.Cutoff = v);
                Slide(dc, Row(1, 3), "RESONANCE", i.Resonance, -1, 127, -1, i.Resonance < 0 ? "as it is" : i.Resonance.ToString("X2"), (c, v) => c.Resonance = v);
                Title(0, "THE NEXT NOTE");
                Choose(dc, Row(0, 0), "MAKES THIS ONE", i.NewNote, new[] { "Stop", "Ring on", "Let go", "Fade" }, (c, v) => c.NewNote = v);
                Choose(dc, Row(0, 1), "ENDS OLDER ONES", i.DupCheck, new[] { "None", "Same note", "Same wave", "Any" }, (c, v) => c.DupCheck = v);
                Choose(dc, Row(0, 2), "BY", i.DupAction, new[] { "Cutting", "Letting go", "Fading" }, (c, v) => c.DupAction = v, i.DupCheck > 0);
            }
            else
            {
                Slide(dc, Row(0, 1), "PAN", i.Pan, -1, 255, -1, i.Pan < 0 ? "as it is" : i.Pan == 128 ? "centre" : i.Pan < 128 ? $"{(128 - i.Pan) * 100 / 128} % left" : $"{(i.Pan - 128) * 100 / 127} % right", (c, v) => c.Pan = v);
                if (i.Pan >= 0 && !m.PanCommandsParam) Button(dc, new Rect(Col(0), cy + 21 + 72, 172, 20), "TURN PAN COMMANDS ON", true, () => SetParam("Pan Commands", 1));
            }

            int v0 = s0 + 1;
            Title(v0, "AUTO-VIBRATO");
            Choose(dc, Row(v0, 0), "SHAPE", i.VibType, it ? new[] { "Sine", "Ramp down", "Square", "Random" } : new[] { "Sine", "Square", "Ramp down", "Ramp up" }, (c, v) => c.VibType = v, i.VibDepth > 0);
            Slide(dc, Row(v0, 1), "DEPTH", i.VibDepth, 0, it ? 64 : 15, 0, i.VibDepth == 0 ? "off" : (i.VibDepth * 100.0 / 64).ToString("0", CultureInfo.InvariantCulture) + " cents", (c, v) =>
            {
                if (c.VibDepth == 0 && v > 0) { if (c.VibRate == 0) c.VibRate = 24; if (it && c.VibSweep == 0) c.VibSweep = 32; }     // so that it can be heard
                c.VibDepth = v;
            });
            Slide(dc, Row(v0, 2), "SPEED", i.VibRate, 0, 64, 24, i.VibRate == 0 ? "still" : Secs(256.0 / i.VibRate) + " a turn", (c, v) => c.VibRate = v, 1, i.VibDepth > 0);
            Slide(dc, Row(v0, 3), it ? "BUILD-UP" : "BUILDS UP IN", i.VibSweep, 0, 255, it ? 32 : 0,
                it ? i.VibSweep == 0 ? "never starts" : Secs(i.VibDepth * 128.0 / i.VibSweep) : i.VibSweep == 0 ? "at once" : Secs(i.VibSweep), (c, v) => c.VibSweep = v, 1, i.VibDepth > 0);

            if (it)
            {
                Title(3, "THE WAVE'S SUSTAIN LOOP");
                int len = m.WaveOf(_wave)?.Length ?? 0; bool on = i.WaveSusEnd > i.WaveSusStart;
                Toggle_(dc, new Rect(Col(3), cy + 25, 172, 24), "UNTIL THE NOTE-OFF", on, len > 1, () => Change(c =>
                {
                    if (on) { c.WaveSusStart = c.WaveSusEnd = 0; return; }
                    var w = m.WaveOf(_wave); c.WaveSusStart = w.Looped ? w.LoopStart : w.Length / 2; c.WaveSusEnd = w.Looped ? w.LoopEnd : w.Length;
                }));
                Slide(dc, Row(3, 1), "FROM", i.WaveSusStart, 0, Math.Max(1, len - 1), 0, on ? i.WaveSusStart.ToString("N0", CultureInfo.InvariantCulture) : "", (c, v) => c.WaveSusStart = Math.Min(v, c.WaveSusEnd - 1), 1, on);
                Slide(dc, Row(3, 2), "TO", i.WaveSusEnd, 0, Math.Max(1, len), len, on ? i.WaveSusEnd.ToString("N0", CultureInfo.InvariantCulture) : "", (c, v) => c.WaveSusEnd = Math.Max(v, c.WaveSusStart + 1), 1, on);
                Toggle_(dc, new Rect(Col(3), cy + 21 + 108, 172, 24), "BACK AND FORTH", i.WaveSusPing != 0, on, () => Change(c => c.WaveSusPing ^= 1));
            }
            else
            {
                Title(2, "A NOTE-OFF");
                Wrap(dc, (i.HasEnvelope ? i.HasSustain ? "lets the note go on past its sustain point" : "leaves the envelope running" : "cuts the note, because it has no volume envelope")
                    + (i.HasEnvelope ? i.Fadeout > 0 ? " and starts the fade-out." : ". Without a fade-out it can go on for ever." : "."), UiFace, 12.5, PDIM, Col(2), cy + 24, 172, 100);
                Title(3, "TO USE IT");
                Wrap(dc, "Put this wave's number beside a note. The settings are saved with the song.", UiFace, 12.5, PDIM, Col(3), cy + 24, 172, 100);
            }
        }

        // Little flags for the ends of a loop: the start's points right, the end's left.
        static void Flag(DrawingContext dc, double x, double y, uint c, bool start)
            => Fill(dc, c, new Point(x, y), new Point(start ? x + 9 : x - 9, y + 5), new Point(x, y + 10));

        void MarkDrag(double x, bool start, double y, double h, Action<XmInstrument, int> set, bool both = false)
        {
            var r = start && !both ? new Rect(x - 2, y, 14, h) : both ? new Rect(x - 9, y, 20, h) : new Rect(x - 12, y, 12, h);
            _items.Add(new Item { R = r, Drag = p0 => p =>
            {
                var i = Cur; if (i == null) return;
                var pts = Pts(i, _env); int best = 0;
                for (int k = 1; k < pts.Length / 2; k++) if (Math.Abs(At(pts[k * 2], 0).X - p.X) < Math.Abs(At(pts[best * 2], 0).X - p.X)) best = k;
                var was = Marks(i, _env); var c = i.Clean(); set(c, best);
                if (Marks(c, _env) != was) DragChange(z => set(z, best));
            } });
        }

        // ── OctaMED: hold, decay and synth sounds ────────────────────────────
        void PaintMed(DrawingContext dc, PedalTrackerMachine m, XmInstrument i)
        {
            Rect Row(int r) => new Rect(PX, 140 + r * 42, 196, 34);
            bool syn = i.Synth;
            Toggle_(dc, new Rect(PX, 102, 196, 26), "SYNTH SOUND", syn, true, () => Change(c =>
            {
                if (syn) { c.Shapes = Array.Empty<int>(); return; }
                var s = InstrumentKit.Synth(InstrumentKit.Cut(m.WaveOf(_wave)?.Length ?? 0, InstrumentKit.SHAPE_LEN));
                c.Shapes = s.Shapes;
                if (c.VolList.Length == 0 && c.WaveList.Length == 0) { c.VolList = s.VolList; c.WaveList = s.WaveList; c.VolSpeed = s.VolSpeed; c.WaveSpeed = s.WaveSpeed; c.Hold = s.Hold; c.Decay = s.Decay; }
            }));
            Slide(dc, Row(0), "HOLD", i.Hold, 0, 127, 0, i.Hold == 0 ? "until the next note" : $"{i.Hold} ticks, {Secs(i.Hold)}", (c, v) => c.Hold = v);
            if (!syn)
            {
                Slide(dc, Row(1), "DECAY", i.Decay, 0, 64, 0, i.Decay == 0 ? "stops at once" : $"{i.Decay} a tick", (c, v) => c.Decay = v, 1, i.Hold > 0);
                Text(dc, "How it plays", HeadFace, 18, PINK, 470, 104);
                Wrap(dc, "A note is held for the ticks set here, then fades by the decay on every tick. A row with the wave number and no note holds it a row longer. " +
                         "Command 08 sets another hold and decay for one note.\n\nA synth sound turns the wave into a set of small waveforms. Two lists then play while a note lasts: one for its volume, one that changes the waveform.",
                     UiFace, 14, PDIM, 470, 138, 470, 240);
                PaintTrackVolumes(dc, m);
                return;
            }
            var ends = SynthList.Parse(i.VolList, SynthList.VOL);
            Slide(dc, Row(1), "THEN GO TO LINE", i.Decay, 0, Math.Max(1, i.VolList.Length - 1), 0, i.Hold == 0 ? "" : i.Decay.ToString("X2") + " of VOLUME", (c, v) => c.Decay = v, 1, i.Hold > 0);
            Slide(dc, Row(2), "VOLUME LIST SPEED", i.VolSpeed, 1, 32, 1, i.VolSpeed + (i.VolSpeed == 1 ? " tick a step" : " ticks a step"), (c, v) => c.VolSpeed = v);
            Slide(dc, Row(3), "WAVEFORM LIST SPEED", i.WaveSpeed, 1, 32, 1, i.WaveSpeed + (i.WaveSpeed == 1 ? " tick a step" : " ticks a step"), (c, v) => c.WaveSpeed = v);
            var lens = Enumerable.Range(0, i.Shapes.Length / 2).Select(k => i.Shapes[k * 2 + 1] - i.Shapes[k * 2]).Distinct().ToArray();
            int[] sizes = { 16, 32, 64, 128, 256, 512 };
            int size = lens.Length == 1 ? Array.IndexOf(sizes, lens[0]) : -1;
            Choose(dc, Row(4), "WAVEFORM LENGTH", size, sizes.Select(k => k + " points").ToArray(), (c, v) => c.Shapes = InstrumentKit.Cut(m.WaveOf(_wave)?.Length ?? 0, sizes[v]), true, lens.Length == 1 ? lens[0] + " points" : "different");

            PaintList(dc, i, SynthList.VOL, 444, "VOLUME");
            PaintList(dc, i, SynthList.WAVE, 706, "WAVEFORM");
            PaintShapes(dc, m, i);
            PaintTrackVolumes(dc, m);
        }

        void PaintList(DrawingContext dc, XmInstrument i, int which, double x, string title)
        {
            const double w = 254, y = 102;
            var steps = SynthList.Parse(which == SynthList.VOL ? i.VolList : i.WaveList, which);
            bool mine = _list == which;
            var r = _listRect[which] = new Rect(x, y + 20, w, LIST_ROWS * LIST_ROW + 4);
            Text(dc, title, BoldFace, 10, Accent, x, y + 2);
            int bytes = which == SynthList.VOL ? i.VolList.Length : i.WaveList.Length;
            RightText(dc, $"{bytes} of {SynthList.MAX}", UiFace, 10, PDIM, x + w, y + 2);
            Box(dc, INK, r, mine ? Accent : INK, 2);
            int rows = steps.Count + 1;                             // and one to add to
            if (mine) { _line = Math.Clamp(_line, 0, rows - 1); if (_line < _listTop[which]) _listTop[which] = _line; if (_line >= _listTop[which] + (int)LIST_ROWS) _listTop[which] = _line - (int)LIST_ROWS + 1; }
            _listTop[which] = Math.Clamp(_listTop[which], 0, Math.Max(0, rows - (int)LIST_ROWS));
            for (int k = 0; k < (int)LIST_ROWS && k + _listTop[which] < rows; k++)
            {
                int row = k + _listTop[which]; double ry = r.Top + 2 + k * LIST_ROW; bool sel = mine && row == _line;
                if (sel) Box(dc, PAPER, new Rect(r.Left + 2, ry, w - 4, LIST_ROW));
                uint dim = sel ? PDIM : 0x8A857A, ink = sel ? INK : PAPER, op = sel ? Accent : Bright(Accent);
                if (row < steps.Count)
                {
                    var s = steps[row];
                    Text(dc, s.At.ToString("X2"), MonoFace, 11, dim, r.Left + 8, ry + 2);
                    Text(dc, s.Op.ToString("X2"), MonoBold, 12, s.Command ? op : ink, r.Left + 32, ry + 1.5);
                    if (s.Len == 2) Text(dc, s.Arg.ToString("X2"), MonoBold, 12, ink, r.Left + 52, ry + 1.5);
                    bool jump = which == SynthList.VOL && i.Hold > 0 && s.At <= i.Decay && i.Decay < s.At + s.Len;
                    Fit(dc, SynthList.Say(which, s), UiFace, 11.5, sel ? INK : 0xBDB7A8, r.Left + 78, ry + 0.5, w - (jump ? 118 : 84));
                    if (jump) RightText(dc, "HOLD", BoldFace, 10, op, r.Right - 8, ry + 1.5);
                }
                else Text(dc, "--", MonoFace, 11, dim, r.Left + 8, ry + 2);
                int at = row;
                _items.Add(new Item
                {
                    R = new Rect(r.Left, ry, w, LIST_ROW),
                    Click = () => { _list = which; _line = at; _half = false; Redraw(); },
                    Menu = () => { _list = which; _line = at; _half = false; Redraw(); CommandMenu(); },
                    Wheel = d => { if (_list == which && _line == at) NudgeLine(d); else { _listTop[which] -= d; if (_list == which) _list = -1; Redraw(); } },
                });
            }
            double by = r.Bottom + 6;
            Button(dc, new Rect(x, by, 74, 22), "INSERT", true, () => { Take(which); InsertLine(); });
            Button(dc, new Rect(x + 80, by, 74, 22), "DELETE", steps.Count > 0, () => { Take(which); DeleteLine(); });
            Button(dc, new Rect(x + 160, by, 94, 22), "COMMAND...", true, () => { Take(which); CommandMenu(); });
        }

        void Take(int which) { if (_list != which) { _list = which; _line = Math.Max(0, SynthList.Parse(which == 0 ? Cur.VolList : Cur.WaveList, which).Count); } _half = false; }

        List<SynthStep> Steps() { var i = Cur; return i == null || _list < 0 ? new List<SynthStep>() : SynthList.Parse(_list == 0 ? i.VolList : i.WaveList, _list); }

        void Put(int at, int len, params int[] bytes) => Change(c => SynthList.Edit(c, _list, at, len, bytes));

        void InsertLine()
        {
            var s = Steps(); int at = _line < s.Count ? s[_line].At : s.Count == 0 ? 0 : s[^1].At + s[^1].Len;
            Put(at, 0, _list == SynthList.VOL ? 64 : 0); _half = false;
        }

        void DeleteLine()
        {
            var s = Steps();
            if (_line < s.Count) Put(s[_line].At, s[_line].Len);
            else if (_line > 0) { _line--; Redraw(); }
            _half = false;
        }

        // A line becomes this command; -1: a plain number.
        void SetLine(int op)
        {
            var s = Steps(); bool end = _line >= s.Count;
            int at = end ? (s.Count == 0 ? 0 : s[^1].At + s[^1].Len) : s[_line].At, len = end ? 0 : s[_line].Len, arg = end ? 1 : s[_line].Len == 2 ? s[_line].Arg : 1;
            if (op < 0) Put(at, len, _list == SynthList.VOL ? 64 : 0);
            else if (SynthList.HasArg(_list, op)) Put(at, len, op, arg);
            else Put(at, len, op);
            _half = false;
        }

        void CommandMenu()
        {
            if (_list < 0) return;
            var s = Steps(); int cur = _line < s.Count && s[_line].Command ? s[_line].Op : _line < s.Count ? -1 : -2;
            var l = new List<(string, int, bool)> { (_list == SynthList.VOL ? "00-40   A volume" : "00-3F   A waveform", -1, cur == -1) };
            foreach (int op in SynthList.Commands(_list)) l.Add((SynthList.Menu(_list, op), op, op == cur));
            ShowMenu(l, SetLine);
        }

        void NudgeLine(int d)
        {
            var s = Steps();
            if (_line >= s.Count) return;
            var q = s[_line];
            if (q.Len == 2) Put(q.At, 2, q.Op, Math.Clamp(q.Arg + d, 0, 255));
            else if (!q.Command) Put(q.At, 1, Math.Clamp(q.Op + d, 0, _list == SynthList.VOL ? 64 : 127));
            _half = false;
        }

        void TypeHex(int digit)
        {
            var s = Steps(); bool end = _line >= s.Count;
            var q = end ? default : s[_line];
            int was = end ? 0 : q.Len == 2 ? q.Arg : q.Op, v = _half ? (was << 4 | digit) & 0xFF : digit;
            bool half = !_half;
            int at = end ? (s.Count == 0 ? 0 : s[^1].At + s[^1].Len) : q.At;
            if (!end && q.Len == 2) Put(at, 2, q.Op, v);
            else if (v < 0x80) Put(at, end ? 0 : 1, v);
            else if (Array.IndexOf(SynthList.Commands(_list), v) < 0) { _half = false; return; }       // no such command
            else if (SynthList.HasArg(_list, v)) Put(at, end ? 0 : 1, v, 1);                            // the digits that follow are its argument
            else Put(at, end ? 0 : 1, v);
            _half = half;
        }

        void PaintShapes(DrawingContext dc, PedalTrackerMachine m, XmInstrument i)
        {
            var snap = m.WaveOf(_wave); int n = i.Shapes.Length / 2; const double y = 414, w = 45.5, h = 42;
            Text(dc, n == 1 ? "1 WAVEFORM" : n + " WAVEFORMS", BoldFace, 10, Accent, PX, y);
            if (snap == null) { Text(dc, "This wave is empty. Load one, or make NEW SYNTH WAVEFORMS.", UiFace, 12, PDIM, PX, y + 20); return; }
            for (int k = 0; k < Math.Min(n, 32); k++)
            {
                var r = new Rect(PX + k % 16 * w, y + 16 + k / 16 * (h + 3), w - 3, h);
                Box(dc, PG2, r);
                Text(dc, k.ToString("X2"), MonoFace, 9, PDIM, r.Left + 2, r.Top + 1);
                int a = i.Shapes[k * 2], b = i.Shapes[k * 2 + 1] > 0 ? i.Shapes[k * 2 + 1] : snap.Length;
                b = Math.Min(b, snap.Length);
                if (b - a < 2) continue;
                var p = new Point[40];
                for (int q = 0; q < p.Length; q++)
                    p[q] = new Point(r.Left + 3 + (r.Width - 6) * q / (p.Length - 1), r.Top + h / 2 + 2 - Math.Clamp(snap.L[snap.PadHead + a + (int)((long)(b - a - 1) * q / (p.Length - 1))], -1f, 1f) * (h / 2 - 6));
                Poly(dc, P(PINK, 1.2), p);
            }
        }

        void PaintTrackVolumes(DrawingContext dc, PedalTrackerMachine m)
        {
            const double y = 526; double w = PW / 16; var tv = m.TrackVolumesNow;
            Text(dc, "TRACK VOLUMES, FOR EVERY WAVE", BoldFace, 10, Accent, PX, y);
            for (int k = 0; k < 16; k++)
            {
                int t = k, v = tv != null && k < tv.Length ? tv[k] : 64; var r = new Rect(PX + k * w, y + 16, w - 4, 34);
                Box(dc, PG2, r); Box(dc, k < m.Tracks ? Mix(PG2, Accent, 0.55) : Mix(PG2, PDIM, 0.35), new Rect(r.Left, r.Bottom - r.Height * v / 64, r.Width, r.Height * v / 64));
                Text(dc, (k + 1).ToString(CultureInfo.InvariantCulture), UiFace, 10, PINK, r.Left + 3, r.Top + 1);
                RightText(dc, v.ToString(CultureInfo.InvariantCulture), MonoBold, 10, PINK, r.Right - 3, r.Bottom - 14);
                void Set(int x, bool keep) { x = Math.Clamp(x, 0, 64); if (x == V(t)) return; m.EditTrackVolume(t, x, keep); Redraw(); }
                _items.Add(new Item
                {
                    R = r, Reset = () => Set(64, true), Wheel = d => Set(V(t) + d, true),
                    Drag = p0 => { int from = V(t); return p => { int x = from + (int)Math.Round((p0.Y - p.Y) / 1.5); if (Math.Clamp(x, 0, 64) != V(t)) { Set(x, _dragNew); _dragNew = false; } }; },
                });
            }
            int V(int t) { var a = m.TrackVolumesNow; return a != null && t < a.Length ? a[t] : 64; }
        }

        // ── A keyboard to try it ─────────────────────────────────────────────
        const int KEY_LOW = 24, KEY_WHITES = 35;                    // C-2 to B-6
        static readonly int[] White = { 0, 2, 4, 5, 7, 9, 11 };
        static bool Playing(PedalTrackerMachine m) => m.SongPlays;

        IEnumerable<(int midi, Rect r, bool black)> KeyRects()
        {
            double w = _keys.Width / KEY_WHITES;
            for (int k = 0; k < KEY_WHITES; k++) yield return (KEY_LOW + k / 7 * 12 + White[k % 7], new Rect(_keys.Left + k * w, _keys.Top, w, _keys.Height), false);
            for (int k = 0; k < KEY_WHITES; k++) if (k % 7 is not (2 or 6)) yield return (KEY_LOW + k / 7 * 12 + White[k % 7] + 1, new Rect(_keys.Left + (k + 1) * w - w * 0.3, _keys.Top, w * 0.6, _keys.Height * 0.6), true);
        }

        int KeyAt(Point p)
        {
            int hit = -1;
            if (_keys.Contains(p)) foreach (var (midi, r, _) in KeyRects()) if (r.Contains(p)) hit = midi;     // the black ones come last
            return hit;
        }

        void PaintKeyboard(DrawingContext dc, PedalTrackerMachine m)
        {
            _keys = new Rect(PX, 600, PW, 46);
            bool ok = !Playing(m) && m.WaveName(_wave) != null;
            Text(dc, "TRY IT", BoldFace, 10, Accent, PX, 584);
            Text(dc, Playing(m) ? "Stop the song to play here." : _list >= 0 ? "Click the keys, or press Esc to play from the computer's keyboard." : $"Click, or play Z S X D C ... from C-{_octave} and Q 2 W 3 E ... from C-{_octave + 1}. Edits are heard from the next note.", UiFace, 11, PDIM, PX + 46, 583);
            foreach (var (midi, r, black) in KeyRects())
            {
                uint c = midi == _tryKey ? Bright(Accent) : black ? (ok ? 0x1D1C1Au : 0x8A857Au) : ok ? 0xFFFDF6u : PG2;
                Box(dc, c, r, black ? c : PLINE);
                if (!black && midi % 12 == 0) Text(dc, "C-" + midi / 12, MonoFace, 9, PDIM, r.Left + 2, r.Bottom - 13);
            }
            _items.Add(new Item
            {
                R = _keys,
                Drag = p0 => { Try(KeyAt(p0)); return p => { int k = KeyAt(new Point(p.X, Math.Clamp(p.Y, _keys.Top + 1, _keys.Bottom - 1))); if (k >= 0 && k != _tryKey) Try(k); }; },
                Wheel = d => { _octave = Math.Clamp(_octave + d, 1, 7); Redraw(); },
            });
        }

        void Try(int midi)
        {
            var m = M; if (m == null || midi < 0 || Playing(m) || m.WaveName(_wave) == null) return;
            _tryKey = midi; m.TryNote(_wave, midi); Redraw();
        }

        void EndTry()
        {
            _tryDown = Key.None;
            if (_tryKey < 0) return;
            _tryKey = -1; M?.TryOff(); Redraw();
        }

        // ── Moving parts ─────────────────────────────────────────────────────
        void PageHeads(DrawingContext dc, PedalTrackerMachine m)
        {
            var i = Cur;
            if (i == null) return;
            uint hot = 0xF7C948;
            if (_plot.Width > 0 && Pts(i, _env).Length >= 4)
            {
                int n = m.Playheads(_wave, _env, _heads);
                for (int k = 0; k < n; k++)
                {
                    double x = At(Math.Min(_heads[k], Pts(i, _env)[^2]), 0).X;
                    if (x <= _plot.Right) dc.DrawLine(P(hot, 1), new Point(x, _plot.Top), new Point(x, _plot.Bottom));
                }
            }
            for (int w = 0; w < 2; w++)
            {
                if (_listRect[w].Width <= 0) continue;
                int n = m.Playheads(_wave, 3 + w, _heads);
                if (n == 0) continue;
                var s = SynthList.Parse(w == 0 ? i.VolList : i.WaveList, w);
                for (int k = 0; k < n; k++)
                {
                    int row = s.FindLastIndex(q => q.At <= _heads[k]) - _listTop[w];
                    if (row >= 0 && row < (int)LIST_ROWS) Box(dc, hot, new Rect(_listRect[w].Left, _listRect[w].Top + 2 + row * LIST_ROW, 3, LIST_ROW));
                }
            }
        }

        // From the panel's timer.
        void PageTick(PedalTrackerMachine m)
        {
            if (_tryKey >= 0 && Playing(m)) EndTry();
            bool waves = FindWaves(false);
            if (waves || !ReferenceEquals(_seen, m.InstrumentsNow)) { _seen = m.InstrumentsNow; if (!waves) FindWaves(true); _face = null; InvalidateVisual(); }
            int h = 17;
            unchecked
            {
                for (int w = 0; w < 5; w++)
                {
                    if (w < 3 ? w != _env : _listRect[w - 3].Width <= 0) continue;
                    int n = m.Playheads(_wave, w, _heads);
                    for (int k = 0; k < n; k++) h = h * 31 + _heads[k] + 1;
                    h = h * 31 + n;
                }
                h = h * 2 + (Playing(m) ? 1 : 0);
            }
            if (h == _headStamp) return;
            if (((h ^ _headStamp) & 1) != 0) _face = null;
            _headStamp = h; InvalidateVisual();
        }

        // ── Pieces ───────────────────────────────────────────────────────────
        void Add(Rect r, Action click) => _items.Add(new Item { R = r, Click = click });

        void Button(DrawingContext dc, Rect r, string s, bool ok, Action a, bool dark = false)
        {
            Box(dc, dark ? 0x2A2926 : ok ? PG2 : PG, r, dark ? 0x55514A : PLINE);
            Centre(dc, s, BoldFace, 10.5, dark ? PAPER : ok ? PINK : 0xA39C8C, r);
            if (ok) Add(r, a);
        }

        void Toggle_(DrawingContext dc, Rect r, string s, bool on, bool ok, Action a)
        {
            Box(dc, on && ok ? Accent : PG2, r, on && ok ? Accent : PLINE);
            Centre(dc, s, BoldFace, 10.5, on && ok ? 0xFFFFFF : ok ? PINK : 0xA39C8C, r);
            if (ok) Add(r, a);
        }

        // A value with a bar under it: drag it sideways, turn the wheel, double-click for the usual value.  curve above 1 gives small values more room.
        void Slide(DrawingContext dc, Rect r, string label, int v, int min, int max, int def, string say, Action<XmInstrument, int> set, double curve = 1, bool ok = true)
        {
            double Norm(int q) => Math.Pow(Math.Clamp((q - min) / (double)Math.Max(1, max - min), 0, 1), 1 / curve);
            uint ink = ok ? PINK : 0xA39C8C;
            Text(dc, label, BoldFace, 10, ok ? PDIM : 0xA39C8C, r.Left, r.Top);
            RightText(dc, say, BoldFace, 11.5, ink, r.Right, r.Top - 1.5);
            var b = new Rect(r.Left, r.Top + 17, r.Width, 9);
            Box(dc, PG2, b, PLINE);
            if (!ok) return;
            double n = Norm(v);
            Box(dc, Accent, new Rect(b.Left, b.Top, b.Width * n, b.Height));
            Box(dc, PINK, new Rect(b.Left + (b.Width - 4) * n, b.Top - 2, 4, b.Height + 4));
            _items.Add(new Item
            {
                R = new Rect(r.Left, r.Top - 2, r.Width, 32),
                Reset = () => Change(c => set(c, def)),
                Wheel = d => Change(c => set(c, Math.Clamp(v + d * (max - min <= 300 || Shift ? 1 : Math.Max(1, v / 16)), min, max))),
                Drag = p0 => { double from = Norm(v); int last = v; return p =>
                {
                    double q = Math.Clamp(from + (p.X - p0.X) / (Shift ? 8 : 1) / r.Width, 0, 1);
                    int x = min + (int)Math.Round(Math.Pow(q, curve) * (max - min));
                    if (x != last) { last = x; DragChange(c => set(c, x)); }
                }; },
            });
        }

        static bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        // One of a few: a click steps to the next, a right-click lists them.
        void Choose(DrawingContext dc, Rect r, string label, int v, string[] options, Action<XmInstrument, int> set, bool ok = true, string other = null)
        {
            Text(dc, label, BoldFace, 10, ok ? PDIM : 0xA39C8C, r.Left, r.Top);
            string s = v >= 0 && v < options.Length ? options[v] : other ?? "";
            RightText(dc, s, BoldFace, 11.5, ok ? PINK : 0xA39C8C, r.Right, r.Top - 1.5);
            double w = r.Width / options.Length;
            for (int k = 0; k < options.Length; k++)
            {
                var b = new Rect(r.Left + k * w, r.Top + 17, w - 2, 9);
                Box(dc, ok && k == v ? Accent : PG2, b, ok && k == v ? Accent : PLINE);
            }
            if (!ok) return;
            _items.Add(new Item
            {
                R = new Rect(r.Left, r.Top - 2, r.Width, 16), Click = () => Change(c => set(c, (v + 1) % options.Length)),
                Menu = Pop, Wheel = d => { int x = Math.Clamp(v - d, 0, options.Length - 1); if (x != v) Change(c => set(c, x)); },
            });
            for (int k = 0; k < options.Length; k++)
            {
                int x = k;
                _items.Add(new Item { R = new Rect(r.Left + k * w, r.Top + 14, w, 16), Click = () => Change(c => set(c, x)), Menu = Pop, Wheel = _items[^1].Wheel });
            }
            void Pop() => ShowMenu(options.Select((o, k) => (o, k, k == v)).ToList(), x => Change(c => set(c, x)));
        }

        // ── Mouse ────────────────────────────────────────────────────────────
        Item ItemAt(Point p) { for (int k = _items.Count - 1; k >= 0; k--) if (_items[k].R.Contains(p)) return _items[k]; return null; }

        int PointAt(Point p)
        {
            var i = Cur; if (i == null || _plot.Width <= 0) return -1;
            var e = Pts(i, _env); int best = -1; double d = 11 * 11;
            for (int k = 0; k < e.Length / 2; k++) { var q = At(e[k * 2], e[k * 2 + 1]); double z = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y); if (z < d) { d = z; best = k; } }
            return best;
        }

        bool InPlot(Point p) => _plot.Width > 0 && p.X >= _plot.Left - 12 && p.X <= _plot.Right + 12 && p.Y >= _plot.Top - 6 && p.Y <= _plot.Bottom + 6;

        void PageDown(Point p, int clicks)
        {
            _dragNew = true;
            var it = ItemAt(p);
            if (_list >= 0 && !_listRect[_list].Contains(p) && it?.Click == null) { _list = -1; Redraw(); }
            if (it != null)
            {
                if (clicks == 2 && it.Reset != null) { it.Reset(); return; }
                if (it.Drag != null) { _pageDrag = it.Drag(p); CaptureMouse(); }
                else it.Click?.Invoke();
                return;
            }
            if (!InPlot(p)) return;
            int at = PointAt(p);
            if (at < 0 && clicks == 2 && Pts(Cur, _env).Length > 0)
            {
                int tick = TickAt(p.X), val = ValAt(p.Y);
                var c = Cur.Clean();
                if (AddPoint(c, _env, tick, val) is int q && q > 0) { at = q; Change(z => AddPoint(z, _env, tick, val)); _dragNew = false; }
            }
            _point = at; Redraw();
            if (at < 0) return;
            _pageDrag = DragPoint(at); CaptureMouse();
        }

        Action<Point> DragPoint(int at) => p => MovePoint(at, TickAt(p.X), ValAt(p.Y), true);

        void MovePoint(int at, int tick, int val, bool drag)
        {
            var i = Cur; if (i == null) return;
            var e = Pts(i, _env); int n = e.Length / 2;
            if (at < 0 || at >= n) return;
            tick = at == 0 ? 0 : Math.Clamp(tick, e[at * 2 - 2] + 1, at + 1 < n ? Math.Max(e[at * 2 - 2] + 1, e[at * 2 + 2] - 1) : 9999);
            val = Math.Clamp(val, 0, 64);
            if (e[at * 2] == tick && e[at * 2 + 1] == val) return;
            void F(XmInstrument c) { var q = Pts(c, _env); q[at * 2] = tick; q[at * 2 + 1] = val; }
            if (drag) DragChange(F); else Change(F);
        }

        // The whole envelope longer or shorter.
        void Stretch(int d)
        {
            Change(c =>
            {
                var q = Pts(c, _env);
                for (int k = 1; k < q.Length / 2; k++)
                {
                    int t = (int)Math.Round(q[k * 2] * (d > 0 ? 1.1 : 1 / 1.1));
                    if (d > 0 && t == q[k * 2]) t++;
                    q[k * 2] = Math.Clamp(t, q[k * 2 - 2] + 1, 9999);
                }
            });
        }

        void PageWheel(Point p, int d)
        {
            if (p.X < RAIL_W) { _railTop = Math.Clamp(_railTop - d * 3, 0, Math.Max(0, _waves.Count - RailRowsShown)); Redraw(); return; }
            var it = ItemAt(p);
            if (it != null) it.Wheel?.Invoke(d);
            else if (InPlot(p) && Cur != null && Pts(Cur, _env).Length > 2) Stretch(d);
        }

        void PageRight(Point p)
        {
            var it = ItemAt(p);
            if (it?.Menu != null) { it.Menu(); return; }
            int at = it == null && InPlot(p) ? PointAt(p) : -1;
            if (at > 0) { _point = -1; Change(c => RemovePoint(c, _env, at)); }
        }

        void EndPageDrag()
        {
            if (_pageDrag == null) return;
            _pageDrag = null;
            if (_tryKey >= 0 && _tryDown == Key.None) EndTry();
            Redraw();
        }

        // ── Keyboard ─────────────────────────────────────────────────────────
        static readonly Key[] Piano =
        {
            Key.Z, Key.S, Key.X, Key.D, Key.C, Key.V, Key.G, Key.B, Key.H, Key.N, Key.J, Key.M,
            Key.Q, Key.D2, Key.W, Key.D3, Key.E, Key.R, Key.D5, Key.T, Key.D6, Key.Y, Key.D7, Key.U, Key.I, Key.D9, Key.O, Key.D0, Key.P,
        };

        static int HexOf(Key k) => k >= Key.D0 && k <= Key.D9 ? k - Key.D0 : k >= Key.NumPad0 && k <= Key.NumPad9 ? k - Key.NumPad0 : k >= Key.A && k <= Key.F ? k - Key.A + 10 : -1;

        // True: the key was for the page.
        bool PageKey(Key k, ModifierKeys mods, bool repeat)
        {
            var m = M; if (m == null) return false;
            if ((mods & ModifierKeys.Alt) != 0) return false;
            if ((mods & ModifierKeys.Control) != 0)
            {
                if (k == Key.Z) { m.Undo(); Fresh(); }
                else if (k == Key.Y) { m.Redo(); Fresh(); }
                else if (k == Key.C) Copy();
                else if (k == Key.V) { if (InstrumentKit.KindOfMode(m.ModeParam) >= 0) Paste(); }
                else return false;
                return true;
            }
            if (_list >= 0 && Cur != null && Cur.Synth)
            {
                int n = Steps().Count;
                switch (k)
                {
                    case Key.Up:     _line = Math.Max(0, _line - 1); _half = false; Redraw(); return true;
                    case Key.Down:   _line = Math.Min(n, _line + 1); _half = false; Redraw(); return true;
                    case Key.Left:   _list = 0; _half = false; Redraw(); return true;
                    case Key.Right:  _list = 1; _half = false; Redraw(); return true;
                    case Key.Insert: InsertLine(); return true;
                    case Key.Delete: DeleteLine(); return true;
                    case Key.Enter:  CommandMenu(); return true;
                    case Key.Escape: _list = -1; Redraw(); return true;
                }
                int h = HexOf(k);
                if (h >= 0) TypeHex(h);
                return h >= 0;
            }
            if (_point >= 0 && _plot.Width > 0 && Cur != null && _point * 2 < Pts(Cur, _env).Length)
            {
                var e = Pts(Cur, _env); int t = e[_point * 2], v = e[_point * 2 + 1], s = Shift ? 8 : 1;
                switch (k)
                {
                    case Key.Left:   MovePoint(_point, t - s, v, false); return true;
                    case Key.Right:  MovePoint(_point, t + s, v, false); return true;
                    case Key.Up:     MovePoint(_point, t, v + s, false); return true;
                    case Key.Down:   MovePoint(_point, t, v - s, false); return true;
                    case Key.Delete: { int at = _point; _point = -1; Change(c => RemovePoint(c, _env, at)); return true; }
                }
            }
            if (k == Key.Up || k == Key.Down)
            {
                int at = _waves.FindIndex(w => w.slot == _wave) + (k == Key.Up ? -1 : 1);
                if (at >= 0 && at < _waves.Count) PickWave(_waves[at].slot);
                return true;
            }
            int key = Array.IndexOf(Piano, k);
            if (key < 0 || mods != ModifierKeys.None) return false;
            if (!repeat) { Try(Math.Min(119, _octave * 12 + key)); _tryDown = k; }
            return true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_insPage && PageKey(e.Key, Keyboard.Modifiers, e.IsRepeat)) e.Handled = true;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (_tryDown != Key.None && e.Key == _tryDown) { EndTry(); e.Handled = true; }
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            if (_tryDown != Key.None) EndTry();
        }
    }
}

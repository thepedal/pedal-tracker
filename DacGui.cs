// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - the sampler panel.
//
// A windowed GUI (double-click the machine).  ReBuzz's windowed path casts
// the GUI to UserControl (Core notes 44), so the factory returns a thin
// UserControl host whose Content is the painted panel (a FrameworkElement,
// so its OnRender output is not covered by a UserControl template - Core
// notes 26.7).
//
// Layout: a title row with the tracker mode, the machine list on the left (laid
// out like a tracker pattern), and the face of the selected machine, which has
// its own theme (Themes.cs) and one of seven kits of controls (PanelKits.cs).
//
// Every control writes through IParameter.SetValue, so changes are saved
// with the song, can be recorded as automation, and show up in the normal
// parameter window too.  The instrument page (InstrumentPage.cs) is a second
// face for the same panel; what it edits is no parameter.  The refresh timer follows window visibility,
// because closing the window only hides it (Core notes 44).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BuzzGUI.Interfaces;

namespace WDE.PedalTracker
{
    [MachineGUIFactoryDecl(PreferWindowedGUI = true, IsGUIResizable = false)]
    public class PedalTrackerGuiFactory : IMachineGUIFactory
    {
        public IMachineGUI CreateGUI(IMachineGUIHost host) => new PedalTrackerGuiHost();
    }

    public class PedalTrackerGuiHost : UserControl, IMachineGUI
    {
        readonly DacPanel _panel = new DacPanel();
        public PedalTrackerGuiHost() { Content = _panel; }
        public IMachine Machine { get => _panel.Machine; set => _panel.Machine = value; }
    }

    internal sealed partial class DacPanel : FrameworkElement
    {
        const double W = 980, H = 660;

        static readonly int[] CommonRates =
            { 4000, 5512, 8000, 10000, 11025, 16000, 22050, 26040, 27778, 31250, 32000, 40000, 44100, 48000 };

        enum Group { Always, Model, Custom, Clean }

        // ── Machine binding ──────────────────────────────────────────────────
        IMachine _iMachine;
        PedalTrackerMachine _m;
        public IMachine Machine
        {
            get => _iMachine;
            set { _iMachine = value; _m = value?.ManagedMachine as PedalTrackerMachine; _params = null; _face = null; InvalidateVisual(); }
        }
        PedalTrackerMachine M => _m ??= _iMachine?.ManagedMachine as PedalTrackerMachine;

        Dictionary<string, IParameter> _params;

        IParameter Param(string name)
        {
            if (_params == null || _params.Count == 0)
            {
                var map = new Dictionary<string, IParameter>();
                try
                {
                    var groups = _iMachine?.ParameterGroups;
                    if (groups != null && groups.Count > 1)
                        foreach (var p in groups[1].Parameters)
                            if (p?.Name != null) map[p.Name] = p;
                }
                catch { }
                _params = map;
            }
            return _params.TryGetValue(name, out var r) ? r : null;
        }

        void SetParam(string name, int value)
        {
            var p = Param(name);
            if (p == null) return;
            value = Math.Clamp(value, p.MinValue, p.MaxValue);
            try { if (p.GetValue(0) != value) p.SetValue(0, value); } catch { }
            _face = null; _preview = null;
            InvalidateVisual();
        }

        // ── Controls ─────────────────────────────────────────────────────────
        abstract class Control
        {
            public string Label, ParamName;
            public Rect Bounds;                         // set by the kit (Arrange)
            public bool Shown;
            public Group Group;
            public Func<PedalTrackerMachine, int> Get;
        }

        sealed class Knob : Control
        {
            public int Min, Max, Def;
            public Func<int, string> Format;
            public bool LogScale;                       // Custom sample rate
            public bool ModelRate;                      // the model's Rate (list or range)
            public double ToNorm(int v)
            {
                if (LogScale) return Math.Log((double)v / Min) / Math.Log((double)Max / Min);
                return (double)(v - Min) / (Max - Min);
            }
            public int FromNorm(double n)
            {
                n = Math.Clamp(n, 0.0, 1.0);
                if (LogScale)
                {
                    double v = Min * Math.Pow((double)Max / Min, n);
                    return (int)(Math.Round(v / 10.0) * 10.0);
                }
                return (int)Math.Round(Min + n * (Max - Min));
            }
        }

        sealed class Toggle : Control { }

        sealed class Selector : Control
        {
            public string[] Options;                    // null = the model's variants
        }

        readonly List<Control> _controls = new List<Control>();
        Rect _emuButton, _scopeRect;

        // Drag state
        Knob   _drag;
        double _dragStart, _dragStartNorm;

        DispatcherTimer _timer;
        int _lastStamp = int.MinValue;
        float _meterL, _meterR;

        public DacPanel()
        {
            Width = W; Height = H;
            SnapsToDevicePixels = true;
            UseLayoutRounding   = true;
            Focusable           = true;
            FocusVisualStyle    = null;         // no dotted frame after a key press
            BuildLayout();

            Loaded            += (s, e) => UpdateTimer();
            Unloaded          += (s, e) => StopTimer();
            IsVisibleChanged  += (s, e) => UpdateTimer();
        }

        void UpdateTimer()
        {
            if (IsVisible && IsLoaded)
            {
                if (_timer == null)
                {
                    _timer = new DispatcherTimer(DispatcherPriority.Render)
                    {
                        Interval = TimeSpan.FromMilliseconds(33),
                    };
                    _timer.Tick += (s, e) => OnTick();
                }
                _timer.Start();
            }
            else StopTimer();
        }

        void StopTimer() { _timer?.Stop(); EndTry(); }

        void OnTick()
        {
            var m = M;
            if (m == null) return;
            int stamp = Stamp(m);
            float ml = m.MeterL, mr = m.MeterR;
            bool meterMoved = Math.Abs(ml - _meterL) > 0.002f || Math.Abs(mr - _meterR) > 0.002f;
            _meterL = ml; _meterR = mr;
            if (_insPage) { meterMoved = false; PageTick(m); }
            if (stamp != _lastStamp || meterMoved)
            {
                if (stamp != _lastStamp) { _preview = null; _face = null; }
                _lastStamp = stamp;
                InvalidateVisual();
            }
        }

        int Stamp(PedalTrackerMachine m)
        {
            unchecked
            {
                int h = 17;
                foreach (var c in _controls) h = h * 31 + c.Get(m);
                h = h * 31 + (m.EmulationParam ? 1 : 0);
                h = h * 31 + m.ModelParam;
                h = h * 31 + m.Tracks;
                h = h * 31 + m.AdcPending;
                h = h * 31 + m.InterpParam;
                return h;
            }
        }

        // ── Controls: what they are.  Where they go is up to the kit. ─────────
        void BuildLayout()
        {
            _emuButton = new Rect(846, 9, 122, 26);
            AddSelector(Group.Always, "MODE", "Mode", m => m.ModeParam, PedalTrackerMachine.ModeNames).Bounds = new Rect(392, 9, 152, 26);
            AddSelector(Group.Always, "RETRIG", "Retrigger", m => m.RetriggerParam, new[] { "Soft", "Instant" }).Bounds = new Rect(616, 9, 92, 26);

            AddSelector(Group.Clean, "INTERPOLATION", "Interpolation", m => m.InterpParam, Interpolation.InterpNames);

            var G = Group.Model;
            Func<int, string> pct = v => v + " %", hz = v => v == SamplerModel.RATE_AS_WAVE ? "as the wave"
                : v >= 10000 ? (v / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " kHz" : v.ToString(CultureInfo.InvariantCulture) + " Hz";
            AddKnob(G, "RATE", "Rate", m => m.CurrentModel.SnapRate(m.RateParam), 0, 52100, 0, hz).ModelRate = true;
            AddKnob(G, "TONE", "Tone", m => m.ToneParam, 0, 200, 100,
                    v => v == 100 ? "machine" : ((v - 100) / 50.0).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + " oct");
            AddKnob(G, "RESO", "Reso", m => m.ResoParam, 0, 100, 0, pct);
            AddKnob(G, "GRIT", "Grit", m => m.GritParam, 0, 100, 0, pct);
            AddKnob(G, "AGE", "Age", m => m.AgeParam, 0, 100, 0, pct);
            AddKnob(G, "DRY/WET", "Dry/Wet", m => m.DryWetParam, 0, 100, 100, pct);
            AddKnob(G, "LEVEL", "DAC Level", m => m.DacLevelParam, 0, 96, 48, Db);
            AddSelector(G, "VARIANT", "Variant", m => m.VariantParam, null);
            AddToggle(G, "STEREO", "Stereo", m => m.StereoParam ? 1 : 0);

            // In signal order; Blueprint() puts them in its five boxes.
            G = Group.Custom;
            AddKnob(G, "ADC GAIN", "ADC Gain", m => m.AdcGainParam, 0, 96, 48, Db);
            AddSelector(G, "INPUT FILTER", "ADC Filter", m => m.AdcFilterParam, AdcProcessor.FilterNames);
            AddToggle(G, "EMPHASIS", "Emphasis", m => m.EmphasisParam ? 1 : 0);
            AddToggle(G, "MONO", "Mono", m => m.MonoParam ? 1 : 0);
            AddKnob(G, "SAMPLE RATE", "Sample Rate", m => m.SampleRateParam, 2000, 50000, 26040, hz).LogScale = true;
            AddKnob(G, "BITS", "Bits", m => m.BitsParam, 1, 24, 12, v => v + " bit");
            AddSelector(G, "QUANTIZER", "Quantizer", m => m.QuantizerParam, AdcProcessor.QuantizerNames);
            AddToggle(G, "DITHER", "Dither", m => m.DitherParam ? 1 : 0);
            AddSelector(G, "CLOCK", "Clock", m => m.ClockParam, new[] { "Variable", "Fixed Drop", "Fixed Linear", "Fixed Hermite" });
            AddKnob(G, "JITTER", "Jitter", m => m.JitterParam, 0, 100, 0, pct);
            AddKnob(G, "DAC NOISE", "DAC Noise", m => m.NoiseParam, 0, 100, 0,
                    v => v == 0 ? "off" : PedalTrackerMachine.NoiseDb(v).ToString("0", CultureInfo.InvariantCulture) + " dB");
            AddSelector(G, "SLOPE", "Recon Filter", m => m.ReconFilterParam, new[] { "Off", "6 dB", "12 dB", "24 dB" });
            AddKnob(G, "CUTOFF", "Cutoff", m => m.CutoffParam, 10, 150, 90, pct);
            AddKnob(G, "RESONANCE", "Resonance", m => m.ResonanceParam, 0, 100, 0, pct);
            AddToggle(G, "TRACK PITCH", "Track", m => m.TrackParam ? 1 : 0);
            AddKnob(G, "DRIVE", "Drive", m => m.DriveParam, 0, 100, 0, pct);
            AddKnob(G, "LEVEL", "DAC Level", m => m.DacLevelParam, 0, 96, 48, Db);
            AddKnob(G, "DRY/WET", "Dry/Wet", m => m.DryWetParam, 0, 100, 100, pct);
        }

        static string Db(int v) => ((v - 48) * 0.5).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " dB";

        Knob AddKnob(Group g, string label, string param, Func<PedalTrackerMachine, int> get, int min, int max, int def, Func<int, string> fmt)
        {
            var k = new Knob { Group = g, Label = label, ParamName = param, Get = get, Min = min, Max = max, Def = def, Format = fmt };
            _controls.Add(k);
            return k;
        }

        void AddToggle(Group g, string label, string param, Func<PedalTrackerMachine, int> get)
            => _controls.Add(new Toggle { Group = g, Label = label, ParamName = param, Get = get });

        Selector AddSelector(Group g, string label, string param, Func<PedalTrackerMachine, int> get, string[] options)
        {
            var s = new Selector { Group = g, Label = label, ParamName = param, Get = get, Options = options };
            _controls.Add(s);
            return s;
        }

        protected override Size MeasureOverride(Size availableSize) => new Size(W, H);
        protected override Size ArrangeOverride(Size finalSize) => new Size(W, H);

        // ── Model-rate helpers (list or continuous range) ────────────────────
        static double RateNorm(SamplerModel md, int rate)
        {
            if (md.Rates != null)
            {
                int[] sorted = SortedRates(md);
                if (sorted.Length < 2) return 1.0;
                int i = Array.IndexOf(sorted, md.SnapRate(rate));
                return i < 0 ? 0.0 : (double)i / (sorted.Length - 1);
            }
            return Math.Log((double)rate / md.RateMin) / Math.Log((double)md.RateMax / md.RateMin);
        }

        static int RateFromNorm(SamplerModel md, double n)
        {
            n = Math.Clamp(n, 0.0, 1.0);
            if (md.Rates != null)
            {
                int[] sorted = SortedRates(md);
                return sorted[(int)Math.Round(n * (sorted.Length - 1))];
            }
            double v = md.RateMin * Math.Pow((double)md.RateMax / md.RateMin, n);
            return (int)(Math.Round(v / 10.0) * 10.0);
        }

        static int[] SortedRates(SamplerModel md)
        {
            var a = (int[])md.Rates.Clone();
            if (md.Amiga) { Array.Resize(ref a, a.Length + 1); a[a.Length - 1] = SamplerModel.RATE_AS_WAVE; }
            Array.Sort(a);
            return a;
        }

        static List<int> RateChoices(SamplerModel md)
        {
            var list = new List<int>();
            if (md.Rates != null) list.AddRange(SortedRates(md));
            else
            {
                list.Add(md.RateMin);
                foreach (int r in CommonRates) if (r > md.RateMin && r < md.RateMax) list.Add(r);
                list.Add(md.RateMax);
            }
            return list;
        }

        // ── Scope: a 1 kHz test tone through the current machine ────────────
        //
        // Simulated on the UI thread at 384 kHz at the root pitch: the tone is
        // recorded at the machine rate through the same quantiser the ADC uses,
        // played out at the machine's clock (held, or read by its interpolator
        // on a fixed clock), then through its reconstruction and voice filters.
        // Three traces: input, what the DAC holds, and what comes out.
        Point[] _preview, _previewStair, _previewSine;

        static void Poly(DrawingContext dc, Pen pen, Point[] pts)
        {
            if (pts == null || pts.Length < 2) return;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(pts[0], false, false);
                ctx.PolyLineTo(pts, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }

        void BuildPreview(PedalTrackerMachine m, Rect r)
        {
            const double fsim = 384000.0, f0 = 1000.0, show = 0.0025, warm = 0.004;
            int nShow = (int)(fsim * show), nWarm = (int)(fsim * warm);
            var s = m.CurrentAdc ?? new AdcSettings(26040, 12, 0, false, 1, 0f, false, false);
            var b = m.DescribeBlock();
            if (m.PerTrack) Models.ApplyTrack(ref b, m.ModelParam, m.VariantParam, 0, m.ToneParam, m.ResoParam);
            bool emu = m.EmulationParam;
            double dev = s.SampleRate;
            double outClock = b.Clock == 0 ? dev : b.FixedClock;
            double gain = Math.Pow(10.0, s.GainDb / 20.0) * b.Level;
            int bits = Math.Clamp(s.Bits, 1, 24);
            double q = Math.Pow(2.0, bits - 1);
            uint rng = 12345u;

            var recon = new FilterUnit();
            var voice = new FilterUnit();
            if (b.ReconType > 0)
            {
                double basis = b.Clock == 0 ? dev : b.FixedClock;
                recon.Configure(b.ReconType, Math.Min(b.ReconCutoff * 0.5 * basis, 0.45 * 48000), b.ReconRes, fsim);
            }
            else recon.Configure(FilterUnit.OFF, 1000, 0, fsim);
            if (b.VoiceType > 0) voice.Configure(b.VoiceType, Math.Min(b.VoiceFc, 0.45 * 48000), b.VoiceRes, fsim);
            else voice.Configure(FilterUnit.OFF, 1000, 0, fsim);

            double amp = 0.8;
            double Dv(long k)
            {
                double ts = k / dev;
                double xs = gain * amp * Math.Sin(2 * Math.PI * f0 * ts);
                if (s.SoftClip) xs = xs > 1.5 ? 1.0 : xs < -1.5 ? -1.0 : xs - (4.0 / 27.0) * xs * xs * xs;
                xs = Math.Clamp(xs, -1.0, 1.0);
                double dith = s.Dither ? (Rand(ref rng) - Rand(ref rng)) / q : 0.0;
                return AdcProcessor.Quantise(xs, q, bits, s.Quantizer, dith, s.Mu);
            }

            var outPts = new Point[nShow];
            var stair  = new Point[nShow];
            var sine   = new Point[nShow];
            double held = 0.0;
            long lastTick = long.MinValue;
            double midY = r.Top + r.Height / 2, scaleY = r.Height * 0.42;

            for (int i = -nWarm; i < nShow; i++)
            {
                double t = i / fsim;
                double x = amp * Math.Sin(2 * Math.PI * f0 * t);
                double y;
                if (emu)
                {
                    long tick = (long)Math.Floor(t * outClock);
                    if (tick != lastTick)
                    {
                        lastTick = tick;
                        if (b.Clock == 0) held = Dv(tick);
                        else
                        {
                            double pos = tick / outClock * dev;
                            long k0 = (long)Math.Floor(pos);
                            double fr = pos - k0;
                            if (b.Clock == 1) held = Dv(k0);
                            else if (b.Clock == 2) held = Dv(k0) + (Dv(k0 + 1) - Dv(k0)) * fr;
                            else
                            {
                                double p0 = Dv(k0 - 1), p1 = Dv(k0), p2 = Dv(k0 + 1), p3 = Dv(k0 + 2);
                                held = p1 + 0.5 * fr * (p2 - p0 + fr * (2 * p0 - 5 * p1 + 4 * p2 - p3 + fr * (3 * (p1 - p2) + p3 - p0)));
                            }
                        }
                    }
                    float fy = (float)held;
                    fy = recon.Process(fy, 0);
                    fy = voice.Process(fy, 0);
                    y = fy;
                }
                else y = x;

                if (i >= 0)
                {
                    double px = r.Left + r.Width * i / (double)(nShow - 1);
                    outPts[i] = new Point(px, midY - y * scaleY);
                    stair[i]  = new Point(px, midY - held * scaleY);
                    sine[i]   = new Point(px, midY - x * scaleY);
                }
            }
            _preview = Decimate(outPts, r.Width);
            _previewStair = stair;
            _previewSine = Decimate(sine, r.Width);
        }

        static Point[] Decimate(Point[] pts, double width)
        {
            int target = (int)(width * 2);
            if (pts.Length <= target) return pts;
            var o = new Point[target];
            for (int i = 0; i < target; i++) o[i] = pts[(int)((long)i * (pts.Length - 1) / (target - 1))];
            return o;
        }

        static double Rand(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return (s >> 8) * (1.0 / 16777216.0);
        }

        // ── Models ───────────────────────────────────────────────────────────
        void SelectModel(int idx)
        {
            int n = Models.All.Length;
            idx = ((idx % n) + n) % n;
            SetParam("Model", idx);
            SetParam("Rate", 0);            // the new machine's own default rate
            SetParam("Variant", 0);
            _preview = null;
        }

        // ── Mouse ────────────────────────────────────────────────────────────
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var m = M; if (m == null) return;
            var pt = e.GetPosition(this);
            Focus();

            if (_emuButton.Contains(pt)) { SetParam("Emulation", m.EmulationParam ? 0 : 1); e.Handled = true; return; }
            if (_insButton.Contains(pt)) { OpenPage(!_insPage); e.Handled = true; return; }
            if (_insPage && pt.Y >= TOP) { PageDown(pt, e.ClickCount); e.Handled = true; return; }
            int row = RailHit(pt);
            if (row >= 0)
            {
                // A machine in the list also turns the emulation on.
                if (row != m.ModelParam) SelectModel(row);
                SetParam("Emulation", 1);
            }
            else if (row == RAIL_CLEAN) SetParam("Emulation", 0);
            if (pt.X < RAIL_W) { e.Handled = true; return; }

            var c = HitTest(pt, m);
            switch (c)
            {
                case Knob k:
                    if (e.ClickCount == 2) { SetParam(k.ParamName, k.Def); _drag = null; }
                    else
                    {
                        _drag = k;
                        _dragStart = pt.X - pt.Y;
                        _dragStartNorm = k.ModelRate ? RateNorm(m.CurrentModel, k.Get(m)) : k.ToNorm(k.Get(m));
                        CaptureMouse();
                    }
                    e.Handled = true;
                    break;
                case Toggle t:
                    SetParam(t.ParamName, t.Get(m) != 0 ? 0 : 1);
                    e.Handled = true;
                    break;
                case Selector s:
                {
                    var opts = OptionsOf(s, m);
                    // Interpolation is shown as a row of boxes: pick the one clicked.
                    if (s.Group == Group.Clean) SetParam(s.ParamName, (int)((pt.X - s.Bounds.Left) / s.Bounds.Width * opts.Length));
                    else if (opts.Length > 0) SetParam(s.ParamName, (s.Get(m) + 1) % opts.Length);
                    e.Handled = true;
                    break;
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var m = M;
            if (_pageDrag != null && m != null && e.LeftButton == MouseButtonState.Pressed) { _pageDrag(e.GetPosition(this)); return; }
            if (_drag == null || m == null || e.LeftButton != MouseButtonState.Pressed) return;
            var pt = e.GetPosition(this);
            double range = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1600.0 : 200.0;
            double n = _dragStartNorm + (pt.X - pt.Y - _dragStart) / range;
            SetParam(_drag.ParamName, _drag.ModelRate ? RateFromNorm(m.CurrentModel, n) : _drag.FromNorm(n));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_pageDrag != null) { EndPageDrag(); ReleaseMouseCapture(); e.Handled = true; }
            if (_drag != null) { _drag = null; ReleaseMouseCapture(); e.Handled = true; }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _drag = null; EndPageDrag();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            var m = M; if (m == null) return;
            var pt = e.GetPosition(this);
            int dirn = e.Delta > 0 ? 1 : -1;
            if (_insPage) { if (_pageDrag == null) PageWheel(pt, dirn); e.Handled = true; return; }
            if (pt.X < RAIL_W && pt.Y > TOP) { SelectModel(m.ModelParam - dirn); e.Handled = true; return; }
            if (HitTest(pt, m) is Knob k)
            {
                int cur = k.Get(m);
                if (k.ModelRate)
                {
                    var list = RateChoices(m.CurrentModel);
                    int i = list.IndexOf(cur);
                    if (i < 0) { i = 0; while (i < list.Count - 1 && list[i] < cur) i++; if (dirn < 0 && list[i] > cur) i--; }
                    else i += dirn;
                    SetParam(k.ParamName, list[Math.Clamp(i, 0, list.Count - 1)]);
                }
                else if (k.LogScale) SetParam(k.ParamName, NextRate(cur, dirn));
                else
                {
                    int step = Math.Max(1, (k.Max - k.Min) / 100);
                    if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) step = 1;
                    SetParam(k.ParamName, cur + dirn * step);
                }
                e.Handled = true;
            }
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            var m = M; if (m == null) return;
            var pt = e.GetPosition(this);
            if (_insPage && pt.Y >= TOP) { if (_pageDrag == null) PageRight(pt); e.Handled = true; return; }
            switch (HitTest(pt, m))
            {
                case Selector s:
                {
                    var opts = OptionsOf(s, m);
                    if (opts.Length == 0) break;
                    var items = new List<(string, int, bool)>();
                    int cur = s.Get(m);
                    for (int i = 0; i < opts.Length; i++) items.Add((opts[i], i, i == cur));
                    ShowMenu(items, v => SetParam(s.ParamName, v));
                    e.Handled = true;
                    break;
                }
                case Knob k when k.ModelRate || k.LogScale:
                {
                    var items = new List<(string, int, bool)>();
                    int cur = k.Get(m);
                    var list = k.ModelRate ? RateChoices(m.CurrentModel) : new List<int>(CommonRates);
                    foreach (int r in list) items.Add((r == SamplerModel.RATE_AS_WAVE ? "As the wave" : r.ToString("N0", CultureInfo.InvariantCulture) + " Hz", r, r == cur));
                    ShowMenu(items, v => SetParam(k.ParamName, v));
                    e.Handled = true;
                    break;
                }
            }
        }

        void ShowMenu(List<(string text, int value, bool isChecked)> items, Action<int> pick)
        {
            var menu = new ContextMenu { PlacementTarget = this };
            foreach (var (text, value, isChecked) in items)
            {
                var mi = new MenuItem { Header = text, IsCheckable = true, IsChecked = isChecked };
                int v = value;
                mi.Click += (s, e) => pick(v);
                menu.Items.Add(mi);
            }
            menu.IsOpen = true;
        }

        static int NextRate(int cur, int dirn)
        {
            if (dirn > 0) { foreach (int r in CommonRates) if (r > cur) return r; return CommonRates[CommonRates.Length - 1]; }
            for (int i = CommonRates.Length - 1; i >= 0; i--) if (CommonRates[i] < cur) return CommonRates[i];
            return CommonRates[0];
        }

        Control HitTest(Point pt, PedalTrackerMachine m)
        {
            Arrange(m);
            foreach (var c in _controls)
                if (c.Shown && (!_insPage || c.Group == Group.Always) && c.Bounds.Contains(pt)) return c;
            return null;
        }
    }
}

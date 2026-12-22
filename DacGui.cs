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
// Layout: the model bar on top picks the machine.  For a machine model the
// middle shows the Character controls and a description of the machine;
// for Custom it shows the full Recording / ADC and Reconstruction / DAC
// panels.  The scope, meters and status sit at the bottom.
//
// Every control writes through IParameter.SetValue, so changes are saved
// with the song, can be recorded as automation, and show up in the normal
// parameter window too.  The refresh timer follows window visibility,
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

    internal sealed class DacPanel : FrameworkElement
    {
        const double W = 900, H = 636;
        const double CY = 68;                  // Custom panels sit this far below their v1.0 place

        // ── Palette ──────────────────────────────────────────────────────────
        static readonly Brush BgBrush     = Frozen(0x13, 0x16, 0x1A);
        static readonly Brush PanelBrush  = Frozen(0x1E, 0x22, 0x28);
        static readonly Brush InsetBrush  = Frozen(0x10, 0x13, 0x16);
        static readonly Brush KnobBrush   = Frozen(0x2B, 0x30, 0x37);
        static readonly Brush TextBrush   = Frozen(0xD8, 0xDD, 0xE3);
        static readonly Brush DimBrush    = Frozen(0x80, 0x8A, 0x96);
        static readonly Brush FaintBrush  = Frozen(0x4E, 0x56, 0x60);
        static readonly Brush Amber       = Frozen(0xE8, 0xA3, 0x3D);
        static readonly Brush Teal        = Frozen(0x3C, 0xC8, 0xC0);
        static readonly Brush ButtonOff   = Frozen(0x2A, 0x2F, 0x36);
        static readonly Brush AmberDim    = Frozen(0x5A, 0x43, 0x22);
        static readonly Brush TealDim     = Frozen(0x1E, 0x4E, 0x4B);
        static readonly Pen   BorderPen   = FrozenPen(Frozen(0x30, 0x36, 0x3E), 1);
        static readonly Pen   TrackPen    = FrozenPen(Frozen(0x3A, 0x41, 0x4A), 4, true);
        static readonly Pen   GridPen     = FrozenPen(Frozen(0x24, 0x2A, 0x31), 1);
        static readonly Pen   SinePen     = FrozenPen(Frozen(0x4A, 0x52, 0x5C), 1);
        static readonly Pen   StairPen    = FrozenPen(Frozen(0xE8, 0xA3, 0x3D), 1.2);
        static readonly Pen   OutPen      = FrozenPen(Frozen(0x3C, 0xC8, 0xC0), 2.0);
        static readonly Pen   PointerPen  = FrozenPen(Frozen(0xD8, 0xDD, 0xE3), 2.5, true);

        static readonly Typeface UiFace   = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface BoldFace = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        static readonly Typeface HeadFace = new Typeface(new FontFamily("Segoe UI Black"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);

        static readonly int[] CommonRates =
            { 4000, 5512, 8000, 10000, 11025, 16000, 22050, 26040, 27778, 31250, 32000, 40000, 44100, 48000 };

        enum Group { Always, Model, Custom }

        // ── Machine binding ──────────────────────────────────────────────────
        IMachine _iMachine;
        PedalTrackerMachine _m;
        public IMachine Machine
        {
            get => _iMachine;
            set { _iMachine = value; _m = value?.ManagedMachine as PedalTrackerMachine; _params = null; InvalidateVisual(); }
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
            InvalidateVisual();
        }

        // ── Controls ─────────────────────────────────────────────────────────
        abstract class Control
        {
            public string Label, ParamName;
            public Rect Bounds;
            public Brush Accent, AccentDim;
            public Group Group;
            public Func<PedalTrackerMachine, int> Get;
        }

        sealed class Knob : Control
        {
            public Point Centre;
            public double Radius = 26;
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
        Rect _modelPrev, _modelNext, _modelName, _emuButton, _scopeRect, _meterRect;

        // Drag state
        Knob   _drag;
        double _dragStartY, _dragStartNorm;

        DispatcherTimer _timer;
        int _lastStamp = int.MinValue;
        float _meterL, _meterR;

        public DacPanel()
        {
            Width = W; Height = H;
            SnapsToDevicePixels = true;
            UseLayoutRounding   = true;
            Focusable           = true;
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

        void StopTimer() { _timer?.Stop(); }

        void OnTick()
        {
            var m = M;
            if (m == null) return;
            int stamp = Stamp(m);
            float ml = m.MeterL, mr = m.MeterR;
            bool meterMoved = Math.Abs(ml - _meterL) > 0.002f || Math.Abs(mr - _meterR) > 0.002f;
            _meterL = ml; _meterR = mr;
            if (stamp != _lastStamp || meterMoved)
            {
                if (stamp != _lastStamp) _preview = null;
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

        bool Visible(Control c, PedalTrackerMachine m)
            => c.Group == Group.Always || (c.Group == Group.Custom) == m.IsCustom;

        // ── Layout ───────────────────────────────────────────────────────────
        void BuildLayout()
        {
            _emuButton = new Rect(760, 12, 128, 28);
            _modelPrev = new Rect(12, 52, 40, 60);
            _modelNext = new Rect(848, 52, 40, 60);
            _modelName = new Rect(52, 52, 796, 60);

            // Title row: the tracker mode (independent of the emulation)
            AddSelector(Group.Always, "MODE", "Mode", m => m.ModeParam, PedalTrackerMachine.ModeNames, new Rect(290, 12, 146, 28), Teal, TealDim);
            AddSelector(Group.Always, "RETRIG", "Retrigger", m => m.RetriggerParam, new[] { "Soft", "Instant" }, new Rect(500, 12, 90, 28), Teal, TealDim);

            // ── Model mode: Character ───────────────────────────────────────
            var G = Group.Model;
            AddKnob(G, "RATE", "Rate", m => m.CurrentModel.SnapRate(m.RateParam), 0, 52100, 0, 70, 206, Amber, AmberDim,
                    v => v == SamplerModel.RATE_AS_WAVE ? "as the wave" : v >= 10000 ? (v / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " kHz"
                                    : v.ToString(CultureInfo.InvariantCulture) + " Hz").ModelRate = true;
            AddKnob(G, "TONE", "Tone", m => m.ToneParam, 0, 200, 100, 170, 206, Amber, AmberDim,
                    v => v == 100 ? "machine" : ((v - 100) / 50.0).ToString("+0.0;-0.0", CultureInfo.InvariantCulture) + " oct");
            AddKnob(G, "RESO", "Reso", m => m.ResoParam, 0, 100, 0, 270, 206, Amber, AmberDim, v => v + " %");
            AddKnob(G, "GRIT", "Grit", m => m.GritParam, 0, 100, 0, 370, 206, Amber, AmberDim, v => v + " %");
            AddKnob(G, "AGE", "Age", m => m.AgeParam, 0, 100, 0, 470, 206, Amber, AmberDim, v => v + " %");
            AddSelector(G, "VARIANT", "Variant", m => m.VariantParam, null, new Rect(30, 322, 262, 28), Amber, AmberDim);
            AddToggle(G, "STEREO", "Stereo", m => m.StereoParam ? 1 : 0, new Rect(306, 322, 90, 28), Amber, AmberDim);
            AddKnob(G, "DRY/WET", "Dry/Wet", m => m.DryWetParam, 0, 100, 100, 440, 332, Teal, TealDim, v => v + " %");
            AddKnob(G, "LEVEL", "DAC Level", m => m.DacLevelParam, 0, 96, 48, 510, 332, Teal, TealDim, v => Db(v));

            // ── Custom mode: the v1.0 panels, moved down by CY ──────────────
            G = Group.Custom;
            AddKnob(G, "ADC GAIN",    "ADC Gain",    m => m.AdcGainParam,    0, 96, 48, 70, 140 + CY, Amber, AmberDim, v => Db(v));
            AddKnob(G, "SAMPLE RATE", "Sample Rate", m => m.SampleRateParam, 2000, 50000, 26040, 175, 140 + CY, Amber, AmberDim,
                    v => v >= 10000 ? (v / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " kHz"
                                    : v.ToString(CultureInfo.InvariantCulture) + " Hz").LogScale = true;
            AddKnob(G, "BITS",        "Bits",        m => m.BitsParam,       1, 24, 12, 280, 140 + CY, Amber, AmberDim, v => v + " bit");

            AddSelector(G, "QUANTIZER",  "Quantizer",  m => m.QuantizerParam, AdcProcessor.QuantizerNames, new Rect(30, 246 + CY, 120, 28), Amber, AmberDim);
            AddSelector(G, "ADC FILTER", "ADC Filter", m => m.AdcFilterParam, AdcProcessor.FilterNames,    new Rect(162, 246 + CY, 120, 28), Amber, AmberDim);
            AddToggle(G, "DITHER",   "Dither",   m => m.DitherParam   ? 1 : 0, new Rect(330, 96 + CY,  100, 28), Amber, AmberDim);
            AddToggle(G, "EMPHASIS", "Emphasis", m => m.EmphasisParam ? 1 : 0, new Rect(330, 136 + CY, 100, 28), Amber, AmberDim);
            AddToggle(G, "MONO",     "Mono",     m => m.MonoParam     ? 1 : 0, new Rect(330, 176 + CY, 100, 28), Amber, AmberDim);

            AddSelector(G, "CLOCK",  "Clock",        m => m.ClockParam,       new[] { "Variable", "Fixed Drop", "Fixed Linear", "Fixed Hermite" }, new Rect(472, 108 + CY, 124, 28), Teal, TealDim);
            AddSelector(G, "FILTER", "Recon Filter", m => m.ReconFilterParam, new[] { "Off", "6 dB", "12 dB", "24 dB" },          new Rect(472, 160 + CY, 124, 28), Teal, TealDim);
            AddToggle(G, "TRACK",    "Track",        m => m.TrackParam ? 1 : 0, new Rect(472, 202 + CY, 124, 28), Teal, TealDim);

            AddKnob(G, "CUTOFF",  "Cutoff",    m => m.CutoffParam,    10, 150, 90,  650, 136 + CY, Teal, TealDim, v => v + " %");
            AddKnob(G, "RESO",    "Resonance", m => m.ResonanceParam, 0,  100, 0,   740, 136 + CY, Teal, TealDim, v => v + " %");
            AddKnob(G, "JITTER",  "Jitter",    m => m.JitterParam,    0,  100, 0,   830, 136 + CY, Teal, TealDim, v => v + " %");
            AddKnob(G, "DRIVE",   "Drive",     m => m.DriveParam,     0,  100, 0,   650, 250 + CY, Teal, TealDim, v => v + " %");
            AddKnob(G, "NOISE",   "DAC Noise", m => m.NoiseParam,     0,  100, 0,   740, 250 + CY, Teal, TealDim,
                    v => v == 0 ? "off" : PedalTrackerMachine.NoiseDb(v).ToString("0", CultureInfo.InvariantCulture) + " dB");
            AddKnob(G, "LEVEL",   "DAC Level", m => m.DacLevelParam,  0,  96,  48,  830, 250 + CY, Teal, TealDim, v => Db(v));
            AddKnob(G, "DRY/WET", "Dry/Wet",   m => m.DryWetParam,    0,  100, 100, 534, 284 + CY, Teal, TealDim, v => v + " %");

            _scopeRect = new Rect(24, 420, 640, 196);
            _meterRect = new Rect(684, 420, 40, 196);
        }

        static string Db(int v) => ((v - 48) * 0.5).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + " dB";

        Knob AddKnob(Group g, string label, string param, Func<PedalTrackerMachine, int> get, int min, int max, int def,
                     double cx, double cy, Brush accent, Brush dim, Func<int, string> fmt)
        {
            var k = new Knob
            {
                Group = g, Label = label, ParamName = param, Get = get, Min = min, Max = max, Def = def,
                Centre = new Point(cx, cy), Accent = accent, AccentDim = dim, Format = fmt,
            };
            k.Bounds = new Rect(cx - 40, cy - 34, 80, 88);
            _controls.Add(k);
            return k;
        }

        void AddToggle(Group g, string label, string param, Func<PedalTrackerMachine, int> get, Rect r, Brush accent, Brush dim)
            => _controls.Add(new Toggle { Group = g, Label = label, ParamName = param, Get = get, Bounds = r, Accent = accent, AccentDim = dim });

        void AddSelector(Group g, string label, string param, Func<PedalTrackerMachine, int> get, string[] options, Rect r, Brush accent, Brush dim)
            => _controls.Add(new Selector { Group = g, Label = label, ParamName = param, Get = get, Options = options, Bounds = r, Accent = accent, AccentDim = dim });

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

        // ── Painting ─────────────────────────────────────────────────────────
        double _dip = 1.0;

        protected override void OnRender(DrawingContext dc)
        {
            try { _dip = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch { _dip = 1.0; }
            dc.DrawRectangle(BgBrush, null, new Rect(0, 0, W, H));

            var m = M;

            // Title bar
            var t1 = Ft("PEDAL ", HeadFace, 20, TextBrush, _dip);
            dc.DrawText(t1, new Point(16, 12));
            var t2 = Ft("TRACKER", HeadFace, 20, Teal, _dip);
            dc.DrawText(t2, new Point(16 + t1.Width, 12));
            Text(dc, "v" + PedalTrackerMachine.Version, UiFace, 10, DimBrush, new Point(22 + t1.Width + t2.Width, 22));
            bool emu = m?.EmulationParam ?? false;
            if (m != null && !emu)
                Text(dc, "CLEAN PLAYBACK", BoldFace, 12, Amber, new Point(616, 18));
            Button(dc, _emuButton, emu ? "EMULATION ON" : "EMULATION OFF", emu, Teal, TealDim);

            if (m == null)
            {
                Text(dc, "Waiting for the machine...", UiFace, 13, DimBrush, new Point(40, 160));
                return;
            }

            DrawModelBar(dc, m);

            if (m.IsCustom)
            {
                Panel(dc, new Rect(12, 52 + CY, 432, 280), "RECORDING · ADC", Amber);
                Panel(dc, new Rect(456, 52 + CY, 432, 280), "RECONSTRUCTION · DAC", Teal);
            }
            else
            {
                Panel(dc, new Rect(12, 120, 548, 280), "CHARACTER", Amber);
                Panel(dc, new Rect(572, 120, 316, 280), "THE MACHINE", Teal);
                DrawMachineInfo(dc, m, new Rect(572, 120, 316, 280));
            }
            Panel(dc, new Rect(12, 408, 876, 218), null, Teal);

            var md = m.CurrentModel;
            foreach (var c in _controls)
            {
                if (!Visible(c, m)) continue;
                switch (c)
                {
                    case Knob k:
                    {
                        bool on = emu && !(k.ParamName == "Reso" && !md.Resonant);
                        DrawKnob(dc, k, m, on);
                        break;
                    }
                    case Toggle t:
                    {
                        bool usable = !(t.ParamName == "Stereo" && !md.Mono);
                        Button(dc, t.Bounds, t.Label, t.Get(m) != 0 && emu && usable, t.Accent, t.AccentDim, usable);
                        break;
                    }
                    case Selector s:
                        DrawSelector(dc, s, m, s.Group != Group.Always ? emu : s.ParamName == "Mode" || m.ModeParam != 0);
                        break;
                }
            }
            DrawScope(dc, m);
            DrawMeters(dc);
            DrawInfo(dc, m);
        }

        void DrawModelBar(DrawingContext dc, PedalTrackerMachine m)
        {
            var md = m.CurrentModel;
            dc.DrawRoundedRectangle(PanelBrush, BorderPen, new Rect(12, 52, 876, 60), 8, 8);
            TextCentred(dc, "◀", UiFace, 16, DimBrush, _modelPrev);
            TextCentred(dc, "▶", UiFace, 16, DimBrush, _modelNext);
            string title = md.Name + (md.Year.Length > 0 ? "   " + md.Year : "");
            var ft = Ft(title, HeadFace, 18, TextBrush, _dip);
            dc.DrawText(ft, new Point(_modelName.Left + (_modelName.Width - ft.Width) / 2, 58));
            var sub = Ft(md.Summary, UiFace, 11, DimBrush, _dip);
            dc.DrawText(sub, new Point(_modelName.Left + (_modelName.Width - sub.Width) / 2, 86));
            Text(dc, "MODEL", BoldFace, 9, FaintBrush, new Point(60, 58));
        }

        void DrawMachineInfo(DrawingContext dc, PedalTrackerMachine m, Rect r)
        {
            var md = m.CurrentModel;
            var s = m.CurrentAdc;
            var b = m.DescribeBlock();
            double x = r.Left + 16, y = r.Top + 40, w = r.Width - 30;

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

            y = Line(dc, "RECORDS", rec, x, y, w);
            y = Line(dc, "PLAYS", play, x, y, w);
            y = Line(dc, "FILTERS", filt, x, y, w);
            Text(dc, "NOTES", BoldFace, 9, DimBrush, new Point(x, y));
            var notes = Ft(md.Notes, UiFace, 10, DimBrush, _dip);
            notes.MaxTextWidth = w;
            notes.MaxTextHeight = r.Bottom - (y + 13) - 8;
            dc.DrawText(notes, new Point(x, y + 13));
        }

        double Line(DrawingContext dc, string head, string body, double x, double y, double w)
        {
            Text(dc, head, BoldFace, 9, DimBrush, new Point(x, y));
            var ft = Ft(body, UiFace, 11, TextBrush, _dip);
            ft.MaxTextWidth = w;
            dc.DrawText(ft, new Point(x, y + 12));
            return y + 16 + ft.Height + 6;
        }

        static void Panel(DrawingContext dc, Rect r, string title, Brush accent)
        {
            dc.DrawRoundedRectangle(PanelBrush, BorderPen, r, 8, 8);
            if (title != null)
            {
                dc.DrawRectangle(accent, null, new Rect(r.Left + 12, r.Top + 12, 4, 16));
                var ft = Ft(title, BoldFace, 13, TextBrush, 1.0);
                dc.DrawText(ft, new Point(r.Left + 22, r.Top + 10));
            }
        }

        void DrawKnob(DrawingContext dc, Knob k, PedalTrackerMachine m, bool enabled)
        {
            const double a0 = 135.0, sweep = 270.0;    // degrees, clockwise from +x
            int value = k.Get(m);
            double norm = Math.Clamp(k.ModelRate ? RateNorm(m.CurrentModel, value) : k.ToNorm(value), 0.0, 1.0);
            var c = k.Centre;
            double r = k.Radius;

            dc.DrawEllipse(KnobBrush, BorderPen, c, r - 6, r - 6);
            dc.DrawGeometry(null, TrackPen, Arc(c, r, a0, sweep));
            if (norm > 0.0005)
            {
                var accentPen = new Pen(enabled ? k.Accent : k.AccentDim, 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawGeometry(null, accentPen, Arc(c, r, a0, sweep * norm));
            }
            double ang = (a0 + sweep * norm) * Math.PI / 180.0;
            var tip  = new Point(c.X + Math.Cos(ang) * (r - 9), c.Y + Math.Sin(ang) * (r - 9));
            var root = new Point(c.X + Math.Cos(ang) * (r - 20), c.Y + Math.Sin(ang) * (r - 20));
            dc.DrawLine(PointerPen, root, tip);

            string txt = k.Format(value);
            if (k.ModelRate && m.CurrentModel.Rates != null && m.CurrentModel.Rates.Length == 1) txt += " (fixed)";
            TextCentred(dc, txt, UiFace, 11, enabled ? TextBrush : DimBrush, new Rect(c.X - 48, c.Y - r - 20, 96, 14));
            TextCentred(dc, k.Label, BoldFace, 11, DimBrush, new Rect(c.X - 45, c.Y + r + 4, 90, 14));
        }

        static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
        {
            double s = startDeg * Math.PI / 180.0, e = (startDeg + sweepDeg) * Math.PI / 180.0;
            var p0 = new Point(c.X + Math.Cos(s) * r, c.Y + Math.Sin(s) * r);
            var p1 = new Point(c.X + Math.Cos(e) * r, c.Y + Math.Sin(e) * r);
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(p0, false, false);
                ctx.ArcTo(p1, new Size(r, r), 0, sweepDeg > 180.0, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            return g;
        }

        string[] OptionsOf(Selector s, PedalTrackerMachine m) => s.Options ?? m.CurrentModel.Variants;

        void DrawSelector(DrawingContext dc, Selector s, PedalTrackerMachine m, bool enabled)
        {
            var r = s.Bounds;
            var opts = OptionsOf(s, m);
            int value = s.Get(m);
            bool usable = opts.Length > 0;
            Text(dc, s.Label, BoldFace, 10, DimBrush, s.Group == Group.Always ? new Point(r.Left - 10 - s.Label.Length * 7, r.Top + 8)
                                                                            : new Point(r.Left + 2, r.Top - 15));
            dc.DrawRoundedRectangle(ButtonOff, BorderPen, r, 4, 4);
            dc.DrawRectangle(enabled && usable ? s.Accent : s.AccentDim, null, new Rect(r.Left, r.Top + 4, 3, r.Height - 8));
            string txt = !usable ? "— (none for this model)"
                       : opts[Math.Clamp(value, 0, opts.Length - 1)];
            var ft = Ft(txt, BoldFace, 12, enabled && usable ? TextBrush : DimBrush, _dip);
            ft.MaxTextWidth = r.Width - 30;
            ft.MaxTextHeight = 18;
            dc.DrawText(ft, new Point(r.Left + 12, r.Top + 6));
            if (usable) Text(dc, "▾", UiFace, 12, DimBrush, new Point(r.Right - 16, r.Top + 6));
        }

        void Button(DrawingContext dc, Rect r, string label, bool on, Brush accent, Brush dim, bool usable = true)
        {
            dc.DrawRoundedRectangle(on ? accent : ButtonOff, BorderPen, r, 4, 4);
            TextCentred(dc, label, BoldFace, 11, on ? BgBrush : usable ? DimBrush : FaintBrush, r);
        }

        void DrawMeters(DrawingContext dc)
        {
            var r = _meterRect;
            dc.DrawRoundedRectangle(InsetBrush, BorderPen, r, 4, 4);
            double bw = (r.Width - 12) / 2;
            DrawBar(dc, new Rect(r.Left + 4, r.Top + 4, bw, r.Height - 8), _meterL);
            DrawBar(dc, new Rect(r.Left + 8 + bw, r.Top + 4, bw, r.Height - 8), _meterR);
        }

        static void DrawBar(DrawingContext dc, Rect r, float peak)
        {
            double db = peak > 1e-6f ? 20.0 * Math.Log10(peak) : -120.0;
            double n = Math.Clamp((db + 60.0) / 66.0, 0.0, 1.0);     // -60 .. +6 dBFS
            double h = r.Height * n;
            if (h <= 0.5) return;
            dc.DrawRectangle(db > 0.0 ? Amber : Teal, null, new Rect(r.Left, r.Bottom - h, r.Width, h));
        }

        void DrawInfo(DrawingContext dc, PedalTrackerMachine m)
        {
            double x = 740, y = 420;
            var s = m.CurrentAdc;
            if (s != null)
            {
                Text(dc, "CONVERTER", BoldFace, 10, DimBrush, new Point(x, y));
                Text(dc, string.Format(CultureInfo.InvariantCulture, s.Quantizer >= 5 ? "{0:0.00} kHz  YM levels" : "{0:0.00} kHz  {1}-bit", s.SampleRate / 1000.0, s.Bits), BoldFace, 13, TextBrush, new Point(x, y + 14));
                string law = s.Quantizer >= 5 ? "logarithmic" : s.Quantizer == 4 ? "non-linear" : AdcProcessor.QuantizerNames[Math.Clamp(s.Quantizer, 0, 3)];
                Text(dc, law + (s.Dither ? " + dither" : "") + (s.Mono ? ", mono" : ", stereo"), UiFace, 11, TextBrush, new Point(x, y + 34));
            }
            int pend = m.AdcPending;
            Text(dc, "STATUS", BoldFace, 10, DimBrush, new Point(x, y + 60));
            Text(dc, !m.EmulationParam ? "Clean playback"
                     : pend > 0 ? $"Re-recording {pend} layer{(pend == 1 ? "" : "s")}..." : "Ready",
                 UiFace, 11, pend > 0 ? Amber : TextBrush, new Point(x, y + 74));
            Text(dc, "CLEAN PATH", BoldFace, 10, DimBrush, new Point(x, y + 100));
            int ip = Math.Clamp(m.InterpParam, 0, Interpolation.InterpNames.Length - 1);
            Text(dc, Interpolation.InterpNames[ip] + " interpolation", UiFace, 11, TextBrush, new Point(x, y + 114));
            Text(dc, "Emulation off, and the dry", UiFace, 10, DimBrush, new Point(x, y + 130));
            Text(dc, "side of Dry/Wet.", UiFace, 10, DimBrush, new Point(x, y + 143));
            Text(dc, "Drag: adjust (Shift: fine)", UiFace, 10, DimBrush, new Point(x, y + 166));
            Text(dc, "Wheel: step  Dbl-click: reset", UiFace, 10, DimBrush, new Point(x, y + 179));
        }

        // ── Scope: a 1 kHz test tone through the current machine ────────────
        //
        // Simulated on the UI thread at 384 kHz at the root pitch: the tone is
        // recorded at the machine rate through the same quantiser the ADC uses,
        // played out at the machine's clock (held, or read by its interpolator
        // on a fixed clock), then through its reconstruction and voice filters.
        // Grey = input, amber = what the DAC holds, teal = what comes out.
        Point[] _preview, _previewStair, _previewSine;

        void DrawScope(DrawingContext dc, PedalTrackerMachine m)
        {
            var r = _scopeRect;
            dc.DrawRoundedRectangle(InsetBrush, BorderPen, r, 4, 4);
            for (int i = 1; i < 4; i++)
            {
                double gy = r.Top + r.Height * i / 4.0;
                dc.DrawLine(GridPen, new Point(r.Left + 4, gy), new Point(r.Right - 4, gy));
            }
            for (int i = 1; i < 10; i++)
            {
                double gx = r.Left + r.Width * i / 10.0;
                dc.DrawLine(GridPen, new Point(gx, r.Top + 4), new Point(gx, r.Bottom - 4));
            }

            if (_preview == null) BuildPreview(m, r);

            dc.PushClip(new RectangleGeometry(new Rect(r.Left + 1, r.Top + 1, r.Width - 2, r.Height - 2)));
            Poly(dc, SinePen, _previewSine);
            if (m.EmulationParam) Poly(dc, StairPen, _previewStair);
            Poly(dc, OutPen, _preview);
            dc.Pop();

            Text(dc, "1 kHz test tone, 2.5 ms" + (m.ModelParam == Models.SP1200 ? " (channel 1)" : ""), UiFace, 10, DimBrush, new Point(r.Left + 8, r.Bottom - 16));
            Text(dc, "input", UiFace, 10, DimBrush, new Point(r.Right - 140, r.Bottom - 16));
            Text(dc, "held", UiFace, 10, Amber, new Point(r.Right - 100, r.Bottom - 16));
            Text(dc, "output", UiFace, 10, Teal, new Point(r.Right - 66, r.Bottom - 16));
        }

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

        void ShowModelMenu()
        {
            var m = M; if (m == null) return;
            var items = new List<(string, int, bool)>();
            for (int i = 0; i < Models.All.Length; i++)
            {
                var md = Models.All[i];
                items.Add((md.Name + (md.Year.Length > 0 ? "  (" + md.Year + ")" : ""), i, i == m.ModelParam));
            }
            ShowMenu(items, SelectModel);
        }

        // ── Mouse ────────────────────────────────────────────────────────────
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var m = M; if (m == null) return;
            var pt = e.GetPosition(this);
            Focus();

            if (_emuButton.Contains(pt)) { SetParam("Emulation", m.EmulationParam ? 0 : 1); e.Handled = true; return; }
            if (_modelPrev.Contains(pt)) { SelectModel(m.ModelParam - 1); e.Handled = true; return; }
            if (_modelNext.Contains(pt)) { SelectModel(m.ModelParam + 1); e.Handled = true; return; }
            if (_modelName.Contains(pt)) { ShowModelMenu(); e.Handled = true; return; }

            var c = HitTest(pt, m);
            switch (c)
            {
                case Knob k:
                    if (e.ClickCount == 2) { SetParam(k.ParamName, k.Def); _drag = null; }
                    else
                    {
                        _drag = k;
                        _dragStartY = pt.Y;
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
                    if (opts.Length > 0) SetParam(s.ParamName, (s.Get(m) + 1) % opts.Length);
                    e.Handled = true;
                    break;
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var m = M;
            if (_drag == null || m == null || e.LeftButton != MouseButtonState.Pressed) return;
            var pt = e.GetPosition(this);
            double range = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1600.0 : 200.0;
            double n = _dragStartNorm + (_dragStartY - pt.Y) / range;
            SetParam(_drag.ParamName, _drag.ModelRate ? RateFromNorm(m.CurrentModel, n) : _drag.FromNorm(n));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_drag != null) { _drag = null; ReleaseMouseCapture(); e.Handled = true; }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _drag = null;
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            var m = M; if (m == null) return;
            var pt = e.GetPosition(this);
            int dirn = e.Delta > 0 ? 1 : -1;
            if (_modelName.Contains(pt)) { SelectModel(m.ModelParam - dirn); e.Handled = true; return; }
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
            if (_modelName.Contains(pt)) { ShowModelMenu(); e.Handled = true; return; }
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
            foreach (var c in _controls)
            {
                if (!Visible(c, m)) continue;
                if (c is Knob k)
                {
                    double dx = pt.X - k.Centre.X, dy = pt.Y - k.Centre.Y;
                    if (dx * dx + dy * dy <= (k.Radius + 6) * (k.Radius + 6)) return k;
                }
                else if (c.Bounds.Contains(pt)) return c;
            }
            return null;
        }

        // ── Text helpers ─────────────────────────────────────────────────────
        static FormattedText Ft(string s, Typeface face, double size, Brush brush, double dip)
            => new FormattedText(s ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, dip);

        void Text(DrawingContext dc, string s, Typeface face, double size, Brush brush, Point at)
            => dc.DrawText(Ft(s, face, size, brush, _dip), at);

        void TextCentred(DrawingContext dc, string s, Typeface face, double size, Brush brush, Rect r)
        {
            var ft = Ft(s, face, size, brush, _dip);
            dc.DrawText(ft, new Point(r.Left + (r.Width - ft.Width) / 2, r.Top + (r.Height - ft.Height) / 2));
        }

        static Brush Frozen(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        static Pen FrozenPen(Brush b, double w, bool round = false)
        {
            var p = new Pen(b, w);
            if (round) { p.StartLineCap = PenLineCap.Round; p.EndLineCap = PenLineCap.Round; }
            p.Freeze();
            return p;
        }
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - editing instruments (v2.9), the part without a window.
//
//   - The machine's list of instruments (Instruments.cs) is never changed in
//     place: an edit makes a new list, so the audio thread always sees a whole
//     one, and undo only has to keep the old ones.
//   - A note already playing keeps the settings it started with.
//   - Try notes: the instrument page can play a note while the song is stopped.
//     It sounds on track 1, and rows and ticks then run as if the song played,
//     so that envelopes and lists move.
//   - InstrumentKit: starting points, and one kind of instrument to another.
//   - SynthList: OctaMED's lists as steps, and edits that keep jumps right.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BuzzGUI.Interfaces;

namespace WDE.PedalTracker
{
    public partial class PedalTrackerMachine
    {
        // ── The list, with undo.  UI thread only. ────────────────────────────
        const int MAX_UNDO = 200;
        readonly List<(XmInstrument[] ins, int[] vols)> _undo = new(), _redo = new();

        internal XmInstrument InstrumentOf(int wave)
        {
            var a = _ftInst;
            return a != null && wave > 0 && wave < a.Length ? a[wave] : null;
        }
        internal object InstrumentsNow => _ftInst;
        internal int[]  TrackVolumesNow => _trackVol;
        internal bool   CanUndo => _undo.Count > 0;
        internal bool   CanRedo => _redo.Count > 0;

        partial void KeepForUndo()
        {
            _undo.Add((_ftInst, _trackVol));
            if (_undo.Count > MAX_UNDO) _undo.RemoveAt(0);
            _redo.Clear();
        }

        /// <summary>Gives a wave new settings; null takes them away.  keep: this starts a new undo step.</summary>
        internal void EditInstrument(int wave, XmInstrument i, bool keep = true)
        {
            if (wave < 1 || wave > MAX_WAVE) return;
            if (keep) KeepForUndo();
            var a = new XmInstrument[MAX_WAVE + 1];
            _ftInst?.CopyTo(a, 0);
            if (i != null) { i.Wave = wave; i = i.Clean(); }
            a[wave] = i;
            Publish(a, _trackVol);
        }

        internal void EditTrackVolume(int track, int vol, bool keep = true)
        {
            if (track < 0 || track >= MAX_VOICES) return;
            if (keep) KeepForUndo();
            var v = new int[MAX_VOICES];
            Array.Fill(v, 64);
            _trackVol?.CopyTo(v, 0);
            v[track] = Math.Clamp(vol, 0, 64);
            Publish(_ftInst, Array.TrueForAll(v, x => x == 64) ? null : v);
        }

        internal void Undo() => Step(_undo, _redo);
        internal void Redo() => Step(_redo, _undo);

        void Step(List<(XmInstrument[] ins, int[] vols)> from, List<(XmInstrument[] ins, int[] vols)> to)
        {
            if (from.Count == 0) return;
            to.Add((_ftInst, _trackVol));
            var s = from[^1];
            from.RemoveAt(from.Count - 1);
            Publish(s.ins, s.vols);
        }

        void Publish(XmInstrument[] a, int[] vols)
        {
            int n = a == null ? 0 : a.Count(i => i != null);
            if (n > 0 && Array.Exists(a, i => i != null && i.It != 0)) EnsureRinging();
            _ftCount = n;
            _ftInst = n == 0 ? null : a;
            _trackVol = vols;
            try { MarkModified(); } catch { }           // not in every version of ReBuzz
        }

        void MarkModified() => Buzz?.SetModifiedFlag();

        // ── What the page shows of the notes that play ───────────────────────
        /// <summary>Seconds in one tick at the song's tempo.</summary>
        internal double TickSeconds
        {
            get
            {
                var mi = host?.MasterInfo;
                return mi == null || mi.SamplesPerTick <= 0 || mi.SamplesPerSec <= 0 ? 0.02
                    : mi.SamplesPerTick / (double)mi.SamplesPerSec / Math.Max(1, _ftPlaying ? _speedNow : SpeedParam);
            }
        }

        /// <summary>Where the notes of a wave are: ticks in envelope 0 volume, 1 pan, 2 pitch, or lines of list 3 volume, 4 waveform.</summary>
        internal int Playheads(int wave, int what, int[] into)
        {
            int n = 0;
            void Look(Voice v)
            {
                var k = v.Trk;
                if (n >= into.Length || !v.Active || v.TargetGain <= 0f || k.Ins == null || k.Ins.Wave != wave) return;
                int at = what >= 3 ? (k.SynOn ? k.SynPos[what - 3] - 1 : -1)
                    : _mode == MODE_FT2 ? (what == 0 ? k.EnvTick : what == 1 ? k.PanTick : -1)
                    : what == 0 ? k.EnvPos : what == 1 ? k.PanPos : k.PitPos;
                if (at >= 0 && at < 0xFFFF) into[n++] = at;
            }
            if (what >= 3 ? _mode != MODE_MED : _mode != MODE_FT2 && _mode != MODE_IT) return 0;
            foreach (var v in _voices) Look(v);
            var r = _ringing;
            if (r != null && _mode == MODE_IT) foreach (var x in r) Look(x.V);
            return n;
        }

        /// <summary>The wave as the machine reads it, or null.</summary>
        internal WaveSnapshot WaveOf(int slot)
        {
            var l = EnsureWaveSnapshots(slot);
            return l != null && l.Length > 0 ? l[0] : null;
        }

        internal string WaveName(int slot) => NameOf(WavetableAccess.ResolveWave(Buzz, slot));

        static string NameOf(IWave w)
        {
            try { return w == null || w.Layers == null || w.Layers.Count == 0 ? null : w.Name ?? ""; } catch { return null; }
        }

        /// <summary>The names of all waves, by number; null where there is none.</summary>
        internal string[] WaveNames()
        {
            var o = new string[MAX_WAVE + 1];
            try
            {
                var w = Buzz?.Song?.Wavetable?.Waves;           // a new list every time it is asked for
                for (int i = 1; w != null && i <= MAX_WAVE && i <= w.Count; i++) o[i] = NameOf(w[i - 1]);
            }
            catch { }
            return o;
        }

        // ── Try notes ────────────────────────────────────────────────────────
        int  _tryAsk;               // for the audio thread: 0 nothing, -1 let go, else wave << 8 | note
        bool _trying;               // audio thread: rows and ticks run without the song
        int  _tryWas;               // the track's wave number before
        long _tryLeft;              // samples until it stops, once let go; -1 = held

        /// <summary>Plays a note (linear MIDI number, C-4 = 48) while the song is stopped.</summary>
        internal void TryNote(int wave, int midi)
        {
            if (wave < 1 || wave > MAX_WAVE || midi < 0 || midi > 119) return;
            EnsureWaveSnapshots(wave);
            Volatile.Write(ref _tryAsk, wave << 8 | midi + 1);
        }

        internal bool SongPlays => _wasPlaying;

        internal void TryOff() => Volatile.Write(ref _tryAsk, -1);

        // At the start of a block.  True: a row starts here.
        bool TryRow(bool play, int n)
        {
            int ask = Interlocked.Exchange(ref _tryAsk, 0);
            if (play)
            {
                if (_trying) EndTrying();
                return false;
            }
            var v = _voices[0];
            if (ask > 0)
            {
                int midi = (ask & 0xFF) - 1;
                if (!_trying) { _trying = true; _speedDirty = true; _tryWas = v.ActiveWaveSlot; }
                _tryLeft = -1;
                v.PendingWave = (byte)(ask >> 8); v.HasNewWave = true;
                v.PendingNote = (byte)(midi / 12 << 4 | midi % 12 + 1); v.HasNewNote = true;
            }
            else if (ask < 0 && _trying)
            {
                _tryLeft = (long)(_engineRate * 20.0);
                v.PendingNote = 0xFF; v.HasNewNote = true;
            }
            else if (_trying && _tryLeft >= 0)
            {
                _tryLeft -= n;
                bool sounds = false;
                foreach (var x in _voices) sounds |= x.Active;
                var r = _ringing;
                if (r != null) foreach (var x in r) sounds |= x.V.Active;
                if (_tryLeft < 0 || !sounds) EndTrying();
                return false;
            }
            else return false;
            return _trying;
        }

        // The track goes back to how a song expects it: no filter, volume or wave left over.
        void EndTrying()
        {
            _trying = false;
            StopAllVoices(); StopRinging(false);
            var v = _voices[0];
            v.ActiveWaveSlot = _tryWas; v.Trk.Reset(); SetPan(v.Trk, v.ColumnPan);
        }

        // ── A wave full of waveforms for synth sounds ────────────────────────
        /// <summary>Puts twelve single-cycle waveforms into the first empty wave.  Returns its number, or 0.</summary>
        internal int MakeWaveforms()
        {
            var t = Buzz?.Song?.Wavetable;
            if (t == null) return 0;
            int slot = 1;
            while (slot <= MAX_WAVE && (WaveName(slot) != null || InstrumentOf(slot) != null)) slot++;
            if (slot > MAX_WAVE) return 0;
            var data = InstrumentKit.Waveforms();
            // One point more than is used: some versions of ReBuzz lose a wave's last one.
            t.AllocateWave(slot - 1, "", "Synth waveforms", data.Length + 1, WaveFormat.Int16, false, 0x41, false, false);
            var w = t.Waves[slot - 1];
            var l = w.Layers[0];
            l.SampleRate = InstrumentKit.SHAPE_RATE;
            l.SetDataAsFloat(data, 0, 1, 0, 0, data.Length);
            l.LoopStart = 0; l.LoopEnd = InstrumentKit.SHAPE_LEN;
            w.Volume = 1f;
            w.Flags |= WaveFlags.Loop;
            _waveCache.TryRemove(slot, out _);
            l.InvalidateData();
            EditInstrument(slot, InstrumentKit.Synth(InstrumentKit.Cut(data.Length, InstrumentKit.SHAPE_LEN)));
            return slot;
        }
    }

    /// <summary>Starting points for an instrument, and ways from one kind to another.</summary>
    internal static class InstrumentKit
    {
        public const int KIND_NONE = -1, KIND_FT = 0, KIND_IT = 1, KIND_MED = 2;
        public const int SHAPE_LEN = 128, SHAPE_RATE = 33488;       // C-4 = 261.6 Hz

        public static int KindOf(XmInstrument i) => i == null ? KIND_NONE : i.Med != 0 ? KIND_MED : i.It != 0 ? KIND_IT : KIND_FT;
        public static int KindOfMode(int mode) => mode == PedalTrackerMachine.MODE_FT2 ? KIND_FT : mode == PedalTrackerMachine.MODE_IT ? KIND_IT : mode == PedalTrackerMachine.MODE_MED ? KIND_MED : KIND_NONE;
        public static string KindName(int kind) => kind == KIND_FT ? "FastTracker 2" : kind == KIND_IT ? "Impulse Tracker" : kind == KIND_MED ? "OctaMED" : "";

        // Fade-out is written for Impulse Tracker, which goes from 1024; FastTracker goes from 32768.
        static XmInstrument New(int kind, int wave, int fade, int[] env, int sustain) => new XmInstrument
        {
            Wave = wave, It = kind == KIND_IT ? 1 : 0, Group = kind == KIND_IT ? 1000 + wave : 0,
            Fadeout = kind == KIND_IT ? fade : Math.Min(4095, fade * 32), Envelope = env, Sustain = sustain,
        };

        public static string[] Starts(int kind) => kind switch
        {
            KIND_FT  => new[] { "Plain", "Pluck", "Pad", "Organ", "Strings", "Tremolo", "Side to side" },
            KIND_IT  => new[] { "Plain", "Pluck", "Pad", "Organ", "Strings", "Tremolo", "Side to side", "Filter sweep", "Pitch drop" },
            KIND_MED => new[] { "Hold and fade", "Short and dry", "Synth sound" },
            _        => Array.Empty<string>(),
        };

        public static XmInstrument Start(int kind, int which, int wave, int waveLength = 0)
        {
            if (kind == KIND_MED)
                return which == 0 ? new XmInstrument { Med = 1, Wave = wave, Hold = 12, Decay = 4 }
                     : which == 1 ? new XmInstrument { Med = 1, Wave = wave, Hold = 4 }
                     : Synth(Cut(waveLength, SHAPE_LEN), wave);
            bool it = kind == KIND_IT;
            XmInstrument i;
            switch (which)
            {
                case 1:
                    i = New(kind, wave, 20, new[] { 0, 64, 5, 44, 20, 22, 70, 0 }, -1);
                    if (it) { i.NewNote = 1; i.DupCheck = 1; }
                    return i;
                case 2:
                    i = New(kind, wave, 12, new[] { 0, 0, 28, 64, 60, 50, 120, 0 }, 2);
                    if (it) i.NewNote = 2;
                    return i;
                case 3:
                    return New(kind, wave, 0, new[] { 0, 64, 5, 0 }, 0);
                case 4:
                    i = New(kind, wave, 24, new[] { 0, 0, 8, 64, 20, 54, 60, 0 }, 2);
                    i.VibRate = 24; i.VibDepth = 8; i.VibSweep = it ? 16 : 48;
                    if (it) i.NewNote = 2;
                    return i;
                case 5:
                    i = New(kind, wave, 40, new[] { 0, 64, 6, 34, 12, 64 }, -1);
                    i.LoopStart = 0; i.LoopEnd = 2;
                    return i;
                case 6:
                    i = New(kind, wave, 40, Array.Empty<int>(), -1);
                    if (!it) { i.Envelope = new[] { 0, 64 }; i.Sustain = 0; }        // or a note-off would cut it
                    i.PanEnvelope = new[] { 0, 32, 24, 56, 72, 8, 96, 32 }; i.PanLoopStart = 0; i.PanLoopEnd = 3;
                    return i;
                case 7:
                    i = New(kind, wave, 40, Array.Empty<int>(), -1);
                    i.PitchEnvelope = new[] { 0, 64, 40, 16 }; i.PitchIsFilter = 1; i.Cutoff = 110; i.Resonance = 24;
                    return i;
                case 8:
                    i = New(kind, wave, 40, Array.Empty<int>(), -1);
                    i.PitchEnvelope = new[] { 0, 56, 6, 32 };
                    return i;
                default:
                    return New(kind, wave, it ? 1024 : 0, Array.Empty<int>(), -1);
            }
        }

        public static XmInstrument Synth(int[] shapes, int wave = 0)
        {
            int n = shapes.Length / 2, top = Math.Min(5, n - 1);
            var waves = new List<int>();
            for (int s = top; s > 0; s--) { waves.Add(s); waves.Add(0xF1); waves.Add(4); }
            waves.Add(0); waves.Add(0xFF);
            return new XmInstrument
            {
                Wave = wave, Med = 1, Shapes = shapes, VolSpeed = 1, WaveSpeed = 1, Hold = 12, Decay = 5,
                VolList = new[] { 64, 0xF1, 8, 48, 0xFF, 0xF2, 3, 0xFF },         // held notes end on line 5: down 3 a tick
                WaveList = waves.ToArray(),
            };
        }

        /// <summary>Cuts a wave into waveforms of one length; at most 64 of them.</summary>
        public static int[] Cut(int length, int size)
        {
            int n = Math.Clamp(size > 0 ? length / size : 0, 1, 64);
            var h = new int[n * 2];
            for (int i = 0; i < n; i++) { h[i * 2] = i * size; h[i * 2 + 1] = Math.Min((i + 1) * size, Math.Max(length, 1)); }
            return h;
        }

        /// <summary>0 a sine, then ever more harmonics to 5, a saw; 6 square, 7 and 8 pulses, 9 triangle, 10 organ, 11 a swell for envelopes.</summary>
        public static float[] Waveforms()
        {
            var o = new float[12 * SHAPE_LEN];
            void Put(int shape, Func<double, double> f)
            {
                var y = new double[SHAPE_LEN]; double top = 1e-9;
                for (int i = 0; i < SHAPE_LEN; i++) top = Math.Max(top, Math.Abs(y[i] = f((double)i / SHAPE_LEN)));
                for (int i = 0; i < SHAPE_LEN; i++) o[shape * SHAPE_LEN + i] = (float)(y[i] / top * 0.98);
            }
            double Sum(double x, int n, Func<int, double> amp) { double s = 0; for (int h = 1; h <= n; h++) s += amp(h) * Math.Sin(2 * Math.PI * h * x); return s; }
            double Soft(int h, int n) => h == 1 ? 1 : Math.Cos(Math.PI / 2 * (h - 1) / n);            // no hard edge in the harmonics
            // The dullest first: a list that counts up opens the sound, one that counts down closes it.
            int[] count = { 1, 3, 6, 12, 24, 48 };
            for (int s = 0; s < 6; s++) { int n = count[s]; Put(s, x => Sum(x, n, h => Soft(h, n) / h)); }
            double Pulse(double x, double w) { double p = 0; for (int h = 1; h <= 40; h++) p += Soft(h, 40) / h * (Math.Sin(2 * Math.PI * h * x) - Math.Sin(2 * Math.PI * h * (x - w))); return p; }
            Put(6, x => Pulse(x, 0.5)); Put(7, x => Pulse(x, 0.25)); Put(8, x => Pulse(x, 0.12));
            Put(9, x => x < 0.25 ? 4 * x : x < 0.75 ? 2 - 4 * x : 4 * x - 4);
            Put(10, x => Math.Sin(2 * Math.PI * x) + 0.7 * Math.Sin(4 * Math.PI * x) + 0.5 * Math.Sin(8 * Math.PI * x) + 0.25 * Math.Sin(16 * Math.PI * x));
            Put(11, x => -Math.Cos(2 * Math.PI * x));
            return o;
        }

        /// <summary>The same settings, as far as the other kind has them.</summary>
        public static XmInstrument Convert(XmInstrument from, int kind)
        {
            var i = from.Clean(); int was = KindOf(from);
            if (kind == was) return i;
            i.It = kind == KIND_IT ? 1 : 0; i.Med = kind == KIND_MED ? 1 : 0;
            if (kind == KIND_IT && was == KIND_FT)
            {
                i.Fadeout = (i.Fadeout + 31) / 32;
                i.VibType = i.VibType == 1 ? 2 : i.VibType >= 2 ? 1 : 0;
                i.VibSweep = i.VibSweep == 0 ? 255 : Math.Clamp(i.VibDepth * 128 / i.VibSweep, 1, 255);
            }
            if (kind == KIND_FT && was == KIND_IT)
            {
                i.Fadeout = Math.Min(4095, i.Fadeout * 32);
                i.VibType = i.VibType == 2 ? 1 : i.VibType == 1 ? 2 : 0;
                if (i.VibSweep == 0) i.VibDepth = 0;                // it never grew
                else i.VibSweep = Math.Clamp(i.VibDepth * 128 / i.VibSweep, 0, 255);
            }
            if (kind == KIND_IT)
            {
                i.Group = 1000 + i.Wave;
                if (i.Fadeout == 0 && !i.HasEnvelope) i.Fadeout = 1024;     // or a note-off would never end the note
            }
            return i;
        }
    }

    /// <summary>One line of a synth sound's list: a command with its argument, or a plain number.</summary>
    internal readonly record struct SynthStep(int At, int Len, int Op, int Arg, bool Arp)
    {
        public bool Command => Op >= 0x80;
    }

    internal static class SynthList
    {
        public const int MAX = 128;
        public const int VOL = 0, WAVE = 1;

        public static bool HasArg(int which, int op) => op is 0xF0 or 0xF1 or 0xF2 or 0xF3 or 0xF4 or 0xF5 or 0xFA or 0xFE || which == WAVE && op == 0xF7;

        /// <summary>The commands, in the order the menu offers them.</summary>
        public static int[] Commands(int which) => which == VOL
            ? new[] { 0xF0, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xFA, 0xFE, 0xFB, 0xFF }
            : new[] { 0xF0, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF7, 0xF6, 0xFC, 0xFD, 0xFA, 0xFE, 0xFB, 0xFF };

        public static string Say(int which, SynthStep s)
        {
            string a = s.Arg.ToString("X2");
            if (!s.Command) return which == VOL ? "volume " + Math.Min(s.Op, 64) : s.Arp ? "note +" + s.Op : "waveform " + s.Op;
            switch (s.Op)
            {
                case 0xF0: return $"speed: {Math.Max(1, s.Arg)} tick{(s.Arg > 1 ? "s" : "")} a step";
                case 0xF1: return $"wait {Math.Max(1, s.Arg)} step{(s.Arg > 1 ? "s" : "")}";
                case 0xF2: return (which == VOL ? "volume" : "pitch") + $" down {s.Arg} a step";
                case 0xF3: return (which == VOL ? "volume" : "pitch") + $" up {s.Arg} a step";
                case 0xF4: return which == VOL ? $"envelope: waveform {s.Arg}, once" : $"vibrato depth {s.Arg}";
                case 0xF5: return which == VOL ? $"envelope: waveform {s.Arg}, looped" : $"vibrato speed {s.Arg}";
                case 0xF6: return which == VOL ? "envelope off" : "pitch back to the note";
                case 0xF7: return which == WAVE ? $"vibrato: waveform {s.Arg}" : "stop here";
                case 0xFA: return (which == VOL ? "waveform" : "volume") + $" list: go to {a}";
                case 0xFB: return "stop here";
                case 0xFC: return which == WAVE ? "arpeggio:" : "stop here";
                case 0xFD: return which == WAVE ? "arpeggio ends" : "stop here";
                case 0xFE: return $"go to {a}";
                default:   return s.Op == 0xFF ? "end" : "stop here";
            }
        }

        public static string Menu(int which, int op)
        {
            var s = Say(which, new SynthStep(0, 2, op, 1, false));
            return op.ToString("X2") + "   " + op switch
            {
                0xF0 => "Speed: ticks a step", 0xF1 => "Wait some steps", 0xF2 => (which == VOL ? "Volume" : "Pitch") + " down every step", 0xF3 => (which == VOL ? "Volume" : "Pitch") + " up every step",
                0xF4 => which == VOL ? "Envelope from a waveform, once" : "Vibrato depth", 0xF5 => which == VOL ? "Envelope from a waveform, looped" : "Vibrato speed",
                0xF7 => "Vibrato from a waveform", 0xFA => (which == VOL ? "Waveform" : "Volume") + " list: go to a line", 0xFE => "Go to a line", 0xFC => "Arpeggio (notes follow)",
                _ => char.ToUpperInvariant(s[0]) + s.Substring(1),
            };
        }

        /// <summary>Reads the list as the player does.</summary>
        public static List<SynthStep> Parse(int[] list, int which)
        {
            var o = new List<SynthStep>(); bool arp = false;
            for (int i = 0; i < list.Length;)
            {
                int b = list[i];
                if (b < 0x80) { o.Add(new SynthStep(i++, 1, b, 0, arp)); continue; }
                arp = which == WAVE && b == 0xFC;
                bool two = HasArg(which, b) && i + 1 < list.Length;
                o.Add(new SynthStep(i, two ? 2 : 1, b, two ? list[i + 1] : 0, false));
                i += two ? 2 : 1;
            }
            return o;
        }

        /// <summary>
        /// Puts bytes in place of len ones at a line.  Jumps to the lines after it, in both
        /// lists and from the hold, go with them.  False: the list would get too long.
        /// </summary>
        public static bool Edit(XmInstrument i, int which, int at, int len, params int[] bytes)
        {
            var own = which == VOL ? i.VolList : i.WaveList; var other = which == VOL ? i.WaveList : i.VolList;
            at = Math.Clamp(at, 0, own.Length); len = Math.Clamp(len, 0, own.Length - at);
            int d = bytes.Length - len;
            if (own.Length + d > MAX) return false;
            int Moved(int to) => d != 0 && to >= at + len && to <= own.Length ? to + d : to;
            int[] Fix(int[] list, int w, int op)
            {
                var c = (int[])list.Clone();
                foreach (var s in Parse(list, w)) if (s.Op == op && s.Len == 2) c[s.At + 1] = Moved(s.Arg);
                return c;
            }
            own = Fix(own, which, 0xFE);
            other = Fix(other, 1 - which, 0xFA);
            if (which == VOL && i.Hold > 0) i.Decay = Moved(i.Decay);
            var n = own.Take(at).Concat(bytes).Concat(own.Skip(at + len)).ToArray();
            if (which == VOL) { i.VolList = n; i.WaveList = other; } else { i.WaveList = n; i.VolList = other; }
            return true;
        }
    }
}

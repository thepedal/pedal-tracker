// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - FastTracker 2 and Impulse Tracker instrument settings (v2.4): the volume
// envelope, fade-out, auto-vibrato and pan of each wave.  ReBuzz saves them with the
// song through the MachineState property.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace WDE.PedalTracker
{
    /// <summary>One wave's settings.  Public and settable for the XML serializer.</summary>
    public class XmInstrument
    {
        public int   Wave { get; set; }
        /// <summary>Tick, value (0..64), tick, value, ...  Empty = no envelope.</summary>
        public int[] Envelope { get; set; } = Array.Empty<int>();
        /// <summary>Point numbers from 0; -1 = none.</summary>
        public int   Sustain { get; set; } = -1;
        public int   LoopStart { get; set; } = -1;
        public int   LoopEnd { get; set; } = -1;
        public int   Fadeout { get; set; }
        public int   VibType { get; set; }
        public int   VibSweep { get; set; }
        public int   VibDepth { get; set; }
        public int   VibRate { get; set; }
        /// <summary>Pan, 0..255, that a wave number sets; -1 = none.  Used with Pan Commands on (v2.5).</summary>
        public int   Pan { get; set; } = -1;
        /// <summary>As Envelope: 0 left, 32 no change, 64 right.</summary>
        public int[] PanEnvelope { get; set; } = Array.Empty<int>();
        public int   PanSustain { get; set; } = -1;
        public int   PanLoopStart { get; set; } = -1;
        public int   PanLoopEnd { get; set; } = -1;

        // ── Impulse Tracker (v2.6, ItInstruments.cs) ─────────────────────────
        /// <summary>1 = an Impulse Tracker instrument: used in that mode only.</summary>
        public int   It { get; set; }
        /// <summary>Waves of the same instrument share a number, for Carry.</summary>
        public int   Group { get; set; }
        /// <summary>Volume of instrument and sample, 8192 = full.</summary>
        public int   Level { get; set; } = 8192;
        /// <summary>The sustain points are loops here: last point; -1 = the same as the first.</summary>
        public int   SustainEnd { get; set; } = -1;
        public int   PanSustainEnd { get; set; } = -1;
        /// <summary>Pitch, 32 = none, 2 to a semitone; or the filter's cutoff.</summary>
        public int[] PitchEnvelope { get; set; } = Array.Empty<int>();
        public int   PitchSustain { get; set; } = -1;
        public int   PitchSustainEnd { get; set; } = -1;
        public int   PitchLoopStart { get; set; } = -1;
        public int   PitchLoopEnd { get; set; } = -1;
        public int   PitchIsFilter { get; set; }
        public int   VolCarry { get; set; }
        public int   PanCarry { get; set; }
        public int   PitchCarry { get; set; }
        /// <summary>Filter settings of a new note, 0..127; -1 = leave them.</summary>
        public int   Cutoff { get; set; } = -1;
        public int   Resonance { get; set; } = -1;
        /// <summary>The sample's sustain loop, in frames; no loop when the end is not after the start.</summary>
        public int   WaveSusStart { get; set; }
        public int   WaveSusEnd { get; set; }
        public int   WaveSusPing { get; set; }
        /// <summary>What a new note does to this one: 0 cut, 1 ring on, 2 let go, 3 fade (v2.7, Ringing.cs).</summary>
        public int   NewNote { get; set; }
        /// <summary>Ringing notes that a new one acts on: 0 none, those with the same 1 note, 2 sample, 3 instrument.</summary>
        public int   DupCheck { get; set; }
        /// <summary>What it does to them: 0 cut, 1 let go, 2 fade.</summary>
        public int   DupAction { get; set; }

        // ── OctaMED (v2.8, OctaMed.cs) ───────────────────────────────────────
        /// <summary>1 = an OctaMED sound: used in that mode only.</summary>
        public int   Med { get; set; }
        /// <summary>Ticks until the note is let go, 0 = never; then what it loses a tick, 0 = stop.
        /// Of a synth sound: the line its volume list jumps to.</summary>
        public int   Hold { get; set; }
        public int   Decay { get; set; }
        /// <summary>A synth sound's two lists, as in OctaMED, and the ticks each line lasts.</summary>
        public int[] VolList { get; set; } = Array.Empty<int>();
        public int[] WaveList { get; set; } = Array.Empty<int>();
        public int   VolSpeed { get; set; }
        public int   WaveSpeed { get; set; }
        /// <summary>Where its waveforms are in the wave: first frame, end, first frame, end, ...
        /// An end of 0: play from there as the wave itself does, with its loop or to its end.</summary>
        public int[] Shapes { get; set; } = Array.Empty<int>();

        internal bool Synth       => Shapes.Length >= 2;
        internal int  Points      => Envelope.Length / 2;
        internal int  X(int i)    => Envelope[i * 2];
        internal int  Y(int i)    => Envelope[i * 2 + 1];
        internal bool HasEnvelope => Envelope.Length >= 2;
        internal bool HasSustain  => Sustain >= 0;
        internal bool Loop        => LoopEnd >= 0;

        /// <summary>A copy that the audio thread can use without checks.</summary>
        internal XmInstrument Clean()
        {
            var e = CleanPoints(Envelope); var q = CleanPoints(PanEnvelope);
            int n = e.Length / 2, m = q.Length / 2;
            bool loop = LoopStart >= 0 && LoopEnd >= LoopStart && LoopEnd < n;
            bool panLoop = PanLoopStart >= 0 && PanLoopEnd >= PanLoopStart && PanLoopEnd < m;
            var c = CleanPoints(PitchEnvelope); int o = c.Length / 2;
            bool pitLoop = PitchLoopStart >= 0 && PitchLoopEnd >= PitchLoopStart && PitchLoopEnd < o;
            int End(int first, int last, int count) => first < 0 || first >= count ? -1 : last >= first && last < count ? last : first;
            return new XmInstrument
            {
                Wave = Wave, Envelope = e, Sustain = Sustain < n ? Math.Max(-1, Sustain) : -1,
                LoopStart = loop ? LoopStart : -1, LoopEnd = loop ? LoopEnd : -1,
                Fadeout = Math.Clamp(Fadeout, 0, 32768), VibType = Math.Clamp(VibType, 0, 3),
                VibSweep = Math.Clamp(VibSweep, 0, 255), VibDepth = Math.Clamp(VibDepth, 0, 255), VibRate = Math.Clamp(VibRate, 0, 255),
                Pan = Math.Clamp(Pan, -1, 255), PanEnvelope = q, PanSustain = PanSustain < m ? Math.Max(-1, PanSustain) : -1,
                PanLoopStart = panLoop ? PanLoopStart : -1, PanLoopEnd = panLoop ? PanLoopEnd : -1,
                It = It, Group = Group, Level = Math.Clamp(Level, 0, 8192),
                SustainEnd = End(Sustain, SustainEnd, n), PanSustainEnd = End(PanSustain, PanSustainEnd, m),
                PitchEnvelope = c, PitchSustain = PitchSustain < o ? Math.Max(-1, PitchSustain) : -1, PitchSustainEnd = End(PitchSustain, PitchSustainEnd, o),
                PitchLoopStart = pitLoop ? PitchLoopStart : -1, PitchLoopEnd = pitLoop ? PitchLoopEnd : -1, PitchIsFilter = PitchIsFilter,
                VolCarry = VolCarry, PanCarry = PanCarry, PitchCarry = PitchCarry,
                Cutoff = Math.Clamp(Cutoff, -1, 127), Resonance = Math.Clamp(Resonance, -1, 127),
                WaveSusStart = Math.Max(0, WaveSusStart), WaveSusEnd = Math.Max(0, WaveSusEnd), WaveSusPing = WaveSusPing,
                Med = Med, Hold = Math.Clamp(Hold, 0, 255), Decay = Math.Clamp(Decay, 0, 255),
                VolList = CleanList(VolList), WaveList = CleanList(WaveList), VolSpeed = Math.Clamp(VolSpeed, 0, 255), WaveSpeed = Math.Clamp(WaveSpeed, 0, 255),
                Shapes = CleanShapes(Shapes),
                NewNote = Math.Clamp(NewNote, 0, 3), DupCheck = Math.Clamp(DupCheck, 0, 3), DupAction = Math.Clamp(DupAction, 0, 2),
            };
        }

        static int[] CleanList(int[] list) => (list ?? Array.Empty<int>()).Take(256).Select(b => Math.Clamp(b, 0, 255)).ToArray();

        static int[] CleanShapes(int[] list)
        {
            var e = (list ?? Array.Empty<int>()).Take(256).ToArray();
            if (e.Length % 2 == 1) Array.Resize(ref e, e.Length - 1);
            for (int i = 0; i < e.Length; i += 2)
            {
                e[i] = Math.Max(0, e[i]);
                if (e[i + 1] <= e[i]) e[i + 1] = 0;
            }
            return e;
        }

        static int[] CleanPoints(int[] points)
        {
            var e = (points ?? Array.Empty<int>()).ToArray();
            if (e.Length % 2 == 1) Array.Resize(ref e, e.Length - 1);
            for (int i = 0; i < e.Length / 2; i++)
            {
                e[i * 2] = Math.Clamp(e[i * 2], i == 0 ? 0 : e[i * 2 - 2], 65535);
                e[i * 2 + 1] = Math.Clamp(e[i * 2 + 1], 0, 64);
            }
            return e;
        }
    }

    public class TrackerState
    {
        public List<XmInstrument> Instruments { get; set; } = new List<XmInstrument>();
        /// <summary>OctaMED's track volumes, 0..64; none = all at 64 (v2.8).</summary>
        public int[] TrackVolumes { get; set; }
    }

    public partial class PedalTrackerMachine
    {
        volatile XmInstrument[] _ftInst;        // by wave number; replaced as a whole
        int _ftCount;
        volatile int[] _trackVol;               // OctaMED mode; null = all at 64

        /// <summary>Saved with the song by ReBuzz.  Null when there is nothing to save.</summary>
        public TrackerState MachineState
        {
            get
            {
                var a = _ftInst; var t = _trackVol;
                return a == null && t == null ? null
                    : new TrackerState { Instruments = a == null ? new List<XmInstrument>() : a.Where(i => i != null).ToList(), TrackVolumes = t };
            }
            set
            {
                SetInstruments(value?.Instruments);
                var t = value?.TrackVolumes;
                _trackVol = t == null || t.Length == 0 ? null : t.Take(16).Select(x => Math.Clamp(x, 0, 64)).ToArray();
            }
        }

        partial void EnsureRinging();           // Ringing.cs; the tests build without it
        partial void KeepForUndo();             // InstrumentEdit.cs, the same

        void SetInstruments(List<XmInstrument> list)
        {
            XmInstrument[] a = null;
            int n = 0;
            foreach (var i in list ?? new List<XmInstrument>())
            {
                if (i == null || i.Wave < 1 || i.Wave > 200) continue;
                a ??= new XmInstrument[201];
                if (a[i.Wave] == null) n++;
                a[i.Wave] = i.Clean();
            }
            _ftCount = n;
            if (a != null && Array.Exists(a, i => i != null && i.It != 0)) EnsureRinging();
            _ftInst = a;
        }

        void LoadXmInstruments()
        {
            try
            {
                var d = new Microsoft.Win32.OpenFileDialog
                {
                    Filter = "FastTracker 2 modules (*.xm)|*.xm|All files (*.*)|*.*",
                    Title = "Load instrument envelopes",
                };
                if (d.ShowDialog() != true) return;
                var list = XmFile.ReadInstruments(File.ReadAllBytes(d.FileName));
                KeepForUndo();
                SetInstruments(list);
                System.Windows.MessageBox.Show(
                    $"{list.Count} instruments read, {list.Count(i => i.HasEnvelope || i.VibDepth > 0)} of them with a volume envelope or auto-vibrato.\n\n" +
                    "Instrument 1 goes with wave 1, and so on. They are saved with the song.", "Pedal Tracker");
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show("That file could not be read as an .xm module.\n\n" + ex.Message, "Pedal Tracker");
            }
        }
    }

    /// <summary>Reads the instrument settings, and nothing else, from an .xm file.</summary>
    internal static class XmFile
    {
        public static List<XmInstrument> ReadInstruments(byte[] b)
        {
            if (b.Length < 336 || System.Text.Encoding.ASCII.GetString(b, 0, 17) != "Extended Module: ")
                throw new InvalidDataException("The .xm header is missing.");
            int U16(int o) => BitConverter.ToUInt16(b, o);
            int I32(int o) => BitConverter.ToInt32(b, o);
            int Size(int o, int min)
            {
                int s = I32(o);
                if (s < min || s > b.Length - o) throw new InvalidDataException("The file is damaged or cut short.");
                return s;
            }
            if (U16(58) < 0x0104) throw new InvalidDataException("Only .xm version 1.04 is supported.");

            int patterns = U16(70), count = U16(72), p = 60 + Size(60, 20);
            for (int i = 0; i < patterns; i++) p += Size(p, 9) + U16(p + 7);

            var list = new List<XmInstrument>();
            for (int i = 1; i <= count && p + 29 <= b.Length; i++)
            {
                int size = Size(p, 29), samples = U16(p + 27), next = p + size;
                if (samples > 0)
                {
                    int head = I32(p + 29);
                    if (size >= 241)
                    {
                        int flags = b[p + 233], n = Math.Min(12, (int)b[p + 225]);
                        var x = new XmInstrument
                        {
                            Wave = i, Fadeout = U16(p + 239),
                            VibType = b[p + 235], VibSweep = b[p + 236], VibDepth = b[p + 237], VibRate = b[p + 238],
                        };
                        if ((flags & 1) != 0 && n > 0)
                        {
                            x.Envelope = new int[n * 2];
                            for (int k = 0; k < n * 2; k++) x.Envelope[k] = U16(p + 129 + k * 2);
                            if ((flags & 2) != 0) x.Sustain = b[p + 227];
                            if ((flags & 4) != 0) { x.LoopStart = b[p + 228]; x.LoopEnd = b[p + 229]; }
                        }
                        int pf = b[p + 234], pn = Math.Min(12, (int)b[p + 226]);
                        if ((pf & 1) != 0 && pn > 0)
                        {
                            x.PanEnvelope = new int[pn * 2];
                            for (int k = 0; k < pn * 2; k++) x.PanEnvelope[k] = U16(p + 177 + k * 2);
                            if ((pf & 2) != 0) x.PanSustain = b[p + 230];
                            if ((pf & 4) != 0) { x.PanLoopStart = b[p + 231]; x.PanLoopEnd = b[p + 232]; }
                        }
                        if (head >= 16 && next + 16 <= b.Length) x.Pan = b[next + 15];       // the first sample's
                        list.Add(x);
                    }
                    long data = 0;
                    for (int s = 0; s < samples; s++) data += (uint)I32(next + s * head);
                    if (next + (long)samples * head + data > b.Length + 4L) throw new InvalidDataException("The file is damaged or cut short.");
                    next += (int)(samples * head + data);
                }
                p = next;
            }
            return list;
        }
    }
}

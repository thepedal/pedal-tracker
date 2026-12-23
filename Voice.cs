// Per-track voice state for Pedal Tracker.
//
// One Voice == one tracker pattern column.  Mono per track, polyphony
// achieved by stacking columns – exactly the Matilde model.
//
// All state is kept inside arrays of fixed length (see PedalTracker.MaxVoices)
// so the audio thread never allocates.

using System.Runtime.CompilerServices;

namespace WDE.PedalTracker
{
    internal sealed class Voice
    {
        // ── Pending parameters delivered by setters, consumed by Work() ──────
        // Cmd / Arg arrays are length 2 — one slot per effect column.
        // Slot 0 is the "first" effect column, slot 1 is the second.
        public const int CMD_SLOTS = 2;

        public byte PendingNote;       // Buzz note byte; 0 = none, 255 = off
        public bool HasNewNote;        // a SetNote was called this tick
        public byte PendingVolume;     // 0..0xFE; 0xFF = no change
        public bool HasNewVolume;
        public byte PendingWave;       // 0..max wave; 0 = no change
        public bool HasNewWave;
        public byte PendingPan;        // the Pan column
        public bool HasNewPan;
        public int  ColumnPan = 128;   // its last value: where the track goes back to
        public readonly byte[] PendingCmd = new byte[CMD_SLOTS];
        public readonly byte[] PendingArg = new byte[CMD_SLOTS];
        public readonly bool[] HasNewCmd = new bool[CMD_SLOTS];

        // ── Active playback state ────────────────────────────────────────────
        public WaveSnapshot Snap;      // currently playing wave (null = silent)
        public int   ActiveWaveSlot;   // last triggered slot

        public double Pos;             // sample frame position (sub-sample)
        public double Increment;       // frames per output sample (positive)

        public bool   Active;          // voice is currently producing audio
        public bool   InLoop;          // we've reached the loop region at least once
        public bool   Wrapped;         // the loop has gone round at least once
        // Impulse Tracker: a loop that lasts until the note-off, in frames of the wave
        public bool   SusOn, SusPing;
        public int    SusStart, SusEnd;
        public bool   PendingSus, PendingSusPing;
        public int    PendingSusStart, PendingSusEnd;

        /// <summary>The loop to play now: the sustain loop while it lasts, else the wave's own.</summary>
        public void LoopOf(WaveSnapshot s, out int start, out int end, out bool loop, out bool ping)
        {
            if (SusOn && SusEnd <= s.Length) { start = SusStart + s.PadHead; end = SusEnd + s.PadHead; loop = end > start; ping = loop && SusPing; return; }
            start = s.LoopStart + s.PadHead; end = s.LoopEnd + s.PadHead;
            loop = s.Looped && end > start; ping = loop && s.PingPong;
        }
        public void TakePendingSus() { Swap = false; SusOn = PendingSus; SusPing = PendingSusPing; SusStart = PendingSusStart; SusEnd = PendingSusEnd; }
        // OctaMED synth sounds: the waveform to play once this one has gone round
        public int    Track;
        public bool   Swap;
        public int    SwapStart, SwapEnd;
        /// <summary>Go on with that waveform.  Returns the frame it starts at.</summary>
        public int TakeSwap()
        {
            Swap = false; SusOn = SwapEnd > 0; SusPing = false; SusStart = SwapStart; SusEnd = SwapEnd;
            PingPongDir = 1; Wrapped = SusOn;
            return SwapStart;
        }
        public int    PingPongDir;     // +1 forward, -1 reverse (ping-pong)

        public int    LastNoteMidi;    // last triggered MIDI note (for portamento etc)
        public float  Volume;          // 0..1 (combined wave + track volume)

        // ── Effect-command runtime state ─────────────────────────────────────
        // ActiveCmd[0] / ActiveArg[0] = first column, ActiveCmd[1] / ActiveArg[1] = second.
        // Both slots are processed every tick by RunPerTickEffects, so two
        // continuous effects (e.g. vibrato + volume slide) compose naturally.
        public readonly byte[] ActiveCmd = new byte[CMD_SLOTS];
        public readonly byte[] ActiveArg = new byte[CMD_SLOTS];
        public int    EffectSamplesAccum;   // for slides / vibrato

        // ── 04 vibrato state ─────────────────────────────────────────────────
        // BaseIncrement is the un-modulated playback increment.  Each tick the
        // vibrato LFO advances by VibratoSpeed and modulates Increment by
        // ±2^(depth_in_cents/1200).  When 04 stops, Increment is restored to
        // BaseIncrement.
        public double VibratoPhase;     // 0..1, advanced each row
        public double VibratoSpeed;     // phase units per row
        public double VibratoDepthCents; // peak swing in cents
        public double BaseIncrement;    // un-modulated pitch — restored when vibrato ends
        public bool   VibratoActive;

        // ── 03 tone portamento state ─────────────────────────────────────────
        // PortaTargetMidi is the MIDI note we're sliding TOWARD; the audible
        // pitch (CurrentMidi) advances by PortaSpeed semitones per row until
        // it reaches PortaTargetMidi.
        public int    PortaTargetMidi;
        public double CurrentMidi;      // audible pitch in MIDI (sub-semitone OK)
        public double PortaSpeedSemis;  // semitones per row (positive)
        public bool   PortaActive;

        // ── 0E sub-tick scheduling ───────────────────────────────────────────
        // ReBuzz divides each pattern row into MasterInfo.TPB ticks, and each
        // tick into MasterInfo.SamplesPerTick output samples.  These three
        // counters track sample-accurate scheduling for delayed/retriggered
        // events.  Each is decremented every Work() by the buffer length and
        // fires when it reaches zero.
        public int  NoteDelaySamples;     // 0EDx — fire pending trigger when this hits 0
        public int  NoteCutSamples;       // 0ECx — set TargetGain=0 when this hits 0
        public int  RetrigPeriodSamples;  // 0E9x — period in samples
        public int  RetrigCountdown;      // counts down to next retrig fire
        public bool RetrigActive;

        // ── Anti-click envelope ───────────────────────────────────────────────
        // CurrentGain ramps toward TargetGain at FADE_STEP per output sample.
        // Note-on  → TargetGain = 1
        // Note-off → TargetGain = 0  (Active stays true until CurrentGain
        //                              reaches zero, then Render() deactivates)
        public float  CurrentGain;
        public float  TargetGain;

        // ── Deferred retrigger state ─────────────────────────────────────────
        // When a retrigger arrives while the voice is still sounding we
        // capture all the trigger info here, set TargetGain = 0, and let
        // Render() fire the trigger inline once the fade-out reaches zero.
        public bool         HasPendingTrigger;
        public WaveSnapshot PendingSnap;
        public int          PendingMidi;
        public int          PendingPos;     // start-of-playback frame
        public double       PendingInc;     // > 0: its increment (tracker modes); 0 = from PendingMidi
        public float        PendingVol;     // its volume, used with PendingInc

        // ── ProTracker / OctaMED modes (TrackerModes.cs) ─────────────────────
        // OwnVolume: Volume already includes the wave's volume.
        public readonly TrackState Trk = new TrackState();
        public bool OwnVolume;
        public readonly float[] SeamL = new float[32], SeamR = new float[32];
        public float WaveGain(WaveSnapshot s) => OwnVolume ? 1f : s.Volume;
        public double TakePendingInc(double engineRate)
        {
            double inc = PendingInc > 0 ? PendingInc : VoiceRender.IncrementFor(PendingMidi, PendingSnap, engineRate);
            if (PendingInc > 0) Volume = PendingVol;
            PendingInc = 0;
            return inc;
        }

        // ── DAC emulation state ──────────────────────────────────────────────
        // OnDac: which path this voice is playing through right now (false =
        // the clean renderer).  The machine moves a sounding voice from one
        // path to the other with a short crossfade; XfLeft / XfLen count it.
        // DacFallback: the DAC path met a layer with no device image yet, so
        // the voice drops back to the clean path.
        public DacState Dac = new DacState();     // swapped with the shadow voice on a crossfade
        public bool  OnDac;
        public bool  DacFallback;
        public int   XfLeft, XfLen;

        /// <summary>
        /// Become a copy of another voice's playback state (not its pattern
        /// or effect state) and take over its converter state, so this voice
        /// can finish the old path while the original starts on the new one.
        /// Allocation-free.
        /// </summary>
        public void TakeOverFrom(Voice v)
        {
            Snap = v.Snap;                   Active = v.Active;
            Pos = v.Pos;                     PingPongDir = v.PingPongDir;
            Wrapped = v.Wrapped;
            Increment = v.Increment;         BaseIncrement = v.BaseIncrement;
            InLoop = v.InLoop;               Volume = v.Volume;
            LastNoteMidi = v.LastNoteMidi;   CurrentMidi = v.CurrentMidi;
            VibratoActive = v.VibratoActive; PortaActive = v.PortaActive;
            CurrentGain = v.CurrentGain;     TargetGain = v.TargetGain;
            HasPendingTrigger = v.HasPendingTrigger;
            PendingSnap = v.PendingSnap;     PendingMidi = v.PendingMidi;
            PendingPos = v.PendingPos;       PendingInc = v.PendingInc;       PendingVol = v.PendingVol;
            OwnVolume = v.OwnVolume;
            SusOn = v.SusOn; SusPing = v.SusPing; SusStart = v.SusStart; SusEnd = v.SusEnd;
            Swap = v.Swap; SwapStart = v.SwapStart; SwapEnd = v.SwapEnd;
            PendingSus = v.PendingSus; PendingSusPing = v.PendingSusPing; PendingSusStart = v.PendingSusStart; PendingSusEnd = v.PendingSusEnd;
            OnDac = v.OnDac;                 DacFallback = false;

            var d = Dac; Dac = v.Dac; v.Dac = d;
            v.Dac.NeedsReset = true;
            v.DacFallback = false;
        }

        public void Reset()
        {
            PendingNote = 0;     HasNewNote   = false;
            PendingVolume = 0xFF; HasNewVolume = false;
            PendingWave = 0;     HasNewWave   = false;
            HasNewPan = false;   ColumnPan = 128;
            for (int s = 0; s < CMD_SLOTS; s++)
            {
                PendingCmd[s] = 0; PendingArg[s] = 0; HasNewCmd[s] = false;
                ActiveCmd[s]  = 0; ActiveArg[s]  = 0;
            }

            Snap = null;
            ActiveWaveSlot = 0;
            Pos = 0; Increment = 0;
            Active = false; InLoop = false; Wrapped = false; SusOn = PendingSus = Swap = false;
            PingPongDir = 1;
            LastNoteMidi = -1;
            Volume = 1f;

            EffectSamplesAccum = 0;

            VibratoPhase = 0; VibratoSpeed = 0; VibratoDepthCents = 0;
            BaseIncrement = 0; VibratoActive = false;

            PortaTargetMidi = 0; CurrentMidi = 0;
            PortaSpeedSemis = 0; PortaActive = false;

            NoteDelaySamples = 0; NoteCutSamples = 0;
            RetrigPeriodSamples = 0; RetrigCountdown = 0;
            RetrigActive = false;

            CurrentGain = 0f; TargetGain = 0f;
            HasPendingTrigger = false;
            PendingSnap = null;
            PendingMidi = 0; PendingPos = 0; PendingInc = 0;
            Trk.Reset();
            Dac.NeedsReset = true;
            DacFallback = false;
            OnDac = false;
            XfLeft = 0; XfLen = 0;
        }
    }

    /// <summary>
    /// The per-sample render loop for a single voice.  Static so the JIT
    /// can inline it cleanly; takes the engine sample rate so the same
    /// kernel works at 44.1 / 48 / 88.2 / 96 / 192 kHz transparently.
    /// </summary>
    internal static class VoiceRender
    {
        /// <summary>
        /// Render `n` stereo samples from voice `v`, mixing into outL/outR
        /// from index `offset`.
        /// outL/outR are the L and R fields of the host's Sample[] buffer
        /// flattened to two parallel arrays for inner-loop simplicity; the
        /// caller copies them back into Sample[] after all voices are mixed.
        ///
        /// Anti-click envelope:
        ///   - CurrentGain ramps toward TargetGain at FADE_STEP per sample.
        ///   - When CurrentGain hits zero with TargetGain == 0:
        ///       * if HasPendingTrigger → fire it inline (swap snapshot,
        ///         reset position, set TargetGain back to 1, fade in).
        ///       * otherwise → deactivate the voice.
        /// </summary>
        const float FADE_STEP = 1f / 64f;     // ~1.5 ms at 44.1 kHz, ~0.7 ms at 96 kHz
        const float NEAR_ZERO = 1e-4f;

        // Optional trace hook for debugging pitch-effect / deferred-trigger
        // interactions.  Set by PedalTrackerMachine at construction time;
        // null-safe so it's free when not enabled.
        public static System.Action<string> Trace;

        public static void Render(Voice v, float[] outL, float[] outR, int n,
                                  Interp interp, double engineSampleRate, float masterGain, int offset = 0)
        {
            if (!v.Active || v.Snap == null) return;
            if (v.Increment <= 0) return;

            // ── Local copies of voice state (hot-loop locals) ─────────────────
            var snap = v.Snap;
            float[] sL = snap.L;
            float[] sR = snap.R;
            int padHead   = snap.PadHead;
            int trackEnd  = snap.Length    + padHead;
            v.LoopOf(snap, out int loopStart, out int loopEnd, out bool loop, out bool ping);

            double pos = v.Pos + padHead;
            double inc = v.Increment;
            int    dir = v.PingPongDir;
            float  amp = v.Volume * v.WaveGain(snap) * masterGain;

            // Tracker modes join the ends of a loop properly (see Seam).
            bool seam = v.OwnVolume;

            float curGain = v.CurrentGain;
            float tgtGain = v.TargetGain;

            // ── Interpolation bypass when sample-rate-conversion is identity ──
            // When inc == 1.0 (the wave is being played at exactly its native
            // rate), the read position advances by exactly 1 per sample, frac
            // stays 0, and EVERY interpolator (Linear / Cubic / B-Spline /
            // Sinc16 / Sinc32) reduces mathematically to src[i0].  The strict
            // eligibility check (no active slides, integer Pos) guarantees
            // this for the whole block — once integer pos starts integer-stepping
            // by 1, it stays integer.  Forcing the local switch dispatch to
            // Interp.None for this block elides 16-32 multiply-adds per output
            // sample on Sinc paths with bit-identical output.  Cost is zero
            // when bypass doesn't apply: one comparison, one assignment.
            Interp effectiveInterp =
                (inc == 1.0
                 && !v.PortaActive
                 && !v.VibratoActive
                 && pos == (int)pos)
                ? Interp.None
                : interp;

            for (int i = 0; i < n; i++)
            {
                // ── Envelope ramp ─────────────────────────────────────────────
                if (curGain != tgtGain)
                {
                    if (curGain < tgtGain)
                    {
                        curGain += FADE_STEP;
                        if (curGain > tgtGain) curGain = tgtGain;
                    }
                    else
                    {
                        curGain -= FADE_STEP;
                        if (curGain < tgtGain) curGain = tgtGain;
                    }
                }

                // ── Fade-out reached zero?  Fire deferred trigger or stop ────
                if (curGain <= NEAR_ZERO && tgtGain == 0f)
                {
                    if (v.HasPendingTrigger && v.PendingSnap != null)
                    {
                        Trace?.Invoke($"FIREdef midi {v.CurrentMidi:F2}->{v.PendingMidi:F2} (was active gain ramp ended)");
                        // Inline-fire the deferred trigger.
                        v.Snap          = v.PendingSnap;
                        v.LastNoteMidi  = v.PendingMidi;
                        v.CurrentMidi   = v.PendingMidi;       // re-seat for porta/vibrato
                        v.Pos           = v.PendingPos;
                        v.PingPongDir   = 1;
                        v.InLoop        = false; v.Wrapped = false;
                        v.Increment     = v.TakePendingInc(engineSampleRate);
                        v.BaseIncrement = v.Increment;          // un-modulated base for vibrato

                        v.HasPendingTrigger = false;
                        v.PendingSnap       = null;
                        v.PortaActive       = false;
                        v.VibratoActive     = false;

                        // Refresh local hot vars from new snapshot.
                        snap = v.Snap;
                        sL = snap.L; sR = snap.R;
                        padHead   = snap.PadHead;
                        trackEnd  = snap.Length    + padHead;
                        v.TakePendingSus();
                        v.LoopOf(snap, out loopStart, out loopEnd, out loop, out ping);
                        pos       = v.Pos + padHead;
                        inc       = v.Increment;
                        dir       = v.PingPongDir;
                        amp       = v.Volume * v.WaveGain(snap) * masterGain;

                        // Re-evaluate bypass for the new wave/note.  The
                        // PortaActive/VibratoActive flags were just cleared
                        // above, so we only need to recheck inc and pos.
                        effectiveInterp =
                            (inc == 1.0 && pos == (int)pos)
                            ? Interp.None
                            : interp;

                        curGain = 0f;
                        tgtGain = 1f;
                    }
                    else
                    {
                        // Genuine note-off / end-of-sample → deactivate.
                        v.Active = false;
                        curGain  = 0f;
                        break;
                    }
                }

                // ── The next waveform of an OctaMED synth sound ───────────────
                if (v.Swap && pos >= (loop ? loopEnd : trackEnd))
                {
                    pos -= loop ? loopEnd : trackEnd;
                    pos += v.TakeSwap() + padHead; dir = 1;
                    v.LoopOf(snap, out loopStart, out loopEnd, out loop, out ping);
                }

                // ── End-of-sample / loop handling ─────────────────────────────
                if (!loop)
                {
                    if (pos >= trackEnd)
                    {
                        // Wave ended without note-off – start fading out.
                        // The next iteration's "fade-out reached zero" branch
                        // either fires a pending trigger or deactivates.
                        if (tgtGain != 0f) tgtGain = 0f;
                        // Hold position so we don't read out of bounds.
                        pos = trackEnd - 1;
                    }
                }
                else if (!ping)
                {
                    while (pos >= loopEnd) { pos -= (loopEnd - loopStart); v.Wrapped = true; }
                    v.InLoop = true;
                }
                else
                {
                    if (dir > 0 && pos >= loopEnd)
                    {
                        pos = loopEnd - (pos - loopEnd) - (seam ? 1 : 0);
                        dir = -1;
                        v.Wrapped = true;
                    }
                    else if (dir < 0 && pos <= loopStart)
                    {
                        pos = loopStart + (loopStart - pos);
                        dir = 1;
                    }
                    v.InLoop = true;
                }

                // ── Interpolation ─────────────────────────────────────────────
                int    i0   = (int)pos;
                float  frac = (float)(pos - i0);

                float l, r;
                if (seam && loop && effectiveInterp != Interp.None && NearSeam(v, i0, loopStart, loopEnd))
                    Seam(v, sL, sR, i0, frac, effectiveInterp, loopStart, loopEnd, ping, out l, out r);
                else switch (effectiveInterp)
                {
                    case Interp.None:
                        l = Interpolation.None(sL, i0);
                        r = Interpolation.None(sR, i0);
                        break;
                    case Interp.Linear:
                        l = Interpolation.Linear(sL, i0, frac);
                        r = Interpolation.Linear(sR, i0, frac);
                        break;
                    case Interp.Cubic:
                        l = Interpolation.Cubic(sL, i0, frac);
                        r = Interpolation.Cubic(sR, i0, frac);
                        break;
                    case Interp.BSpline:
                        l = Interpolation.BSpline(sL, i0, frac);
                        r = Interpolation.BSpline(sR, i0, frac);
                        break;
                    case Interp.Sinc16:
                        l = Interpolation.Sinc16(sL, i0, frac);
                        r = Interpolation.Sinc16(sR, i0, frac);
                        break;
                    default: // Sinc32
                        l = Interpolation.Sinc32(sL, i0, frac);
                        r = Interpolation.Sinc32(sR, i0, frac);
                        break;
                }

                outL[offset + i] += l * amp * curGain;
                outR[offset + i] += r * amp * curGain;

                pos += inc * dir;
            }

            // ── Write back state ─────────────────────────────────────────────
            v.Pos         = pos - padHead;
            v.PingPongDir = dir;
            v.CurrentGain = curGain;
            v.TargetGain  = tgtGain;
        }

        // ── Loop seams (tracker modes) ───────────────────────────────────────
        // Interpolating near the end of a loop needs the points that come next
        // in the loop, not the ones stored after it (often silence).  Matilde
        // mode reads the stored ones, as it always has.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool NearSeam(Voice v, int i0, int loopStart, int loopEnd)
            => i0 + 16 >= loopEnd || (v.Wrapped && i0 - 15 < loopStart);

        internal static void Seam(Voice v, float[] sL, float[] sR, int i0, float frac, Interp interp,
                                  int loopStart, int loopEnd, bool ping, out float l, out float r)
        {
            float[] a = v.SeamL, b = v.SeamR;
            int len = loopEnd - loopStart;
            for (int j = 0; j < 32; j++)
            {
                int x = i0 - 15 + j;
                // A ping-pong loop plays its last point twice and its first once.
                while (x >= loopEnd || (x < loopStart && v.Wrapped))
                {
                    if (!ping) x += x < loopStart ? len : -len;
                    else if (len == 1) x = loopStart;
                    else x = x < loopStart ? 2 * loopStart - x : 2 * loopEnd - 1 - x;
                    if (x < loopStart && !v.Wrapped) break;
                }
                if (x < 0) x = 0;
                a[j] = sL[x]; b[j] = sR[x];
            }
            switch (interp)
            {
                case Interp.Linear:  l = Interpolation.Linear(a, 15, frac);  r = Interpolation.Linear(b, 15, frac);  break;
                case Interp.Cubic:   l = Interpolation.Cubic(a, 15, frac);   r = Interpolation.Cubic(b, 15, frac);   break;
                case Interp.BSpline: l = Interpolation.BSpline(a, 15, frac); r = Interpolation.BSpline(b, 15, frac); break;
                case Interp.Sinc16:  l = Interpolation.Sinc16(a, 15, frac);  r = Interpolation.Sinc16(b, 15, frac);  break;
                default:             l = Interpolation.Sinc32(a, 15, frac);  r = Interpolation.Sinc32(b, 15, frac);  break;
            }
        }

        /// <summary>
        /// Compute the per-output-sample increment for a given MIDI note,
        /// taking into account the wave's root note, source rate and the
        /// engine's current rate.  All three rates can differ – e.g. a
        /// 96 kHz source playing at C-5 (one octave up) on a 48 kHz engine
        /// gives an increment of (96000 / 48000) × 2 = 4.0.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double IncrementFor(int midiNote, WaveSnapshot snap, double engineRate)
        {
            // Ratio of pitches: 2^((note - root) / 12)
            int    noteDelta = midiNote - snap.RootNote;
            double pitchRatio = System.Math.Pow(2.0, noteDelta / 12.0);

            // Sample-rate ratio: source frames per output frame
            double srRatio = (double)snap.SampleRate / engineRate;

            return pitchRatio * srRatio;
        }

        /// <summary>
        /// Sub-semitone variant — used by portamento (which slides through
        /// fractional MIDI) and vibrato (which modulates around an integer).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static double IncrementFor(double midiNote, WaveSnapshot snap, double engineRate)
        {
            double noteDelta  = midiNote - snap.RootNote;
            double pitchRatio = System.Math.Pow(2.0, noteDelta / 12.0);
            double srRatio    = (double)snap.SampleRate / engineRate;
            return pitchRatio * srRatio;
        }
    }

    /// <summary>Per-track state of the tracker modes.</summary>
    internal sealed class TrackState
    {
        public int    Vol, TempVol;          // 0..64; TempVol >= 0 replaces Vol for one tick (tremolo)
        public float  Gain;                  // wave volumes above 100 %
        public double Per, NotePer, Target;  // period now, as triggered, and the portamento target (0 = none)
        public double ArpPer, Bend;          // this tick's arpeggio period and vibrato offset
        public double BendArp, BendVib;      // OctaMED: the parts of Bend
        public int    Fold, FoldTry;         // see PeriodOf
        public int    NoteMidi, Fine, StartPos, Offset;
        public int    PortaSpeed;
        public int    VibPos, VibSpeed, VibDepth, VibWave, VibShift;
        public int    TremPos, TremSpeed, TremDepth, TremWave;
        public int    DelayTick, RetrigTicks;
        public bool   DelayRetrig, DelayNote;
        // Scream Tracker 3
        public int    Mem, OffMem;           // memory shared by most commands; Oxx memory
        public int    C2;                    // S2x sample rate at C-4, 0 = the wave's own
        public int    DelayVol;              // volume that arrives with a delayed row, -1 = none
        public int    RetrigCnt;             // ticks since Qxy last played the note
        public int    TremorCnt; public bool TremorOn;
        // Impulse Tracker
        public readonly int[] ItMem = new int[27];   // last argument of each command, by letter
        public int    ChanVol;               // Mxx, 0..64
        public bool   Gliss;                 // S11: portamento in semitones
        public bool   RowNote;               // this row has a note
        public int    Cutoff, Resonance;     // Zxx: 0..127; 127 and 0 = filter off
        public bool   FltDirty;              // coefficients need working out
        public double FltA, FltB, FltC, FltL1, FltL2, FltR1, FltR2;
        // FastTracker 2
        public readonly int[] FtMem = new int[40];   // last argument of each command that has a memory
        public int    FtNote, FtVc;          // this row's note and volume column (-1 = empty)
        public bool   FtIns;                 // this row has a wave number
        public int    DefVol;                // volume of the wave that is playing
        public XmInstrument Ins;             // its envelope and so on, or null
        public bool   KeyOff;
        public double OutPer;                // the period and volume that are heard
        public int    OutVol;
        public WaveSnapshot FtSnap;          // the wave of the last note, and the finetune it had
        public int    FtFine, FtVk, PortaDir;
        public bool   FtArp, FtVib;          // the last row had an arpeggio / vibrato command
        public double NoteSemi;              // the note, in semitones above C-4 at 8363 Hz
        public int    FadeVol, FadeSpeed;
        public int    EnvTick, EnvPos, EnvAmp, EnvStep;
        public int    AvPos, AvAmp, AvSweep; // auto-vibrato
        public float  VolTo, VolStep;        // volume ramp
        public int    VolLeft;               // samples left of its current step
        public int    InitHold, InitDecay, HoldLeft, Decay, Fade;
        // OctaMED synth sounds (OctaMed.cs); [0] is the volume list, [1] the waveform list
        public bool   KeepHold;              // command 38: the hold doesn't run on this row
        public bool   SynOn, SynFresh;
        public readonly int[] SynPos = new int[2], SynSpeed = new int[2], SynCount = new int[2], SynWait = new int[2];
        public int    SynVol, SynVolStep, SynPer, SynPerStep, SynShape;
        public int    SynEnv, SynEnvPos, SynArp, SynArpPos, SynVibPos, SynVibSpeed, SynVibDepth, SynVibShape;
        public bool   SynEnvLoop;
        // Impulse Tracker instruments (ItInstruments.cs); EnvPos, PanPos, FadeVol, KeyOff and Av* are shared
        public bool   HardCut, Fading, OffNow, SusArm, EnvHold, PanHold, PitHold;
        public int    PitPos;
        public int    NewNote;               // what the next note does to this one
        public int    SndMidi, SndWave, SndFine;     // the note that is playing
        public bool   RungOn;                // the last note has just left the track
        public double FltEnv;                // the filter envelope, 0..64; 64 = none
        // Pan (Panning.cs): 0..256, 128 = centre
        public int    Pan, OutPan;           // as set, and as heard (panbrello, envelope)
        public int    RowPan;                // this row's Pan column, -1 = none
        public float  PanL, PanR;            // gains now, on their way to OutPan's
        public bool   PanFresh;              // a note has just started: no ramp
        public int    DefPan;                // FastTracker 2: pan of the instrument that is playing, -1 = none
        public int    BrelloPos, BrelloSpeed, BrelloDepth, BrelloWave, Brello;
        public int    PanTick, PanPos, PanAmp, PanStep;

        public TrackState() => Reset();

        /// <summary>What a note needs to ring on by itself (Ringing.cs).</summary>
        public void RingFrom(TrackState k)
        {
            Reset();
            Vol = k.Vol; ChanVol = k.ChanVol; Gain = k.Gain; Per = k.Per; NotePer = k.NotePer; Fold = k.Fold; NoteMidi = k.NoteMidi;
            Ins = k.Ins; KeyOff = k.KeyOff; OffNow = k.OffNow; Fading = k.Fading; SusArm = k.SusArm; FadeVol = k.FadeVol;
            EnvPos = k.EnvPos; PanPos = k.PanPos; PitPos = k.PitPos; EnvHold = k.EnvHold; PanHold = k.PanHold; PitHold = k.PitHold;
            AvPos = k.AvPos; AvAmp = k.AvAmp; VolTo = k.VolTo; VolStep = k.VolStep; VolLeft = k.VolLeft;
            Cutoff = k.Cutoff; Resonance = k.Resonance; FltEnv = k.FltEnv; FltDirty = true;
            FltL1 = k.FltL1; FltL2 = k.FltL2; FltR1 = k.FltR1; FltR2 = k.FltR2;
            Pan = k.Pan; OutPan = k.OutPan; PanL = k.PanL; PanR = k.PanR; PanFresh = k.PanFresh;
            NewNote = k.NewNote; SndMidi = k.SndMidi; SndWave = k.SndWave;
        }

        public void Reset()
        {
            Vol = 64; TempVol = -1; Gain = 1f;
            Per = NotePer = Target = ArpPer = Bend = BendArp = BendVib = 0;
            Fold = FoldTry = 0; NoteMidi = -1; Fine = StartPos = Offset = 0; PortaSpeed = 0;
            VibPos = VibSpeed = VibDepth = VibWave = 0; VibShift = 5;
            TremPos = TremSpeed = TremDepth = TremWave = 0;
            DelayTick = -1; RetrigTicks = 0; DelayRetrig = DelayNote = false;
            Mem = OffMem = C2 = RetrigCnt = TremorCnt = 0; TremorOn = false; DelayVol = -1;
            System.Array.Clear(ItMem); ChanVol = 64; Gliss = RowNote = false;
            Cutoff = 127; Resonance = 0; FltDirty = false; FltL1 = FltL2 = FltR1 = FltR2 = 0;
            System.Array.Clear(FtMem); FtNote = 0; FtVc = -1; FtIns = KeyOff = FtArp = FtVib = false; NoteSemi = OutPer = 0; OutVol = 64; FtSnap = null; FtFine = 999; FtVk = PortaDir = 0; DefVol = 64; Ins = null;
            FadeVol = 32768; FadeSpeed = 0; EnvTick = 0xFFFF; EnvPos = EnvAmp = EnvStep = 0; AvPos = AvAmp = AvSweep = 0; VolTo = 1f; VolStep = 0; VolLeft = 0;
            NewNote = 0; SndMidi = SndWave = SndFine = 0; RungOn = false;
            InitHold = InitDecay = Decay = Fade = 0; HoldLeft = -1;
            Pan = OutPan = 128; RowPan = DefPan = -1; PanL = PanR = 1f; PanFresh = false;
            BrelloPos = BrelloSpeed = BrelloDepth = BrelloWave = Brello = 0; PanTick = 0xFFFF; PanPos = PanAmp = PanStep = 0;
            KeepHold = SynOn = SynFresh = false;
            HardCut = Fading = OffNow = SusArm = EnvHold = PanHold = PitHold = false; PitPos = 0; FltEnv = 64;
        }
    }
}

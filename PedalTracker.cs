// Pedal Tracker — managed generator machine for ReBuzz.
// A modern, .NET-based reimagining of the BTDSys Matilde tracker.
//
// One pattern column per voice (Matilde model).  Polyphony is achieved
// by adding tracks.  All sample bit depths and sample rates supported
// by the ReBuzz wavetable are accepted; everything is converted to
// 32-bit float on load and rendered through the interpolator selected
// at the bottom of the global parameters list (or via right-click ▸
// Interpolation Quality).
//
// Build:
//   dotnet build PedalTracker.csproj -c Release
// Output:
//   <BuzzDir>\Gear\Generators\Pedal Tracker.NET.dll
//
// Implemented effect commands:
//   01/02 pitch slides, 03 tone portamento, 04 vibrato,
//   09 sample offset, 0A volume slide, 0C set volume,
//   0E1x/0E2x fine pitch slides, 0E9x retrigger,
//   0EAx/0EBx fine volume slides, 0ECx note cut, 0EDx note delay.

using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Buzz.MachineInterface;
using BuzzGUI.Interfaces;

namespace WDE.PedalTracker
{
    // ─────────────────────────────────────────────────────────────────────────
    //  Machine declaration
    //  - 1 stereo output, 0 inputs (generator)
    //  - MaxTracks defines the upper bound on pattern columns
    //  - The parameter declaration below establishes the per-track schema
    // ─────────────────────────────────────────────────────────────────────────
    [MachineDecl(
        Name        = "Pedal Tracker",
        ShortName   = "PdlTrk",
        Author      = "WDE",
        MaxTracks   = MAX_VOICES,
        InputCount  = 0,
        OutputCount = 1)]
    public class PedalTrackerMachine : IBuzzMachine, INotifyPropertyChanged
    {
        // ── Constants ────────────────────────────────────────────────────────
        public const int MAX_VOICES = 16;        // matches Matilde's track limit
        const   int     MAX_WAVE   = 200;        // ReBuzz wavetable max slot

        // ── Host & cached IBuzz reference ────────────────────────────────────
        readonly IBuzzMachineHost host;
        IBuzz Buzz => host?.Machine?.Graph?.Buzz;

        // ── Voice pool (per-track state) ─────────────────────────────────────
        readonly Voice[] _voices;

        // ── Wave cache: slot -> array of layer snapshots, sorted by RootNote ─
        // Built on UI thread / setters; read on audio thread via reference
        // load (atomic for reference types in .NET).
        readonly ConcurrentDictionary<int, WaveSnapshot[]> _waveCache =
            new ConcurrentDictionary<int, WaveSnapshot[]>();

        // ── Auto-invalidation subscriptions ──────────────────────────────────
        // We hook IWave.PropertyChanged on each cached wave so edits to
        // the wave (loop points, volume, name, etc) clear the cache entry.
        // Re-snapshotting happens lazily on the next access.
        readonly object _subLock = new object();
        readonly Dictionary<int, (IWave wave, PropertyChangedEventHandler handler)> _waveSubs =
            new Dictionary<int, (IWave, PropertyChangedEventHandler)>();

        // ── Multi-track simultaneous-note workaround (notes §14) ─────────────
        IParameter _ownNoteParam;
        ConcurrentDictionary<int, int> _ownNotePValues;

        // ── Per-tick gating (for effect-command processing only) ─────────────
        // Effects fire once per pattern row at the tick edge; missing an edge
        // isn't fatal (the next row will fire) so this is safe.  Parameter
        // application runs every Work() instead and uses one-shot HasNew flags.
        int _prevPosInTick = int.MaxValue;

        // ── Diagnostics ──────────────────────────────────────────────────────
        long _workCalls;
        long _activeRenders;
        long _setNoteCalls;
        long _setWaveCalls;
        long _triggerSuccess;
        long _triggerFailNoSlot;
        long _triggerFailNoSnap;
        string _lastSnapshotResult = "(none yet)";
        string _lastTriggerResult  = "(none yet)";

        // ── Audio scratch buffers (allocated once) ──────────────────────────
        readonly float[] _mixL = new float[8192];
        readonly float[] _mixR = new float[8192];

        // ── Engine sample-rate snapshot (re-read in Work()) ─────────────────
        double _engineRate = 44100.0;

        // ── Constructor ──────────────────────────────────────────────────────
        public PedalTrackerMachine(IBuzzMachineHost host)
        {
            this.host = host;
            _voices = new Voice[MAX_VOICES];
            for (int i = 0; i < MAX_VOICES; i++) _voices[i] = new Voice();

            // Precompute sinc tables eagerly on the construction thread.
            // This avoids any chance of the audio thread waiting on table
            // construction during the very first Work() call.
            Interpolation.EnsureSinc16();
            Interpolation.EnsureSinc32();
        }

        // ── Finalizer ────────────────────────────────────────────────────────
        // Unhook every PropertyChanged subscription when the machine is
        // collected.  Without this, deleting and recreating the machine
        // repeatedly leaves dangling delegates pinning IWave instances.
        ~PedalTrackerMachine()
        {
            try { ClearWaveCache(); } catch { }
        }

        // =====================================================================
        // Global parameters
        // =====================================================================

        // Master output gain.  Stored 0..0xFFFE; 0x8000 == unity.
        // Named "Master" rather than "Volume" so it doesn't collide with
        // the per-track Volume parameter in pattern-editor headers.
        [ParameterDecl(
            Name        = "Master",
            Description = "Master output volume (0x8000 = unity)",
            MinValue    = 0,
            MaxValue    = 0xFFFE,
            DefValue    = 0x8000)]
        public int MasterParam { get; set; } = 0x8000;

        // Interpolation method as a global parameter so it persists with the
        // song.  Also exposed via the right-click ▸ Interpolation Quality menu.
        [ParameterDecl(
            Name              = "Interpolation",
            Description       = "Sample interpolation algorithm",
            ValueDescriptions = new[] { "None", "Linear", "Cubic", "B-Spline", "Sinc 16", "Sinc 32" },
            DefValue          = (int)Interp.Cubic)]
        public int InterpParam { get; set; } = (int)Interp.Cubic;

        // =====================================================================
        // Track parameters (one set per voice / pattern column)
        // =====================================================================
        //
        // ReBuzz infers each parameter's type from the C# parameter type of
        // the *setter*:
        //   Note  → ParameterType.Note   (piano keyboard input)
        //   int   → Byte / Word          (with IsWaveNumber for wave selectors)
        //   bool  → Switch
        //
        // The order in which setters appear here is the order in which
        // ReBuzz lists them in the pattern editor (left to right).

        // 1) Note column
        [ParameterDecl(
            Name        = "Note",
            Description = "Note to play (NOTE-OFF stops the voice)")]
        public void SetNote(Note value, int track)
        {
            if ((uint)track >= MAX_VOICES) return;
            _setNoteCalls++;
            var v = _voices[track];
            v.PendingNote = value.Value;
            v.HasNewNote  = true;

            // Multi-track simultaneous-note workaround — see notes §14.
            // When several pattern tracks fire on the same row, only the
            // last call's track index survives in parametersChanged.  We
            // poll the raw pvalues here to recover the others.
            PollSiblingNotes(track);
        }

        // 2) Wave selector (byte; IsWaveNumber gives the W## ↑↓ behaviour)
        [ParameterDecl(
            Name         = "Wave",
            Description  = "Wavetable slot to play",
            MinValue     = 0,
            MaxValue     = MAX_WAVE,
            DefValue     = 0,
            IsWaveNumber = true)]
        public void SetWave(int value, int track)
        {
            if ((uint)track >= MAX_VOICES) return;
            // 0 = no change, otherwise wave slot number (1-based)
            if (value == 0 || value == 255) return;
            _setWaveCalls++;
            var v = _voices[track];
            v.PendingWave = (byte)value;
            v.HasNewWave  = true;

            // Pre-snapshot the wave on the calling thread (still safe – the
            // pattern-engine setter call runs before audio Work).  Subsequent
            // audio-thread usage is just a reference read.
            EnsureWaveSnapshots(value);
        }

        // 3) Volume (0..0xFE; 0xFF = no change)
        [ParameterDecl(
            Name        = "Volume",
            Description = "Track volume (0x80 = unity)",
            MinValue    = 0,
            MaxValue    = 0xFE,
            DefValue    = 0x80)]
        public void SetTrackVolume(int value, int track)
        {
            if ((uint)track >= MAX_VOICES) return;
            if (value == 0xFF) return;       // no change
            var v = _voices[track];
            v.PendingVolume = (byte)value;
            v.HasNewVolume  = true;
        }

        // 4) Effect command (0..0xFE)
        [ParameterDecl(
            Name        = "Cmd",
            Description = "Effect command (Matilde-style)",
            MinValue    = 0,
            MaxValue    = 0xFE,
            DefValue    = 0)]
        public void SetCmd(int value, int track)
        {
            if ((uint)track >= MAX_VOICES) return;
            if (value == 0xFF) return;
            var v = _voices[track];
            v.PendingCmd = (byte)value;
            v.HasNewCmd  = true;
        }

        // 5) Effect argument (0..0xFE)
        [ParameterDecl(
            Name        = "Arg",
            Description = "Effect command argument",
            MinValue    = 0,
            MaxValue    = 0xFE,
            DefValue    = 0)]
        public void SetArg(int value, int track)
        {
            if ((uint)track >= MAX_VOICES) return;
            if (value == 0xFF) return;
            var v = _voices[track];
            v.PendingArg = (byte)value;
            v.HasNewCmd  = true;
        }

        // =====================================================================
        // DescribeValue — populates the second status-bar panel when a
        // parameter cell is selected in the pattern editor.
        // =====================================================================
        // Discovered by ReBuzz via reflection (ManagedMachineHost.cs line 255):
        //   DescribeValueFunction = GetMethod(typeof(DescribeValueDelegate),
        //                                     "DescribeValue");
        // Signature must be exactly:  string DescribeValue(IParameter, int)
        // Return null to fall back to the default ParameterDecl ValueDescriptions.
        public string DescribeValue(IParameter parameter, int value)
        {
            if (parameter == null) return null;

            // Match by parameter name — robust against parameter-order changes.
            switch (parameter.Name)
            {
                case "Cmd":
                    return DescribeCmd(value);

                case "Arg":
                    // Two presentations: hex byte AND, where the upper / lower
                    // nibbles have meaning (vibrato, volume slide), the broken-
                    // out nibbles too.
                    int hi = (value >> 4) & 0xF;
                    int lo =  value       & 0xF;
                    return string.Format("{0:X2}  (hi {1:X} / lo {2:X})", value, hi, lo);

                case "Wave":
                    if (value == 0) return "(no change)";
                    // Try to look up the wave name in the cache for a friendlier
                    // display.  This runs on UI thread (parameter window or
                    // pattern editor selection) so it's safe to do a dictionary
                    // probe.
                    WaveSnapshot[] arr;
                    if (_waveCache.TryGetValue(value, out arr) && arr != null && arr.Length > 0)
                        return string.Format("{0:X2}  {1}", value, arr[0].Name);
                    return string.Format("{0:X2}", value);

                case "Volume":
                    // Track volume — 0x80 = unity, 0x00 = silent.
                    if (value == 0xFF) return "(no change)";
                    if (value == 0x00) return "00  (silent)";
                    if (value == 0x80) return "80  (unity)";
                    double db = 20.0 * System.Math.Log10(value / 128.0);
                    return string.Format("{0:X2}  ({1:+0.0;-0.0;0.0} dB)", value, db);

                case "Master":
                    // Global Master volume — 0x8000 = unity.
                    if (value == 0x8000) return "8000  (unity, 0.0 dB)";
                    if (value == 0)      return "0000  (silent)";
                    double mdb = 20.0 * System.Math.Log10(value / 32768.0);
                    return string.Format("{0:X4}  ({1:+0.0;-0.0;0.0} dB)", value, mdb);

                case "Interpolation":
                    if (value >= 0 && value < Interpolation.InterpNames.Length)
                        return Interpolation.InterpNames[value];
                    return null;
            }

            // Note column and anything else we haven't customized — fall back to
            // ReBuzz's default formatting.
            return null;
        }

        // Map a tracker effect command number to a human-readable label.
        // Pattern: "code  Name" so the hex stays visible alongside the meaning.
        static string DescribeCmd(int cmd)
        {
            switch (cmd)
            {
                case 0x00: return "00  (none)";
                case 0x01: return "01  Slide pitch up";
                case 0x02: return "02  Slide pitch down";
                case 0x03: return "03  Tone portamento";
                case 0x04: return "04  Vibrato";
                case 0x09: return "09  Sample offset";
                case 0x0A: return "0A  Volume slide";
                case 0x0C: return "0C  Set volume";
                case 0x0E: return "0E  Extended (1x/2x fine pitch, Ax/Bx fine vol, " +
                                  "9x retrig, Cx cut, Dx delay)";
                default:
                    return string.Format("{0:X2}  (unassigned)", cmd);
            }
        }

        // =====================================================================
        // Audio – Work()
        // =====================================================================
        // Generator signature: bool Work(Sample[] output, int n, WorkModes mode)
        // (no input array – generators have no audio input)
        public bool Work(Sample[] output, int n, WorkModes mode)
        {
            if (output == null || n <= 0) return false;
            _workCalls++;

            // Sample rate may change at runtime if the user changes audio driver
            int sr = host?.MasterInfo?.SamplesPerSec ?? 0;
            if (sr > 0) _engineRate = sr;

            // Consume any pending parameter changes from setters.  The HasNew*
            // flags are already one-shot (set in SetXxx, cleared on consume),
            // so calling this every Work() is harmless — and avoids missing
            // a note if the very first Work() of a play cycle happens not to
            // align with a fresh tick boundary.
            ApplyPendingParameters();

            // Pattern-tick edge → run continuous effect-command processors
            // exactly once per row (slides, volume slide, etc).
            int pit = host?.MasterInfo?.PosInTick ?? 0;
            if (pit < _prevPosInTick) RunPerTickEffects();
            _prevPosInTick = pit;

            // ── 0E sub-tick scheduling ────────────────────────────────────────
            // Every Work() we decrement each voice's per-sample countdowns and
            // fire the corresponding event when one hits zero.  Sample-accurate
            // even when the audio buffer crosses a tick boundary mid-block.
            ProcessSubTickSchedules(n);

            // Resize scratch buffers if needed (rare: very large audio block)
            float[] mixL = _mixL, mixR = _mixR;
            if (n > mixL.Length) { mixL = new float[n]; mixR = new float[n]; }
            Array.Clear(mixL, 0, n);
            Array.Clear(mixR, 0, n);

            // Render every active voice
            Interp interp  = ClampInterp(InterpParam);
            float  master  = MasterParam / 32768f;     // 0x8000 → 1.0

            bool anyActive = false;
            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];
                if (!v.Active) continue;
                anyActive = true;
                VoiceRender.Render(v, mixL, mixR, n, interp, _engineRate, master);
            }

            // ReBuzz Sample is ±32768 floats — we render in normalised
            // ±1.0 then scale back at the end.
            const float OUT_SCALE = 32768f;
            for (int i = 0; i < n; i++)
            {
                output[i].L = mixL[i] * OUT_SCALE;
                output[i].R = mixR[i] * OUT_SCALE;
            }

            if (anyActive) _activeRenders++;

            // Returning false when silent lets ReBuzz skip downstream effects
            return anyActive;
        }

        // =====================================================================
        // Pending-parameter application
        // =====================================================================
        //
        // Setters store values into voice.Pending*; this routine consumes
        // them.  Each HasNew* flag is one-shot — set by the setter, cleared
        // here — so calling this every Work() is correct and the natural
        // place to also handle deferred startup work like the wave snapshot.
        void ApplyPendingParameters()
        {
            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];

                // ── Wave change (without triggering) ─────────────────────────
                if (v.HasNewWave)
                {
                    v.HasNewWave = false;
                    v.ActiveWaveSlot = v.PendingWave;
                    // Snapshot if we don't already have it cached
                    EnsureWaveSnapshots(v.PendingWave);
                }

                // ── Volume change (immediate) ────────────────────────────────
                if (v.HasNewVolume)
                {
                    v.HasNewVolume = false;
                    v.Volume       = v.PendingVolume / 128f;     // 0x80 = unity
                }

                // ── Effect command latched (consumed in Work as needed) ──────
                if (v.HasNewCmd)
                {
                    v.HasNewCmd  = false;
                    v.ActiveCmd  = v.PendingCmd;
                    v.ActiveArg  = v.PendingArg;
                    // (Future: dispatch one-shot commands here)
                }

                // ── Note ─────────────────────────────────────────────────────
                if (v.HasNewNote)
                {
                    v.HasNewNote = false;
                    byte nb = v.PendingNote;
                    if (nb == 0)        { /* no note */ }
                    else if (nb == 0xFF)
                    {
                        // Note-off: trigger envelope fade-out.  The voice
                        // deactivates inside Render() once CurrentGain == 0.
                        v.TargetGain        = 0f;
                        v.HasPendingTrigger = false;
                        v.PendingSnap       = null;
                    }
                    else                  TriggerNote(v, nb);
                }
            }
        }

        // =====================================================================
        // Note triggering
        // =====================================================================
        void TriggerNote(Voice v, byte buzzNote)
        {
            // Use whatever wave slot was last selected on this track (or
            // the last triggered one if the new pattern row didn't change it).
            int slot = v.ActiveWaveSlot;
            if (slot <= 0)
            {
                _triggerFailNoSlot++;
                _lastTriggerResult = string.Format(
                    "FAIL: note {0:X2} on a track with no Wave assigned " +
                    "(put a wave number in the W column)", buzzNote);
                return;
            }

            WaveSnapshot[] layers;
            if (!_waveCache.TryGetValue(slot, out layers) || layers == null || layers.Length == 0)
            {
                layers = EnsureWaveSnapshots(slot);
                if (layers == null || layers.Length == 0)
                {
                    _triggerFailNoSnap++;
                    _lastTriggerResult = string.Format(
                        "FAIL: note {0:X2} for wave slot {1}, snapshot unavailable. " +
                        "Last snapshot result: {2}", buzzNote, slot, _lastSnapshotResult);
                    return;
                }
            }

            int midi = MidiFromBuzzNote(buzzNote);

            // ── 03 tone portamento intercept ─────────────────────────────────
            // When 03 is the active command AND the voice is already playing,
            // the note becomes the slide TARGET — no retrigger, no envelope
            // restart.  03 with no active voice falls through to normal trigger.
            if (v.ActiveCmd == 0x03 && v.Active && v.CurrentGain > 1e-3f && v.Snap != null)
            {
                v.PortaTargetMidi = midi;
                // ActiveArg of 0 keeps the previous slide speed (Matilde convention)
                if (v.ActiveArg > 0)
                    v.PortaSpeedSemis = v.ActiveArg / 16.0;
                else if (v.PortaSpeedSemis <= 0)
                    v.PortaSpeedSemis = 1.0 / 16.0;     // sane default
                v.PortaActive = true;
                _triggerSuccess++;
                _lastTriggerResult = string.Format(
                    "OK (portamento): target MIDI {0} speed {1:F3} semi/row",
                    midi, v.PortaSpeedSemis);
                return;
            }

            var snap = WavetableAccess.PickLayerForNote(layers, midi);
            if (snap == null)
            {
                _triggerFailNoSnap++;
                _lastTriggerResult = string.Format(
                    "FAIL: note {0:X2} – no playable layer for slot {1}",
                    buzzNote, slot);
                return;
            }

            // Effect 09xx — sample offset (one-shot, consume).
            double startPos = 0;
            if (v.ActiveCmd == 0x09)
            {
                startPos = v.ActiveArg * 256.0;
                if (startPos >= snap.Length) startPos = snap.Length - 1;
                if (startPos < 0)            startPos = 0;
                v.ActiveCmd = 0;
                v.ActiveArg = 0;
            }

            double newIncrement = VoiceRender.IncrementFor(midi, snap, _engineRate);

            // ── 0EDx note-delay intercept ─────────────────────────────────────
            // Defer the trigger by x ticks.  We schedule via NoteDelaySamples,
            // which Work() decrements every buffer; when it reaches zero the
            // pending-trigger machinery fires the note.
            if (v.ActiveCmd == 0x0E && (v.ActiveArg & 0xF0) == 0xD0)
            {
                int delayTicks = v.ActiveArg & 0x0F;
                int spt = host?.MasterInfo?.SamplesPerTick ?? 0;
                if (delayTicks > 0 && spt > 0)
                {
                    v.HasPendingTrigger  = true;
                    v.PendingSnap        = snap;
                    v.PendingMidi        = midi;
                    v.PendingPos         = (int)startPos;
                    v.NoteDelaySamples   = delayTicks * spt;
                    v.TargetGain         = 0f;       // silence any current voice while we wait
                    v.ActiveCmd = 0; v.ActiveArg = 0;
                    _triggerSuccess++;
                    _lastTriggerResult = string.Format(
                        "OK (delay {0}t): note {1:X2} wave {2}", delayTicks, buzzNote, slot);
                    return;
                }
                // delayTicks == 0 falls through to immediate trigger.
                v.ActiveCmd = 0; v.ActiveArg = 0;
            }

            // ── 0E9x retrigger setup ──────────────────────────────────────────
            // Latch retrigger period; the actual first trigger still happens
            // immediately via the normal path below, then RetrigCountdown
            // re-fires every x ticks.
            if (v.ActiveCmd == 0x0E && (v.ActiveArg & 0xF0) == 0x90)
            {
                int periodTicks = v.ActiveArg & 0x0F;
                int spt = host?.MasterInfo?.SamplesPerTick ?? 0;
                if (periodTicks > 0 && spt > 0)
                {
                    v.RetrigPeriodSamples = periodTicks * spt;
                    v.RetrigCountdown     = v.RetrigPeriodSamples;
                    v.RetrigActive        = true;
                }
                v.ActiveCmd = 0; v.ActiveArg = 0;
            }
            else if (v.ActiveCmd != 0x0E)
            {
                // Any non-0E command on a fresh trigger cancels retrig.
                v.RetrigActive = false;
            }

            // ── Deferred retrigger (anti-click) ───────────────────────────────
            // If the voice is currently sounding, hand the new trigger to the
            // render loop: it will fire once the fade-out reaches zero.  This
            // hides the click that would otherwise come from interrupting an
            // ongoing voice mid-sample.
            if (v.Active && v.CurrentGain > 1e-3f)
            {
                v.HasPendingTrigger = true;
                v.PendingSnap       = snap;
                v.PendingMidi       = midi;
                v.PendingPos        = (int)startPos;
                v.TargetGain        = 0f;       // start fading out
                _triggerSuccess++;
                _lastTriggerResult = string.Format(
                    "OK (deferred): note {0:X2} (MIDI {1}) wave {2} '{3}'",
                    buzzNote, midi, slot, snap.Name);
                return;
            }

            // ── Immediate trigger (voice was inactive or already silent) ──────
            v.Snap          = snap;
            v.LastNoteMidi  = midi;
            v.CurrentMidi   = midi;     // track for portamento / vibrato
            v.Pos           = startPos;
            v.PingPongDir   = 1;
            v.InLoop        = false;
            v.Increment     = newIncrement;
            v.BaseIncrement = newIncrement;
            v.Active        = true;
            v.CurrentGain   = 0f;
            v.TargetGain    = 1f;
            v.HasPendingTrigger = false;
            v.PendingSnap   = null;

            // Reset any in-flight portamento on a fresh trigger (sliding to a
            // new note when one was already in progress is uncommon enough
            // that the natural behaviour is to abandon the old slide).
            v.PortaActive = false;
            v.VibratoActive = false;     // 04 must be re-armed on new note

            _triggerSuccess++;
            _lastTriggerResult = string.Format(
                "OK: note {0:X2} (MIDI {1}) wave {2} '{3}' inc={4:F4}{5}",
                buzzNote, midi, slot, snap.Name, v.Increment,
                layers.Length > 1 ? $" (layer root MIDI {snap.RootNote} of {layers.Length})" : "");
        }

        static int MidiFromBuzzNote(byte b)
        {
            // Buzz: high nibble = octave, low nibble = semitone (1..12).
            int octave = (b >> 4);
            int semi   = (b & 0xF) - 1;
            return octave * 12 + semi;
        }

        // =====================================================================
        // Per-tick effect-command processor
        // =====================================================================
        // Runs once per pattern row.  Continuous effects (pitch slides, volume
        // slide, vibrato, portamento) apply their delta here.  One-shot effects
        // (09 sample offset, 0C set volume) are handled at trigger time and
        // not seen in continuous form.
        //
        // Convention: ActiveCmd persists between rows until explicitly changed
        // — entering "0000" in the effect column stops the effect.
        //
        //   01xx  Slide pitch up   — xx in 1/16 semitone units (16 = 1 semi/row)
        //   02xx  Slide pitch down — same scale
        //   03xx  Tone portamento  — slide toward target note (set by note column)
        //   04xy  Vibrato          — x speed, y depth (sine LFO around base pitch)
        //   0Axy  Volume slide     — x up rate, y down rate per row (units/64)
        //   0Cxx  Set volume       — one-shot, handled in ApplyPendingParameters
        //
        // The model: CurrentMidi tracks the audible pitch (continuous slides
        // update it).  Each tick we recompute Increment from CurrentMidi using
        // the current snapshot; vibrato then modulates Increment around that
        // base.  When all pitch effects stop, Increment naturally settles back
        // to BaseIncrement.
        void RunPerTickEffects()
        {
            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];
                if (!v.Active || v.Snap == null) continue;

                bool pitchChanged = false;     // any cmd that modified CurrentMidi

                // ── 01 / 02 — open-ended pitch slides ─────────────────────────
                if (v.ActiveCmd == 0x01 && v.ActiveArg > 0)
                {
                    v.CurrentMidi += v.ActiveArg / 16.0;
                    pitchChanged = true;
                }
                else if (v.ActiveCmd == 0x02 && v.ActiveArg > 0)
                {
                    v.CurrentMidi -= v.ActiveArg / 16.0;
                    pitchChanged = true;
                }

                // ── 03 — tone portamento (slide toward PortaTargetMidi) ───────
                if (v.PortaActive && v.ActiveCmd == 0x03)
                {
                    // Adopt new speed if argument supplied, else keep previous.
                    if (v.ActiveArg > 0) v.PortaSpeedSemis = v.ActiveArg / 16.0;

                    double diff = v.PortaTargetMidi - v.CurrentMidi;
                    if (System.Math.Abs(diff) <= v.PortaSpeedSemis)
                    {
                        v.CurrentMidi = v.PortaTargetMidi;
                        v.PortaActive = false;        // arrived
                    }
                    else
                    {
                        v.CurrentMidi += System.Math.Sign(diff) * v.PortaSpeedSemis;
                    }
                    pitchChanged = true;
                }
                else if (v.ActiveCmd != 0x03)
                {
                    // 03 dropped from this row → portamento stops modifying pitch
                    // but we keep CurrentMidi where it is (user's expected
                    // behaviour: pitch holds at wherever the slide reached).
                    v.PortaActive = false;
                }

                // ── 04 — vibrato setup ────────────────────────────────────────
                if (v.ActiveCmd == 0x04)
                {
                    // Argument: high nibble = speed (0..F), low nibble = depth (0..F).
                    int speedNib = (v.ActiveArg >> 4) & 0xF;
                    int depthNib =  v.ActiveArg       & 0xF;

                    // Adopt new values when given; preserve previous when
                    // either nibble is zero (Matilde / FastTracker convention).
                    if (speedNib > 0) v.VibratoSpeed      = speedNib / 64.0;     // ~1/64 cycle/row
                    if (depthNib > 0) v.VibratoDepthCents = depthNib * 12.5;     // ~12.5¢ per unit
                    v.VibratoActive = true;
                }
                else
                {
                    // 04 dropped → stop vibrato.  Increment will naturally
                    // settle back to the un-modulated base on the next recompute.
                    v.VibratoActive = false;
                }

                // ── 0A — volume slide (x = up/row, y = down/row, in units/64) ─
                if (v.ActiveCmd == 0x0A && v.ActiveArg != 0)
                {
                    int up   = (v.ActiveArg >> 4) & 0xF;
                    int down =  v.ActiveArg       & 0xF;
                    if (up > 0)        v.Volume += up   / 64f;     // up wins if both
                    else if (down > 0) v.Volume -= down / 64f;
                    if (v.Volume < 0f) v.Volume = 0f;
                    if (v.Volume > 2f) v.Volume = 2f;
                }

                // ── 0C — set volume (one-shot, consume after applying) ────────
                if (v.ActiveCmd == 0x0C)
                {
                    // 0x80 = unity; 0x00 = silent; 0xFE = ~2x boost.
                    v.Volume    = v.ActiveArg / 128f;
                    v.ActiveCmd = 0;
                    v.ActiveArg = 0;
                }

                // ── 0E — extended commands (one-shot variants) ─────────────────
                // 0E1x  Fine pitch slide up    — x in 1/256 semitone, fires once
                // 0E2x  Fine pitch slide down  — same
                // 0EAx  Fine volume slide up   — x in units/64, fires once
                // 0EBx  Fine volume slide down — same
                // 0ECx  Note cut after x ticks — schedules NoteCutSamples
                // (0E9x retrig and 0EDx delay are scheduled in TriggerNote)
                if (v.ActiveCmd == 0x0E)
                {
                    int hi = (v.ActiveArg >> 4) & 0xF;
                    int lo =  v.ActiveArg       & 0xF;
                    bool consume = false;

                    switch (hi)
                    {
                        case 0x1:   // fine pitch slide up
                            if (lo > 0) { v.CurrentMidi += lo / 256.0; pitchChanged = true; }
                            consume = true;
                            break;
                        case 0x2:   // fine pitch slide down
                            if (lo > 0) { v.CurrentMidi -= lo / 256.0; pitchChanged = true; }
                            consume = true;
                            break;
                        case 0xA:   // fine volume slide up
                            v.Volume += lo / 64f;
                            if (v.Volume > 2f) v.Volume = 2f;
                            consume = true;
                            break;
                        case 0xB:   // fine volume slide down
                            v.Volume -= lo / 64f;
                            if (v.Volume < 0f) v.Volume = 0f;
                            consume = true;
                            break;
                        case 0xC:   // note cut after x ticks
                            {
                                int spt = host?.MasterInfo?.SamplesPerTick ?? 0;
                                if (lo > 0 && spt > 0)
                                    v.NoteCutSamples = lo * spt;
                                else
                                    v.TargetGain = 0f;       // 0EC0 = cut immediately
                            }
                            consume = true;
                            break;
                    }

                    if (consume) { v.ActiveCmd = 0; v.ActiveArg = 0; }
                }

                // ── Recompute base Increment if pitch changed ─────────────────
                if (pitchChanged)
                {
                    v.BaseIncrement = VoiceRender.IncrementFor(v.CurrentMidi, v.Snap, _engineRate);
                    v.Increment     = v.BaseIncrement;        // vibrato re-applied below
                }

                // ── Vibrato modulation (tick-rate LFO) ────────────────────────
                if (v.VibratoActive && v.VibratoDepthCents > 0)
                {
                    v.VibratoPhase += v.VibratoSpeed;
                    if (v.VibratoPhase >= 1.0) v.VibratoPhase -= 1.0;

                    // Sine LFO swung over ±VibratoDepthCents.
                    double cents = v.VibratoDepthCents *
                                   System.Math.Sin(v.VibratoPhase * 2.0 * System.Math.PI);
                    double mul = System.Math.Pow(2.0, cents / 1200.0);
                    v.Increment = v.BaseIncrement * mul;
                }
                else if (!pitchChanged && !v.PortaActive && v.BaseIncrement > 0)
                {
                    // Vibrato just stopped — snap Increment back to base.
                    v.Increment = v.BaseIncrement;
                }
            }
        }

        // =====================================================================
        // Per-block sub-tick scheduler (0E delay / cut / retrig)
        // =====================================================================
        // Runs once per Work() call.  Each voice has up to three independent
        // sample countdowns; we subtract `n` from each and act when they hit
        // zero.  The granularity is one buffer (typically 256–1024 samples),
        // which is finer than per-tick (often 1500–6000 samples) and therefore
        // sample-accurate enough that all 0E timing feels right.
        //
        // We don't try to handle the "fire mid-buffer" case — for retrig,
        // delay and cut the audible effect of being early/late by one buffer
        // (≈5 ms) is below the perception threshold for tracker-style timing.
        void ProcessSubTickSchedules(int n)
        {
            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];

                // ── 0EDx note delay → fire the pending trigger ────────────────
                if (v.NoteDelaySamples > 0)
                {
                    v.NoteDelaySamples -= n;
                    if (v.NoteDelaySamples <= 0)
                    {
                        v.NoteDelaySamples = 0;
                        // Trip the existing pending-trigger machinery.  If
                        // CurrentGain is already at 0, Render() fires inline
                        // on the very next sample.  If a previous voice was
                        // still ramping down, that fade completes first.
                        if (v.HasPendingTrigger && v.PendingSnap != null)
                        {
                            // Force fade-out completion to fire the trigger now.
                            v.CurrentGain = 0f;
                            v.TargetGain  = 0f;
                            v.Active      = true;     // ensure Render visits us
                        }
                    }
                }

                // ── 0ECx note cut → fade voice out ────────────────────────────
                if (v.NoteCutSamples > 0)
                {
                    v.NoteCutSamples -= n;
                    if (v.NoteCutSamples <= 0)
                    {
                        v.NoteCutSamples = 0;
                        v.TargetGain     = 0f;        // envelope handles the click-free fade
                    }
                }

                // ── 0E9x retrigger → re-fire periodically ─────────────────────
                if (v.RetrigActive && v.RetrigPeriodSamples > 0 && v.Active)
                {
                    v.RetrigCountdown -= n;
                    if (v.RetrigCountdown <= 0)
                    {
                        v.RetrigCountdown = v.RetrigPeriodSamples;
                        // Stage a retrigger of the currently-playing snapshot
                        // back at frame 0.  The existing pending-trigger plus
                        // anti-click envelope fade does the rest.
                        if (v.Snap != null)
                        {
                            v.HasPendingTrigger = true;
                            v.PendingSnap       = v.Snap;
                            v.PendingMidi       = v.LastNoteMidi;
                            v.PendingPos        = 0;
                            v.TargetGain        = 0f;
                        }
                    }
                }
            }
        }

        static Interp ClampInterp(int i)
        {
            if (i < 0) i = 0;
            if (i > (int)Interp.Sinc32) i = (int)Interp.Sinc32;
            return (Interp)i;
        }

        // =====================================================================
        // Wave snapshot management
        // =====================================================================
        //
        // ReBuzz waves can be edited or replaced from the wavetable UI at
        // any time.  We don't currently invalidate – the user gets the
        // snapshot that was current at first use.  A future improvement
        // is to subscribe to Wavetable change events and re-snap on edit.

        WaveSnapshot[] EnsureWaveSnapshots(int slot)
        {
            if (slot <= 0) return null;
            WaveSnapshot[] s;
            if (_waveCache.TryGetValue(slot, out s) && s != null) return s;

            s = WavetableAccess.SnapAll(Buzz, slot);
            if (s != null && s.Length > 0)
            {
                _waveCache[slot] = s;

                // Build a friendly multi-layer description for diagnostics.
                if (s.Length == 1)
                {
                    var l = s[0];
                    _lastSnapshotResult = string.Format(
                        "OK slot {0}: '{1}' {2}ch {3}Hz, {4} frames, root MIDI {5}",
                        slot, l.Name, l.ChannelCount, l.SampleRate, l.Length, l.RootNote);
                }
                else
                {
                    var roots = new string[s.Length];
                    for (int i = 0; i < s.Length; i++) roots[i] = s[i].RootNote.ToString();
                    _lastSnapshotResult = string.Format(
                        "OK slot {0}: '{1}' {2} layers, roots [{3}]",
                        slot, s[0].Name, s.Length, string.Join(", ", roots));
                }

                // Hook PropertyChanged for live invalidation (one-time per slot).
                SubscribeForInvalidation(slot);
            }
            else
            {
                _lastSnapshotResult = string.Format(
                    "FAIL slot {0}: SnapAll returned no layers - " +
                    "wavetable empty or accessor names don't match this ReBuzz build",
                    slot);
            }
            return s;
        }

        /// <summary>
        /// Subscribe to IWave.PropertyChanged so edits to the wave (loop
        /// points, volume, etc.) automatically invalidate the cached
        /// snapshot.  Idempotent — safe to call repeatedly.
        /// </summary>
        void SubscribeForInvalidation(int slot)
        {
            lock (_subLock)
            {
                if (_waveSubs.ContainsKey(slot)) return;     // already subscribed

                var wave = WavetableAccess.ResolveWave(Buzz, slot);
                if (wave == null) return;

                PropertyChangedEventHandler handler = (s, e) =>
                {
                    // Any property change triggers a re-snapshot on next access.
                    _waveCache.TryRemove(slot, out _);
                };

                wave.PropertyChanged += handler;
                _waveSubs[slot] = (wave, handler);
            }
        }

        /// <summary>Unsubscribe a single slot (e.g. on Reload command).</summary>
        void UnsubscribeSlot(int slot)
        {
            lock (_subLock)
            {
                if (!_waveSubs.TryGetValue(slot, out var sub)) return;
                try { sub.wave.PropertyChanged -= sub.handler; } catch { }
                _waveSubs.Remove(slot);
            }
        }

        /// <summary>Clear all cached snapshots and unhook every subscription.</summary>
        void ClearWaveCache()
        {
            lock (_subLock)
            {
                foreach (var kv in _waveSubs)
                {
                    try { kv.Value.wave.PropertyChanged -= kv.Value.handler; } catch { }
                }
                _waveSubs.Clear();
            }
            _waveCache.Clear();
        }

        // =====================================================================
        // Multi-track simultaneous-note workaround
        // =====================================================================
        // Re-reads the raw pvalues for our own Note parameter on every
        // SetNote call.  When two or more pattern tracks fire a note on
        // the same row the engine only delivers SetNote() for one of them;
        // the others are still visible in pvalues (the post-tick pvalue
        // reset hasn't run yet).  Recover them and mark them pending.
        // See ReBuzz_ManagedMachine_Notes §14.

        void PollSiblingNotes(int firedTrack)
        {
            if (_ownNotePValues == null && !TryInitOwnNotePValues()) return;

            int noVal = _ownNoteParam.NoValue;   // 0 for Note type
            for (int t = 0; t < MAX_VOICES; t++)
            {
                if (t == firedTrack) continue;
                int pv;
                if (_ownNotePValues.TryGetValue(t, out pv) && pv != noVal && pv != 0)
                {
                    var v = _voices[t];
                    v.PendingNote = (byte)pv;
                    v.HasNewNote  = true;
                }
            }
        }

        bool TryInitOwnNotePValues()
        {
            try
            {
                if (_ownNoteParam == null)
                {
                    var pg = host?.Machine?.ParameterGroups;
                    if (pg == null || pg.Count < 3) return false;
                    _ownNoteParam = pg[2].Parameters
                        .FirstOrDefault(p => p?.Type == ParameterType.Note);
                    if (_ownNoteParam == null) return false;
                }

                var fi = _ownNoteParam.GetType().GetField("pvalues",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                if (fi == null) return false;

                _ownNotePValues = fi.GetValue(_ownNoteParam)
                    as ConcurrentDictionary<int, int>;
                return _ownNotePValues != null;
            }
            catch { return false; }
        }

        // =====================================================================
        // Right-click context menu
        // =====================================================================
        public IEnumerable<IMenuItem> Commands
        {
            get
            {
                var items = new List<IMenuItem>();

                items.Add(new MenuEntry(0, "Diagnostics...",         ShowDiagnostics));
                items.Add(new MenuEntry(1, "Inspect wavetable API",  ShowApiInspection));
                items.Add(new MenuEntry(2, "Test trigger voice 0",   TestTrigger));
                items.Add(new MenuEntry(3, "Force snapshot wave 1",  () => ForceSnapshot(1)));
                items.Add(new MenuEntry(4, "Reset all voices",
                    () => { foreach (var v in _voices) v.Reset(); }));
                items.Add(new MenuEntry(5, "Reload wavetable cache",
                    () => { ClearWaveCache();
                            Buzz?.DCWriteLine("[PedalTracker] wave cache cleared"); }));

                // Interpolation submenu (flat for now; can be nested later)
                for (int i = 0; i < Interpolation.InterpNames.Length; i++)
                {
                    int captured = i;
                    items.Add(new MenuEntry(100 + i,
                        $"Interpolation: {Interpolation.InterpNames[i]}",
                        () => InterpParam = captured)
                    {
                        IsCheckable = true,
                        IsChecked   = (InterpParam == captured),
                    });
                }
                return items;
            }
        }

        // Dump everything we know about the current state to the debug
        // console.  Open it in ReBuzz via the Debug Console menu / command.
        void ShowDiagnostics()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== Pedal Tracker diagnostics ===");
            sb.AppendFormat("Engine sample rate     : {0} Hz\n", (int)_engineRate);
            sb.AppendFormat("Work() calls           : {0}\n",   _workCalls);
            sb.AppendFormat("Active-render Work()s  : {0}\n",   _activeRenders);
            sb.AppendFormat("SetNote calls received : {0}\n",   _setNoteCalls);
            sb.AppendFormat("SetWave calls received : {0}\n",   _setWaveCalls);
            sb.AppendFormat("Triggers OK            : {0}\n",   _triggerSuccess);
            sb.AppendFormat("Triggers fail (no slot): {0}\n",   _triggerFailNoSlot);
            sb.AppendFormat("Triggers fail (no snap): {0}\n",   _triggerFailNoSnap);
            sb.AppendFormat("Last snapshot result   : {0}\n",   _lastSnapshotResult);
            sb.AppendFormat("WavetableAccess error  : {0}\n",   WavetableAccess.LastError);
            sb.AppendFormat("Last trigger result    : {0}\n",   _lastTriggerResult);
            sb.AppendFormat("Wave cache slots       : {0}\n",   _waveCache.Count);
            foreach (var kv in _waveCache)
            {
                var arr = kv.Value;
                if (arr == null || arr.Length == 0) continue;
                sb.AppendFormat("  slot {0,3}: '{1}' {2} layer(s)\n",
                                kv.Key, arr[0].Name, arr.Length);
                for (int i = 0; i < arr.Length; i++)
                {
                    var s = arr[i];
                    sb.AppendFormat("           [{0}] {1}ch {2} Hz, {3} frames, " +
                                    "root MIDI {4}, loop [{5}..{6}] {7}\n",
                                    i, s.ChannelCount, s.SampleRate,
                                    s.Length, s.RootNote, s.LoopStart, s.LoopEnd,
                                    s.Looped ? (s.PingPong ? "(ping-pong)" : "(forward)") : "");
                }
            }
            sb.AppendLine("Voice state:");
            for (int t = 0; t < MAX_VOICES; t++)
            {
                var v = _voices[t];
                if (!v.Active && v.ActiveWaveSlot == 0 && !v.HasNewNote && !v.HasNewWave) continue;
                sb.AppendFormat("  v{0,2}: active={1} slot={2} pos={3:F1} inc={4:F4} " +
                                "vol={5:F2} gain={6:F2}->{7:F2}{8} pendNote={9:X2}/{10} pendWave={11}/{12}\n",
                                t, v.Active, v.ActiveWaveSlot, v.Pos, v.Increment, v.Volume,
                                v.CurrentGain, v.TargetGain,
                                v.HasPendingTrigger ? " (defer)" : "",
                                v.PendingNote, v.HasNewNote, v.PendingWave, v.HasNewWave);
            }

            string text = sb.ToString();
            try
            {
                var b = Buzz;
                if (b != null)
                    foreach (var line in text.Split('\n'))
                        b.DCWriteLine(line.TrimEnd('\r'));
            }
            catch { }
        }

        // Force a snapshot of a wave slot, bypassing the pattern engine —
        // useful to confirm WavetableAccess.SnapAll() works at all on this build.
        void ForceSnapshot(int slot)
        {
            UnsubscribeSlot(slot);
            _waveCache.TryRemove(slot, out _);
            var s = EnsureWaveSnapshots(slot);
            try
            {
                Buzz?.DCWriteLine(s != null && s.Length > 0
                    ? string.Format("[PedalTracker] forced snapshot OK: {0}", _lastSnapshotResult)
                    : string.Format("[PedalTracker] forced snapshot FAILED: {0} | LastError: {1}",
                        _lastSnapshotResult, WavetableAccess.LastError));
            }
            catch { }
        }

        // Dumps the actual properties / values of the runtime IWavetable /
        // IWave / IWaveLayer instances to the debug console.  Now that we
        // know the API, this is mainly useful as a quick sanity check.
        void ShowApiInspection()
        {
            string text;
            try { text = WavetableAccess.InspectApi(Buzz); }
            catch (Exception ex) { text = "InspectApi threw " + ex.GetType().Name + ": " + ex.Message; }
            try
            {
                var b = Buzz;
                if (b != null)
                    foreach (var line in text.Split('\n'))
                        b.DCWriteLine(line.TrimEnd('\r'));
            }
            catch { }
        }

        // Bypass the pattern engine entirely.  Plays the first available
        // wave on voice 0 at MIDI 60 (C-4).  If this produces sound, the
        // render path is fine and the pattern-data path is the issue.
        // If this is silent, the issue is in wave loading or rendering.
        void TestTrigger()
        {
            // Find a usable wave slot — first one already cached, else slot 1
            int slot = 0;
            foreach (var kv in _waveCache)
            {
                if (kv.Value != null && kv.Value.Length > 0) { slot = kv.Key; break; }
            }
            if (slot == 0)
            {
                EnsureWaveSnapshots(1);
                slot = 1;
            }

            var v = _voices[0];
            v.ActiveWaveSlot = slot;
            v.PendingNote    = 0x40;     // C-4
            v.HasNewNote     = true;
            v.Volume         = 1f;

            try
            {
                Buzz?.DCWriteLine(string.Format(
                    "[PedalTracker] TestTrigger: requested wave slot {0}, note C-4 on voice 0", slot));
            }
            catch { }
        }

        // =====================================================================
        // INotifyPropertyChanged
        // =====================================================================
        public event PropertyChangedEventHandler PropertyChanged;
        void Notify(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Lightweight IMenuItem implementation (matches the pattern used by the
    // PeerCtrl machine).  Kept private so we don't pollute the assembly's
    // public surface.
    //
    // IMenuItem extends INotifyPropertyChanged; the event is required even
    // though we don't fire it (WPF binds checked/enabled via DPs instead).
    // ─────────────────────────────────────────────────────────────────────────
    internal sealed class MenuEntry : System.Windows.DependencyObject, IMenuItem
    {
        public static readonly System.Windows.DependencyProperty IsCheckedProperty =
            System.Windows.DependencyProperty.Register("IsChecked", typeof(bool),
                typeof(MenuEntry), new System.Windows.PropertyMetadata(false));

        public static readonly System.Windows.DependencyProperty IsEnabledProperty =
            System.Windows.DependencyProperty.Register("IsEnabled", typeof(bool),
                typeof(MenuEntry), new System.Windows.PropertyMetadata(true));

        readonly Action _action;

        public MenuEntry(int id, string text, Action action)
        {
            ID = id; Text = text; _action = action;
        }

        public int    ID              { get; }
        public string Text            { get; }
        public string GestureText     => null;
        public object CommandParameter => null;
        public bool   IsCheckable     { get; set; }
        public bool   IsDefault       { get; set; }
        public bool   IsSeparator     { get; set; }
        public bool   IsLabel         { get; set; }
        public bool   StaysOpenOnClick { get; set; }
        public IEnumerable<IMenuItem> Children => null;

        public bool IsChecked
        {
            get => (bool)GetValue(IsCheckedProperty);
            set => SetValue(IsCheckedProperty, value);
        }
        public bool IsEnabled
        {
            get => (bool)GetValue(IsEnabledProperty);
            set => SetValue(IsEnabledProperty, value);
        }

        public System.Windows.Input.ICommand Command => new RelayCmd(_action);

        // INotifyPropertyChanged — required because IMenuItem extends it.
        // Empty add/remove because WPF binds via the DependencyProperties
        // above; we never raise change notifications ourselves.
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged
        { add { } remove { } }

        sealed class RelayCmd : System.Windows.Input.ICommand
        {
            readonly Action _a;
            public RelayCmd(Action a) { _a = a; }
            public bool CanExecute(object _) => true;
            public void Execute(object _)    => _a?.Invoke();
            public event EventHandler CanExecuteChanged { add { } remove { } }
        }
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - notes that ring on (v2.7).
//
// Impulse Tracker's new note actions.  An instrument can say that its note
// isn't cut by the next one on the track, but goes on, is let go, or fades.
// That note then leaves its track and becomes a ringing one: it keeps its
// envelopes, fade-out, auto-vibrato, filter and pan, and the track's commands
// no longer reach it.  It still sounds through its track's output and mute.
//
//   - A duplicate check stops notes piling up: a new note can cut, let go or
//     fade the ringing ones of its track with the same note, sample or
//     instrument.
//   - S70 to S72 cut, let go or fade all of the track's ringing notes; S73 to
//     S76 change what happens to the note that is playing now.
//
// Only notes with an Impulse Tracker instrument can ring on.

using System;

namespace WDE.PedalTracker
{
    internal sealed class RingingNote
    {
        public readonly Voice V = new Voice(), Shadow = new Voice();
        public int Track;
        public long Born;
    }

    public partial class PedalTrackerMachine
    {
        const int MAX_RINGING = 64;             // for the whole machine
        const int NNA_CUT = 0, NNA_CONTINUE = 1, NNA_OFF = 2, NNA_FADE = 3;

        volatile RingingNote[] _ringing;        // made with the first Impulse Tracker instrument
        float[] _ringL, _ringR;
        long _ringCount;

        // Called where the instruments arrive, never from the audio thread.
        partial void EnsureRinging()
        {
            if (_ringing != null) return;
            _ringL = new float[SCRATCH_LEN]; _ringR = new float[SCRATCH_LEN];
            var a = new RingingNote[MAX_RINGING];
            for (int i = 0; i < a.Length; i++) a[i] = new RingingNote();
            _ringing = a;
        }

        void StopRinging(bool now)
        {
            var a = _ringing;
            if (a == null) return;
            foreach (var r in a) { if (now) { r.V.Active = false; r.V.XfLeft = 0; } r.V.TargetGain = 0f; r.V.HasPendingTrigger = false; r.V.PendingSnap = null; }
        }

        static bool Sounding(Voice v) => v.HasPendingTrigger || (v.Active && v.TargetGain > 0f);

        // What to do with a note: 0 cut, 1 let go, 2 fade.
        void RingAction(Voice v, int what)
        {
            if (what == 0) { v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null; }
            else if (what == 1) ItKeyOff(v);
            else v.Trk.Fading = true;
        }

        void RingActionAll(Voice track, int what)       // S70, S71, S72
        {
            var a = _ringing;
            if (a == null) return;
            int t = Array.IndexOf(_voices, track);
            foreach (var r in a) if (r.Track == t && Sounding(r.V)) RingAction(r.V, what);
        }

        // Before a new note starts on a track: deal with the ones it follows.
        // vol and chan are the old note's; the row has set the new ones already.
        void RingOn(Voice v, int vol, int chan)
        {
            var a = _ringing; var k = v.Trk;
            if (a == null) return;
            int t = Array.IndexOf(_voices, v), wave = v.ActiveWaveSlot, midi = k.NoteMidi, group = ItInstrumentOf(wave)?.Group ?? -1;

            foreach (var r in a)
                if (r.Track == t && Sounding(r.V) && Duplicate(r.V.Trk, wave, midi, group)) RingAction(r.V, r.V.Trk.Ins.DupAction);

            if (k.Ins == null || !Sounding(v)) return;
            bool dup = Duplicate(k, wave, midi, group);
            if (k.NewNote == NNA_CUT || (dup && k.Ins.DupAction == 0) || vol * chan == 0) return;      // the new note takes its place

            // A free place, or the oldest note's.
            RingingNote to = null;
            foreach (var r in a) if (!r.V.Active) { to = r; break; }
            if (to == null) foreach (var r in a) if (to == null || r.Born < to.Born) to = r;

            var q = to.V;
            if (v.XfLeft > 0) to.Shadow.TakeOverFrom(_shadow[t]);
            q.TakeOverFrom(v);
            q.XfLeft = v.XfLeft; q.XfLen = v.XfLen; v.XfLeft = 0;
            q.ActiveWaveSlot = k.SndWave;
            q.Trk.RingFrom(k);
            q.Trk.Vol = vol; q.Trk.ChanVol = chan;
            to.Track = t; to.Born = ++_ringCount;
            if (dup) RingAction(q, q.Trk.Ins.DupAction);
            if (k.NewNote == NNA_OFF) RingAction(q, 1); else if (k.NewNote == NNA_FADE) RingAction(q, 2);

            // The track is free: its next note starts at once.
            v.Active = false; v.CurrentGain = v.TargetGain = 0f; v.HasPendingTrigger = false; v.PendingSnap = null;
            k.FltL1 = k.FltL2 = k.FltR1 = k.FltR2 = 0; k.VolStep = 0;
            k.RungOn = true;
        }

        static bool Duplicate(TrackState k, int wave, int midi, int group)
        {
            var i = k.Ins;
            if (i == null || i.Group != group) return false;
            return i.DupCheck == 1 ? k.SndMidi == midi && k.SndWave == wave : i.DupCheck == 2 ? k.SndWave == wave : i.DupCheck == 3;
        }

        void RingTick()
        {
            var a = _ringing;
            if (a == null || _mode != MODE_IT) return;
            foreach (var r in a)
            {
                if (!r.V.Active) continue;
                var k = r.V.Trk;
                k.Bend = 0; k.TempVol = -1; k.ArpPer = 0; k.OutPan = Math.Clamp(k.Pan, 0, 256);
                Heard(r.V, k);
            }
        }

        // Each ringing note is filtered and panned on its own, then joins its track.
        bool RingRender(float[][] L, float[][] R, int at, int n, Interp interp, bool emulate, in DacBlock dac)
        {
            var a = _ringing; bool any = false;
            if (a == null || _mode != MODE_IT) return false;
            float[] sL = _ringL, sR = _ringR;
            if (at + n > sL.Length) { sL = _ringL = new float[at + n]; sR = _ringR = new float[at + n]; }     // never in practice
            foreach (var r in a)
            {
                var v = r.V;
                if (!v.Active) continue;
                any = true;
                Array.Clear(sL, at, n); Array.Clear(sR, at, n);
                int hold = FadeLeft(v);
                FtRender(r.Track, v, sL, sR, n, interp, emulate, in dac, at, r.Shadow);
                ItFilter(v.Trk, sL, sR, at, n);
                ApplyPan(v, sL, sR, at, n, hold);
                float[] l = L[r.Track], q = R[r.Track];
                for (int i = at; i < at + n; i++) { l[i] += sL[i]; q[i] += sR[i]; }
            }
            return any;
        }

        bool RingingOnDac()
        {
            var a = _ringing;
            if (a != null && _mode == MODE_IT) foreach (var r in a) if (r.V.Active && (r.V.OnDac || (r.V.XfLeft > 0 && r.Shadow.OnDac))) return true;
            return false;
        }
    }
}

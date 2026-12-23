// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Per-voice DAC playback.  Same voice model as VoiceRender (anti-click
// envelope, deferred retrigger, forward / ping-pong loops) with the sample
// read replaced by the emulated converter:
//
//   device data  ->  clocked hold (variable or fixed clock, BLEP steps,
//   optional jitter)  ->  DAC noise  ->  reconstruction filter  ->
//   de-emphasis  ->  VCA (volume x envelope)  ->  output drive  ->  level
//   (+ the clean path, delayed to line up, for Dry/Wet)
//
// Positions stay in SOURCE samples, exactly as in Pedal Tracker, so every
// tracker effect (slides, vibrato, 09 offset, loops, retrigger) works
// unchanged; the device index is source position * DeviceSnapshot.K.

using System;
using System.Runtime.CompilerServices;

namespace WDE.PedalTracker
{
    internal sealed class DacState
    {
        public const int CHUNK = 512;
        // Furthest a step can reach past the current sample: jitter (<= 6)
        // + 1 + TAPS + 1 for the level change, rounded up.
        public const int TAIL  = 80;
        public const int BUF   = CHUNK + TAIL;
        public const int DRY_RING = 64;               // >= Blep.D, power of two

        // Overlap-add buffers for the band-limited steps, one pair per channel.
        public readonly float[] AccL  = new float[BUF];
        public readonly float[] AccR  = new float[BUF];
        public readonly float[] DlevL = new float[BUF];
        public readonly float[] DlevR = new float[BUF];
        public float BaseL, BaseR;        // running level (sum of completed steps)
        public float LvlL, LvlR;          // staircase level the steps have reached

        public int    IdxLast = int.MinValue;   // device index last emitted (variable clock)
        public double PosPrev;                  // source position at the previous sample
        public DeviceSnapshot Dev;              // device image this note is reading
        public bool   NeedsReset = true;

        // Reconstruction (anti-imaging) filter and the machine's voice filter.
        public readonly FilterUnit Recon = new FilterUnit();
        public readonly FilterUnit VoiceF = new FilterUnit();
        public long Since;                      // samples since the note started

        // De-emphasis (first order) per channel.
        public float EzL, EzR;

        // Output drive: ADAA history and DC blocker per channel.
        public float DrvL, DrvR, HpXL, HpYL, HpXR, HpYR;

        // Clean path delay (Dry/Wet), Blep.D samples.
        public readonly float[] DryL = new float[DRY_RING];
        public readonly float[] DryR = new float[DRY_RING];
        public int DryHead;

        public uint Rng = 0x9E3779B9u;

        public void Reset(double sourcePos)
        {
            Array.Clear(AccL, 0, BUF);  Array.Clear(AccR, 0, BUF);
            Array.Clear(DlevL, 0, BUF); Array.Clear(DlevR, 0, BUF);
            Array.Clear(DryL, 0, DRY_RING); Array.Clear(DryR, 0, DRY_RING);
            BaseL = BaseR = LvlL = LvlR = 0f;
            IdxLast = int.MinValue;
            PosPrev = sourcePos;
            Recon.Reset();
            VoiceF.Reset();
            Since = 0;
            EzL = EzR = 0f;
            DrvL = DrvR = HpXL = HpYL = HpXR = HpYR = 0f;
            DryHead = 0;
            Dev = null;
            NeedsReset = false;
        }
    }

    internal static class DacRender
    {
        const float FADE_STEP = 1f / 64f;
        const float NEAR_ZERO = 1e-4f;

        public static void Render(Voice v, float[] outL, float[] outR, int n,
                                  Interp interp, in DacBlock p, int offset = 0)
        {
            if (!v.Active || v.Snap == null || v.Increment <= 0) return;

            // A note that began before its layer had a device image plays
            // clean to its end; the next trigger tries the DAC path again.
            if (v.DacFallback || v.Snap.Device == null)
            {
                v.DacFallback = true;
                VoiceRender.Render(v, outL, outR, n, interp, p.EngineRate, 1f, offset);
                return;
            }

            int done = 0;
            while (done < n && v.Active && !v.DacFallback)
            {
                int m = Math.Min(n - done, DacState.CHUNK);
                done += RenderChunk(v, outL, outR, offset + done, m, interp, in p);
            }

            // A deferred trigger fired on a layer with no device image: play
            // the note clean from that very sample.
            if (v.DacFallback && v.Active && done < n)
                VoiceRender.Render(v, outL, outR, n - done, interp, p.EngineRate, 1f, offset + done);
        }

        // Returns the samples rendered: fewer than m only if the voice stopped
        // or fell back to clean playback part-way.
        static int RenderChunk(Voice v, float[] outL, float[] outR, int off, int m,
                                Interp interp, in DacBlock p)
        {
            var d    = v.Dac;
            var snap = v.Snap;
            if (d.NeedsReset) { d.Reset(v.Pos); d.DrvL = d.DrvR = DriveRest(in p); }

            var dev = snap.Device;
            if (!ReferenceEquals(d.Dev, dev))
            {
                // New image of the same layer (a Recording knob moved): keep
                // playing, step to the new data at the next sample.
                d.Dev = dev;
                d.IdxLast = int.MinValue;
            }

            double engine = p.EngineRate;

            // Source-side locals (for loops and the dry path).
            float[] sL = snap.L, sR = snap.R;
            int  padHead   = snap.PadHead;
            int  trackEnd  = snap.Length    + padHead;
            v.LoopOf(snap, out int loopStart, out int loopEnd, out bool loop, out bool ping);

            // Device-side locals.
            float[] dL = dev.L, dR = dev.R;
            bool   mono   = dev.IsMono;
            int    devLen = dev.Length;
            double k      = dev.K;
            const int DP  = DeviceSnapshot.PAD;

            double pos = v.Pos + padHead;
            double inc = v.Increment;
            int    dir = v.PingPongDir;
            float  amp = v.Volume * v.WaveGain(snap);
            float  curGain = v.CurrentGain;
            float  tgtGain = v.TargetGain;

            bool  wantDry = p.Wet < 0.999f;
            float wet = p.Wet, dryMix = 1f - p.Wet;

            inc = QuantisePeriod(inc, k, in p);
            amp = QuantiseVolume(amp, in p);
            double clockHz = p.Clock == 0 ? inc * k * engine : p.FixedClock;
            UpdateFilters(d, in p, clockHz);
            double jit = JitterSpan(in p, clockHz);
            float panL = p.Pan == 2 ? 0f : 1f, panR = p.Pan == 1 ? 0f : 1f;

            double cph = p.ClockPhase + off * p.ClockInc;
            cph -= Math.Floor(cph);

            float[] accL = d.AccL, accR = d.AccR, dlL = d.DlevL, dlR = d.DlevR;
            float baseL = d.BaseL, baseR = d.BaseR;
            int ended = m;

            for (int i = 0; i < m; i++)
            {
                // ── Envelope ramp ─────────────────────────────────────────────
                if (curGain != tgtGain)
                {
                    if (curGain < tgtGain) { curGain += FADE_STEP; if (curGain > tgtGain) curGain = tgtGain; }
                    else                   { curGain -= FADE_STEP; if (curGain < tgtGain) curGain = tgtGain; }
                }

                // ── Fade-out reached zero: fire a deferred trigger, or stop ──
                if (curGain <= NEAR_ZERO && tgtGain == 0f)
                {
                    if (v.HasPendingTrigger && v.PendingSnap != null)
                    {
                        v.Snap          = v.PendingSnap;
                        v.LastNoteMidi  = v.PendingMidi;
                        v.CurrentMidi   = v.PendingMidi;
                        v.Pos           = v.PendingPos;
                        v.PingPongDir   = 1;
                        v.InLoop        = false; v.Wrapped = false;
                        v.Increment     = v.TakePendingInc(engine);
                        v.BaseIncrement = v.Increment;
                        v.HasPendingTrigger = false;
                        v.PendingSnap       = null;
                        v.PortaActive       = false;
                        v.VibratoActive     = false;

                        snap = v.Snap;
                        sL = snap.L; sR = snap.R;
                        padHead   = snap.PadHead;
                        trackEnd  = snap.Length    + padHead;
                        v.TakePendingSus();
                        v.LoopOf(snap, out loopStart, out loopEnd, out loop, out ping);
                        pos       = v.Pos + padHead;
                        inc       = v.Increment;
                        dir       = 1;
                        amp       = QuantiseVolume(v.Volume * v.WaveGain(snap), in p);

                        dev = snap.Device;
                        if (dev == null)
                        {
                            // Layer not re-recorded yet: Render() carries on
                            // clean from this sample.
                            v.DacFallback = true;
                            curGain = 0f; tgtGain = 1f;
                            ended = i;
                            break;
                        }
                        d.Reset(v.Pos);
                        d.DrvL = d.DrvR = DriveRest(in p);
                        d.Dev  = dev;
                        baseL  = baseR = 0f;
                        dL = dev.L; dR = dev.R; mono = dev.IsMono;
                        devLen = dev.Length; k = dev.K;
                        inc = QuantisePeriod(inc, k, in p);
                        clockHz = p.Clock == 0 ? inc * k * engine : p.FixedClock;
                        UpdateFilters(d, in p, clockHz);
                        jit = JitterSpan(in p, clockHz);

                        curGain = 0f;
                        tgtGain = 1f;
                    }
                    else
                    {
                        v.Active = false;
                        curGain  = 0f;
                        ended = i;
                        break;
                    }
                }

                // ── End-of-sample / loop handling (source domain) ────────────
                bool jumped = false;
                if (v.Swap && pos >= (loop ? loopEnd : trackEnd))       // an OctaMED synth sound's next waveform
                {
                    pos -= loop ? loopEnd : trackEnd;
                    pos += v.TakeSwap() + padHead; dir = 1; jumped = true;
                    v.LoopOf(snap, out loopStart, out loopEnd, out loop, out ping);
                }
                if (!loop)
                {
                    if (pos >= trackEnd)
                    {
                        if (tgtGain != 0f) tgtGain = 0f;
                        pos = trackEnd - 1;
                    }
                }
                else if (!ping)
                {
                    if (pos >= loopEnd)
                    {
                        while (pos >= loopEnd) pos -= (loopEnd - loopStart);
                        jumped = true;
                        v.Wrapped = true;
                    }
                    v.InLoop = true;
                }
                else
                {
                    if (dir > 0 && pos >= loopEnd)        { pos = loopEnd - (pos - loopEnd) - (v.OwnVolume ? 1 : 0); dir = -1; v.Wrapped = true; }
                    else if (dir < 0 && pos <= loopStart) { pos = loopStart + (loopStart - pos); dir = 1;  }
                    v.InLoop = true;
                }

                double sp = pos - padHead;          // source position
                double dc = sp * k;                 // device position

                // ── Converter clock: emit the steps that fall in (i-1, i] ─────
                if (p.Clock == 0)
                {
                    int idx = (int)dc;
                    if (idx < 0) idx = 0; else if (idx >= devLen) idx = devLen - 1;
                    int last = d.IdxLast;
                    if (idx != last)
                    {
                        if (last == int.MinValue || jumped || Math.Abs(idx - last) > 64)
                        {
                            Emit(d, mono, i, 0.0, jit, dL[DP + idx], mono ? 0f : dR[DP + idx]);
                        }
                        else
                        {
                            double dp = d.PosPrev * k;
                            if (idx > last)
                            {
                                double span = dc - dp;
                                int cnt = idx - last, exact = cnt <= 4 ? cnt : 3;
                                for (int j = 1; j <= exact; j++)
                                {
                                    int mm = last + j;
                                    double f = span > 1e-12 ? (mm - dp) / span : 1.0;
                                    Emit(d, mono, i, Clamp01(f) - 1.0, jit, dL[DP + mm], mono ? 0f : dR[DP + mm]);
                                }
                                if (cnt > 4)
                                {
                                    double f = span > 1e-12 ? (idx - dp) / span : 1.0;
                                    Emit(d, mono, i, Clamp01(f) - 1.0, jit, dL[DP + idx], mono ? 0f : dR[DP + idx]);
                                }
                            }
                            else
                            {
                                double span = dp - dc;
                                int cnt = last - idx, exact = cnt <= 4 ? cnt : 3;
                                for (int j = 1; j <= exact; j++)
                                {
                                    int mm = last - j;
                                    double f = span > 1e-12 ? (dp - (mm + 1)) / span : 1.0;
                                    Emit(d, mono, i, Clamp01(f) - 1.0, jit, dL[DP + mm], mono ? 0f : dR[DP + mm]);
                                }
                                if (cnt > 4)
                                {
                                    double f = span > 1e-12 ? (dp - (idx + 1)) / span : 1.0;
                                    Emit(d, mono, i, Clamp01(f) - 1.0, jit, dL[DP + idx], mono ? 0f : dR[DP + idx]);
                                }
                            }
                        }
                        d.IdxLast = idx;
                    }
                }
                else
                {
                    double cn = cph + p.ClockInc;
                    if (cn >= 1.0)
                    {
                        int ticks = (int)cn;
                        bool fresh = d.IdxLast == int.MinValue || jumped;
                        if (d.IdxLast == int.MinValue) d.IdxLast = 0;
                        double dp = d.PosPrev * k;
                        int doT = ticks <= 4 ? ticks : 4;
                        for (int t = 1; t <= doT; t++)
                        {
                            int tt = (ticks <= 4 || t < 4) ? t : ticks;
                            double f = Clamp01((tt - cph) / p.ClockInc);
                            double dpos = fresh ? dc : dp + (dc - dp) * f;
                            int ix = (int)dpos;
                            if (ix < 0) ix = 0; else if (ix >= devLen) ix = devLen - 1;
                            float vl, vr;
                            if (p.Clock == 1)
                            {
                                vl = dL[DP + ix];
                                vr = mono ? 0f : dR[DP + ix];
                            }
                            else if (p.Clock == 3)
                            {
                                float fr = (float)(dpos - ix);
                                if (fr < 0f) fr = 0f;
                                vl = Hermite(dL, DP + ix, fr);
                                vr = mono ? 0f : Hermite(dR, DP + ix, fr);
                            }
                            else
                            {
                                float fr = (float)(dpos - ix);
                                if (fr < 0f) fr = 0f;
                                vl = dL[DP + ix] + (dL[DP + ix + 1] - dL[DP + ix]) * fr;
                                vr = mono ? 0f : dR[DP + ix] + (dR[DP + ix + 1] - dR[DP + ix]) * fr;
                            }
                            Emit(d, mono, i, f - 1.0, jit, vl, vr);
                        }
                        cn -= ticks;
                    }
                    cph = cn;
                }

                // ── Converter output (band-limited staircase) ────────────────
                baseL += dlL[i];
                float yL = baseL + accL[i];
                float yR = 0f;
                if (!mono) { baseR += dlR[i]; yR = baseR + accR[i]; }

                // ── DAC noise ────────────────────────────────────────────────
                if (p.Noise > 0f)
                {
                    yL += p.Noise * (float)(Rand01(ref d.Rng) * 2.0 - 1.0);
                    if (!mono) yR += p.Noise * (float)(Rand01(ref d.Rng) * 2.0 - 1.0);
                }

                // ── Reconstruction filter, then the machine's voice filter ──
                if (d.Recon.Type > 0)
                {
                    yL = d.Recon.Process(yL, 0);
                    if (!mono) yR = d.Recon.Process(yR, 1);
                }
                if (d.VoiceF.Type > 0)
                {
                    yL = d.VoiceF.Process(yL, 0);
                    if (!mono) yR = d.VoiceF.Process(yR, 1);
                }

                // ── De-emphasis ──────────────────────────────────────────────
                if (p.DeEmphasis)
                {
                    yL = FirstOrder(yL, in p.DeEmph, ref d.EzL);
                    if (!mono) yR = FirstOrder(yR, in p.DeEmph, ref d.EzR);
                }

                // ── VCA, drive, level ───────────────────────────────────────
                float g = amp * curGain;
                yL *= g;
                if (p.Drive > 0f) yL = Drive(yL, in p, ref d.DrvL, ref d.HpXL, ref d.HpYL);
                yL *= p.Level;
                if (mono) yR = yL;
                else
                {
                    yR *= g;
                    if (p.Drive > 0f) yR = Drive(yR, in p, ref d.DrvR, ref d.HpXR, ref d.HpYR);
                    yR *= p.Level;
                }

                // ── Dry/Wet: clean read, delayed by Blep.D to line up ────────
                if (wantDry)
                {
                    int   i0   = (int)pos;
                    float frac = (float)(pos - i0);
                    float cl, cr;
                    if (v.OwnVolume && loop && interp != Interp.None && VoiceRender.NearSeam(v, i0, loopStart, loopEnd))
                        VoiceRender.Seam(v, sL, sR, i0, frac, interp, loopStart, loopEnd, ping, out cl, out cr);
                    else
                    {
                        cl = ReadClean(sL, i0, frac, interp);
                        cr = ReferenceEquals(sR, sL) ? cl : ReadClean(sR, i0, frac, interp);
                    }
                    int h = d.DryHead;
                    d.DryL[h & (DacState.DRY_RING - 1)] = cl;
                    d.DryR[h & (DacState.DRY_RING - 1)] = cr;
                    float dl = d.DryL[(h - Blep.D) & (DacState.DRY_RING - 1)];
                    float dr = d.DryR[(h - Blep.D) & (DacState.DRY_RING - 1)];
                    d.DryHead = h + 1;
                    yL = yL * wet + dl * g * dryMix;
                    yR = yR * wet + dr * g * dryMix;
                }

                outL[off + i] += yL * panL;
                outR[off + i] += yR * panR;

                d.PosPrev = sp;
                pos += inc * dir;
            }

            // ── Write back voice state ──────────────────────────────────────
            v.Pos         = pos - padHead;
            v.PingPongDir = dir;
            v.CurrentGain = curGain;
            v.TargetGain  = tgtGain;
            d.BaseL = baseL;
            d.BaseR = baseR;
            d.Since += ended;

            // Slide the overlap-add buffers along by the samples consumed.
            // (If the voice stopped or fell back, the next trigger resets them.)
            if (ended == m && v.Active)
            {
                Shift(accL, m); Shift(dlL, m);
                Shift(accR, m); Shift(dlR, m);
            }
            else
            {
                d.NeedsReset = true;
            }
            return ended;
        }

        static void Shift(float[] buf, int m)
        {
            Array.Copy(buf, m, buf, 0, DacState.TAIL);
            Array.Clear(buf, DacState.TAIL, m);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Emit(DacState d, bool mono, int i, double tau, double jit, float vl, float vr)
        {
            if (jit > 0.0) tau += jit * Rand01(ref d.Rng);
            Blep.Step(d.AccL, d.DlevL, i, tau, vl - d.LvlL);
            d.LvlL = vl;
            if (!mono)
            {
                Blep.Step(d.AccR, d.DlevR, i, tau, vr - d.LvlR);
                d.LvlR = vr;
            }
        }

        // Paula: the voice clock is the colour clock divided by a whole
        // number of ticks, so pitches land on that grid (and can't go faster
        // than the minimum period).  Only for the variable clock.
        static double QuantisePeriod(double inc, double k, in DacBlock p)
        {
            if (p.PeriodClock <= 0.0 || p.Clock != 0 || inc <= 0.0 || k <= 0.0) return inc;
            double rate = inc * k * p.EngineRate;               // device samples per second
            double per = Math.Round(p.PeriodClock / rate);
            if (per < p.MinPeriod) per = p.MinPeriod;
            if (per > 65535) per = 65535;
            return p.PeriodClock / per / (k * p.EngineRate);
        }

        // Paula: 0..64 volume, no boost above full.
        static float QuantiseVolume(float amp, in DacBlock p)
        {
            if (p.VolumeSteps <= 0) return amp;
            if (amp > 1f) amp = 1f;
            if (amp < 0f) amp = 0f;
            return MathF.Round(amp * p.VolumeSteps) / p.VolumeSteps;
        }

        // Jitter moves each step later by up to this many engine samples.
        static double JitterSpan(in DacBlock p, double clockHz)
        {
            if (p.Jitter <= 0f || clockHz <= 0.0) return 0.0;
            double halfPeriod = 0.5 * p.EngineRate / clockHz;
            return Math.Min(6.0, halfPeriod) * p.Jitter;
        }

        static void UpdateFilters(DacState d, in DacBlock p, double clockHz)
        {
            double fs = p.EngineRate;
            if (p.ReconType <= 0) d.Recon.Configure(FilterUnit.OFF, 1000, 0, fs);
            else
            {
                double basis = p.Clock == 0 ? (p.ReconTrack ? clockHz : p.DevRate) : p.FixedClock;
                d.Recon.Configure(p.ReconType, p.ReconCutoff * 0.5 * basis, p.ReconRes, fs);
            }

            if (p.VoiceType <= 0) d.VoiceF.Configure(FilterUnit.OFF, 1000, 0, fs);
            else
            {
                double fc = p.VoiceFc;
                if (p.VoiceDyn > 0f && p.VoiceDynTau > 0f)
                    fc *= 1.0 + p.VoiceDyn * Math.Exp(-d.Since / (p.VoiceDynTau * fs));
                d.VoiceF.Configure(p.VoiceType, fc, p.VoiceRes, fs);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float FirstOrder(float x, in BiquadCoef c, ref float z)
        {
            float y = c.B0 * x + z;
            z = c.B1 * x - c.A1 * y;
            return y;
        }

        // Output stage: cubic soft clip with first-order antiderivative
        // anti-aliasing, a little asymmetry, and a DC blocker.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // The drive stage's input when nothing plays.  A note has to start from
        // it: starting from 0 made one odd sample at each retrigger.
        static float DriveRest(in DacBlock p) => 0.25f * p.Drive;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Drive(float x, in DacBlock p, ref float prev, ref float hx, ref float hy)
        {
            float gain = 1f + 15f * p.Drive * p.Drive;
            float bias = DriveRest(in p);
            float u  = x * gain + bias;
            float du = u - prev;
            float y  = (du > 1e-4f || du < -1e-4f)
                     ? (ClipF(u) - ClipF(prev)) / du
                     : Clip(0.5f * (u + prev));
            prev = u;
            y -= Clip(bias);
            float o = y - hx + p.DcR * hy;            // DC blocker
            hx = y; hy = o;
            return o;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Clip(float u)
        {
            if (u >= 1f) return 2f / 3f;
            if (u <= -1f) return -2f / 3f;
            return u - u * u * u / 3f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float ClipF(float u)           // antiderivative of Clip
        {
            float a = u < 0f ? -u : u;
            if (a >= 1f) return 2f / 3f * a - 0.25f;
            float u2 = u * u;
            return u2 * 0.5f - u2 * u2 / 12f;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float ReadClean(float[] s, int i0, float frac, Interp interp)
        {
            switch (interp)
            {
                case Interp.None:    return Interpolation.None(s, i0);
                case Interp.Linear:  return Interpolation.Linear(s, i0, frac);
                case Interp.Cubic:   return Interpolation.Cubic(s, i0, frac);
                case Interp.BSpline: return Interpolation.BSpline(s, i0, frac);
                case Interp.Sinc16:  return Interpolation.Sinc16(s, i0, frac);
                default:             return Interpolation.Sinc32(s, i0, frac);
            }
        }

        // 4-point Catmull-Rom between s[i] and s[i+1] (device data is padded).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Hermite(float[] s, int i, float t)
        {
            float p0 = s[i - 1], p1 = s[i], p2 = s[i + 1], p3 = s[i + 2];
            return p1 + 0.5f * t * (p2 - p0 + t * (2f * p0 - 5f * p1 + 4f * p2 - p3 + t * (3f * (p1 - p2) + p3 - p0)));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double Clamp01(double f) => f < 0.0 ? 0.0 : (f > 1.0 ? 1.0 : f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static double Rand01(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return (s >> 8) * (1.0 / 16777216.0);
        }
    }
}

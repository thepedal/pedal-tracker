// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - the sampler emulation engine.
//
// The model splits a classic sampler into the two halves its hardware had:
//
//   RECORDING / ADC  (AdcSettings, AdcProcessor, AdcBuilder)
//     Every wavetable layer is "re-recorded" into the emulated sampler's
//     memory: input gain, optional pre-emphasis, the input anti-alias filter
//     (or none at all), sampling at the machine's own rate, hard clipping at
//     full scale and quantisation (linear round / truncate, mu-law, A-law,
//     optional TPDF dither).  This is done once per layer per setting, off
//     the audio thread, and the result is a DeviceSnapshot: the sample data
//     exactly as the old machine would have held it.
//
//   RECONSTRUCTION / DAC  (DacRender, in Voice.cs, using Blep and Biquad here)
//     Playback steps through the device data the way the hardware did:
//       - Variable clock: one DAC clock per voice, its rate set by the pitch,
//         each device sample held until the next (zero-order hold).  The
//         images move with the pitch, as they did on samplers that pitched by
//         changing the clock.
//       - Fixed clock: one free-running DAC clock at the machine rate, the
//         voice pitch done by dropping/repeating samples (drop-sample) or by
//         linear interpolation between them.
//     Each held step is drawn with a band-limited step (BLEP), so the
//     staircase - and every image it makes below the engine's Nyquist - is
//     reproduced without the extra aliasing a naive staircase at the engine
//     rate would add.  After that: optional clock jitter (moves the steps),
//     DAC noise, the analogue reconstruction filter (off / 6 / 12 / 24 dB,
//     optional pitch tracking), de-emphasis, and the output stage drive.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace WDE.PedalTracker
{
    // ─────────────────────────────────────────────────────────────────────────
    //  ADC settings - immutable, compared by value.  A new instance is made
    //  whenever a Recording parameter changes; layers whose DeviceSnapshot
    //  was built with different settings are rebuilt in the background.
    // ─────────────────────────────────────────────────────────────────────────
    internal sealed record AdcSettings(
        int   SampleRate,     // Hz, the emulated machine's sampling rate
        int   Bits,           // 1..24
        int   Quantizer,      // 0 round, 1 truncate, 2 mu-law, 3 A-law, 4 companded (Mu)
        bool  Dither,         // TPDF dither before quantising
        int   Filter,         // input anti-alias filter: 0 none, 1 soft, 2 steep
        float GainDb,         // input gain before the converter (clips at 0 dBFS)
        bool  Emphasis,       // 50/15 us pre-emphasis (de-emphasis on playback)
        bool  Mono,           // sum to mono before recording
        // Machine models (v1.1).  FilterPoles > 0 overrides Filter with a
        // Butterworth of that order at FilterRatio x SampleRate.
        double Mu          = 0.0,    // compander constant for Quantizer 4
        double FilterRatio = 0.0,
        int    FilterPoles = 0,
        bool   SoftClip    = false, // analogue input stage soft-clips before the ADC
        bool   AsWave      = false); // keep each layer's own rate, if the machine can (SampleRate = its limit)

    /// <summary>
    /// A wavetable layer as the emulated sampler holds it: device-rate,
    /// quantised, clipped.  Immutable once published.
    /// </summary>
    internal sealed class DeviceSnapshot
    {
        public const int PAD = 4;

        public float[]     L;
        public float[]     R;          // same array as L when IsMono
        public bool        IsMono;
        public int         Length;     // device samples
        public int         Rate;       // device sample rate (Hz)
        public double      K;          // device samples per source sample
        public AdcSettings Settings;
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  RBJ biquad design helpers (lowpass) and a one-pole.  Coefficients are
    //  normalised (a0 = 1).  Used both offline (ADC filter) and per voice
    //  (reconstruction filter).
    // ─────────────────────────────────────────────────────────────────────────
    internal struct BiquadCoef
    {
        public float B0, B1, B2, A1, A2;

        public static BiquadCoef LowPass(double fc, double fs, double q)
        {
            double w0 = 2.0 * Math.PI * fc / fs;
            double cs = Math.Cos(w0), sn = Math.Sin(w0);
            double alpha = sn / (2.0 * q);
            double a0 = 1.0 + alpha;
            return new BiquadCoef
            {
                B0 = (float)((1.0 - cs) * 0.5 / a0),
                B1 = (float)((1.0 - cs) / a0),
                B2 = (float)((1.0 - cs) * 0.5 / a0),
                A1 = (float)(-2.0 * cs / a0),
                A2 = (float)((1.0 - alpha) / a0),
            };
        }

        /// <summary>One-pole lowpass via bilinear transform, packed as a biquad.</summary>
        public static BiquadCoef OnePole(double fc, double fs)
        {
            double k = Math.Tan(Math.PI * fc / fs);
            double b = k / (1.0 + k);
            return new BiquadCoef
            {
                B0 = (float)b, B1 = (float)b, B2 = 0f,
                A1 = (float)((k - 1.0) / (k + 1.0)), A2 = 0f,
            };
        }

        /// <summary>
        /// First-order shelf (1 + s*tz) / (1 + s*tp) via bilinear transform.
        /// tz = 50 us, tp = 15 us is the classic pre-emphasis; swapped it is
        /// the matching de-emphasis.
        /// </summary>
        public static BiquadCoef Shelf(double tz, double tp, double fs)
        {
            double c = 2.0 * fs;
            double b0 = 1.0 + c * tz, b1 = 1.0 - c * tz;
            double a0 = 1.0 + c * tp, a1 = 1.0 - c * tp;
            return new BiquadCoef
            {
                B0 = (float)(b0 / a0), B1 = (float)(b1 / a0), B2 = 0f,
                A1 = (float)(a1 / a0), A2 = 0f,
            };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Band-limited step table.
    //
    //  A step of height d at (fractional) time tau is added to the output as
    //  d * B(t - tau), where B is the integral of a Kaiser-windowed sinc
    //  (cutoff 0.45 of the engine rate, half-width D samples).  B is linear
    //  phase, so the DAC path runs D samples late; the dry path is delayed by
    //  the same D to stay aligned.
    //
    //  For a step at tau = i + f (0 <= f < 1) relative to output index i, the
    //  taps land on outputs i+1 .. i+2D with values B(k - f - D), k = 1..2D,
    //  and the full height d is added to the running level from output
    //  i+2D+1 on.  Table layout: [phase][k-1], phase = f * PHASES.
    // ─────────────────────────────────────────────────────────────────────────
    internal static class Blep
    {
        public const int D      = 32;          // half-width in engine samples
        public const int TAPS   = 2 * D;       // 64
        public const int PHASES = 1024;
        public const double CUTOFF = 0.45;     // cycles per engine sample
        public const double BETA   = 8.0;      // Kaiser beta (~80 dB stopband)

        static float[] _table;
        static readonly object _lock = new object();

        public static float[] Table { get { if (_table == null) Ensure(); return _table; } }

        public static void Ensure()
        {
            if (_table != null) return;
            lock (_lock)
            {
                if (_table != null) return;
                int grid = TAPS * PHASES;                  // points over [-D, D]
                var h = new double[grid + 1];
                double i0b = BesselI0(BETA);
                for (int g = 0; g <= grid; g++)
                {
                    double t = -D + (double)g / PHASES;
                    double x = 2.0 * CUTOFF * t;
                    double sinc = Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);
                    double r = t / D;
                    double w = (Math.Abs(r) >= 1.0) ? 0.0 : BesselI0(BETA * Math.Sqrt(1.0 - r * r)) / i0b;
                    h[g] = 2.0 * CUTOFF * sinc * w;
                }
                var B = new double[grid + 1];
                for (int g = 1; g <= grid; g++)
                    B[g] = B[g - 1] + (h[g - 1] + h[g]) * 0.5 / PHASES;
                double norm = B[grid];
                var tab = new float[PHASES * TAPS];
                for (int p = 0; p < PHASES; p++)
                    for (int k = 1; k <= TAPS; k++)
                        tab[p * TAPS + (k - 1)] = (float)(B[k * PHASES - p] / norm);
                _table = tab;
            }
        }

        static double BesselI0(double x)
        {
            double sum = 1.0, term = 1.0, q = x * x / 4.0;
            for (int k = 1; k < 64; k++)
            {
                term *= q / (k * (double)k);
                sum += term;
                if (term < sum * 1e-17) break;
            }
            return sum;
        }

        /// <summary>
        /// Add a band-limited step of height <paramref name="delta"/> at
        /// fractional time <paramref name="tau"/> (relative to output index
        /// <paramref name="i"/>, tau &gt;= -1) into the overlap-add buffers.
        /// </summary>
        public static void Step(float[] acc, float[] dlev, int i, double tau, float delta)
        {
            if (delta == 0f) return;
            int i0 = (int)Math.Floor(tau);
            int p  = (int)((tau - i0) * PHASES);
            if (p >= PHASES) { p -= PHASES; i0++; }
            int start = i + i0 + 1;
            if (start < 0) start = 0;                       // tau < -1 never happens; belt and braces
            float[] tab = _table;
            int t0 = p * TAPS;
            int vc = Vector<float>.Count;
            int k = 0;
            if (Vector.IsHardwareAccelerated)
            {
                var vd = new Vector<float>(delta);
                for (; k <= TAPS - vc; k += vc)
                {
                    var a = new Vector<float>(acc, start + k);
                    var b = new Vector<float>(tab, t0 + k);
                    (a + b * vd).CopyTo(acc, start + k);
                }
            }
            for (; k < TAPS; k++) acc[start + k] += tab[t0 + k] * delta;
            dlev[start + TAPS] += delta;
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  ADC: build a DeviceSnapshot from a WaveSnapshot.
    // ─────────────────────────────────────────────────────────────────────────
    internal static class AdcProcessor
    {
        public static readonly string[] QuantizerNames = { "Round", "Truncate", "µ-law", "A-law" };
        public static readonly string[] FilterNames    = { "None", "Soft", "Steep" };

        const double MU = 255.0;
        const double A  = 87.6;
        static readonly double LnMu1 = Math.Log(1.0 + MU);
        static readonly double LnA1  = 1.0 + Math.Log(A);

        /// <summary>
        /// Build the device image of one layer.  Returns null if
        /// <paramref name="cancel"/> reports true part-way through (the
        /// settings moved on, or the machine is going away).
        /// </summary>
        public static DeviceSnapshot Build(WaveSnapshot src, AdcSettings s, Func<bool> cancel)
        {
            if (src == null || s == null || src.Length <= 0 || src.SampleRate <= 0) return null;

            // The wave's own rate: no resampling and no input filter, so the
            // converter only quantises.  A layer above the limit is recorded at
            // the limit in the normal way.
            var saved = s;
            if (s.AsWave && src.SampleRate <= s.SampleRate)
                s = s with { SampleRate = src.SampleRate, Filter = 0, FilterPoles = 0 };

            int    n       = src.Length;
            double srcRate = src.SampleRate;
            int    devRate = Math.Max(500, s.SampleRate);
            double k       = devRate / srcRate;
            int    devLen  = Math.Max(1, (int)Math.Ceiling(n * k));
            bool   mono    = s.Mono || src.ChannelCount < 2;

            int pad = DeviceSnapshot.PAD;
            var outL = new float[devLen + 2 * pad];
            var outR = mono ? outL : new float[devLen + 2 * pad];

            // Scratch at source rate with two guard samples each side for the
            // cubic reader.
            var tmp = new float[n + 4];
            uint rng = 0x2545F491u ^ (uint)(src.SlotIndex * 7919 + src.RootNote * 131 + n);

            for (int ch = 0; ch < (mono ? 1 : 2); ch++)
            {
                if (!PrepareSource(src, s, ch, mono, tmp, cancel)) return null;
                var dst = ch == 0 ? outL : outR;
                if (!SampleAndQuantise(tmp, n, k, devLen, s, dst, pad, ref rng, cancel)) return null;
            }

            return new DeviceSnapshot
            {
                L = outL, R = outR, IsMono = mono,
                Length = devLen, Rate = devRate, K = k, Settings = saved,
            };
        }

        // Gain, mono sum, pre-emphasis and the anti-alias filter, at source rate.
        static bool PrepareSource(WaveSnapshot src, AdcSettings s, int ch, bool mono,
                                  float[] tmp, Func<bool> cancel)
        {
            int n = src.Length, head = src.PadHead;
            float gain = (float)Math.Pow(10.0, s.GainDb / 20.0);
            float[] a = src.L, b = src.R;

            tmp[0] = tmp[1] = 0f;
            tmp[n + 2] = tmp[n + 3] = 0f;
            if (mono && src.ChannelCount >= 2)
            {
                float g = gain * 0.5f;
                for (int i = 0; i < n; i++) tmp[i + 2] = (a[head + i] + b[head + i]) * g;
            }
            else
            {
                float[] c = (ch == 0) ? a : b;
                for (int i = 0; i < n; i++) tmp[i + 2] = c[head + i] * gain;
            }

            if (s.SoftClip)
            {
                // Input amplifier running out of headroom ahead of the
                // converter: a smooth curve that reaches 1.0 at about 1.5.
                for (int i = 2; i < n + 2; i++)
                {
                    float x = tmp[i];
                    tmp[i] = x > 1.5f ? 1f : x < -1.5f ? -1f : x - (4f / 27f) * x * x * x;
                }
            }

            double fs = src.SampleRate;
            if (s.Emphasis)
            {
                var e = BiquadCoef.Shelf(50e-6, 15e-6, fs);
                RunBiquad(tmp, 2, n, e);
            }

            // Anti-alias filter ahead of the (virtual) sample-and-hold.  Only
            // meaningful when the machine rate is below the source rate.
            if (s.FilterPoles > 0)
            {
                double fc = s.FilterRatio * s.SampleRate;
                if (fc < 0.49 * fs)
                    foreach (var q in ButterworthQs(s.FilterPoles))
                    {
                        if (cancel()) return false;
                        if (q < 0) RunBiquad(tmp, 2, n, BiquadCoef.OnePole(fc, fs));
                        else RunBiquad(tmp, 2, n, BiquadCoef.LowPass(fc, fs, q));
                    }
            }
            else if (s.Filter > 0)
            {
                double fc = (s.Filter == 1 ? 0.50 : 0.45) * s.SampleRate;
                if (fc < 0.49 * fs)
                {
                    if (s.Filter == 1)
                    {
                        RunBiquad(tmp, 2, n, BiquadCoef.LowPass(fc, fs, 0.7071));
                    }
                    else
                    {
                        // 8-pole Butterworth: four sections.
                        double[] qs = { 0.5098, 0.6013, 0.9000, 2.5629 };
                        foreach (var q in qs)
                        {
                            if (cancel()) return false;
                            RunBiquad(tmp, 2, n, BiquadCoef.LowPass(fc, fs, q));
                        }
                    }
                }
            }
            return !cancel();
        }

        /// <summary>
        /// Section Qs of an n-pole Butterworth lowpass; a negative entry
        /// stands for the extra one-pole section of an odd order.
        /// </summary>
        public static double[] ButterworthQs(int poles)
        {
            int pairs = poles / 2;
            var qs = new double[pairs + (poles & 1)];
            for (int k = 0; k < pairs; k++)
                qs[k] = 1.0 / (2.0 * Math.Cos((2.0 * k + 1.0) * Math.PI / (2.0 * poles)));
            if ((poles & 1) != 0) qs[pairs] = -1.0;
            return qs;
        }

        static void RunBiquad(float[] x, int off, int n, BiquadCoef c)
        {
            double z1 = 0, z2 = 0;
            for (int i = off; i < off + n; i++)
            {
                double v = x[i];
                double y = c.B0 * v + z1;
                z1 = c.B1 * v - c.A1 * y + z2;
                z2 = c.B2 * v - c.A2 * y;
                x[i] = (float)y;
            }
        }

        // Sample the prepared source at the device instants (cubic reader),
        // clip at full scale, quantise.
        static bool SampleAndQuantise(float[] tmp, int n, double k, int devLen, AdcSettings s,
                                      float[] dst, int pad, ref uint rng, Func<bool> cancel)
        {
            int    bits = Math.Clamp(s.Bits, 1, 24);
            double q    = Math.Pow(2.0, bits - 1);
            double invK = 1.0 / k;
            int    quant = s.Quantizer;
            bool   dither = s.Dither;

            for (int m = 0; m < devLen; m++)
            {
                if ((m & 0x3FFF) == 0 && m > 0 && cancel()) return false;

                double t  = m * invK;               // source position
                int    i0 = (int)t;
                double fr = t - i0;
                int    j  = i0 + 2;                 // tmp has 2 guard samples
                double x;
                if (j + 2 <= n + 3)
                {
                    double p0 = tmp[j - 1], p1 = tmp[j], p2 = tmp[j + 1], p3 = tmp[j + 2];
                    // Catmull-Rom
                    x = p1 + 0.5 * fr * (p2 - p0 + fr * (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3
                                          + fr * (3.0 * (p1 - p2) + p3 - p0)));
                }
                else x = (j < tmp.Length) ? tmp[j] : 0.0;

                // Converter full scale.
                if (x > 1.0) x = 1.0; else if (x < -1.0) x = -1.0;

                double dith = 0.0;
                if (dither)
                {
                    dith = (Rand01(ref rng) - Rand01(ref rng)) / q;   // TPDF, +-1 LSB
                }
                dst[pad + m] = (float)Quantise(x, q, bits, quant, dith, s.Mu);
            }
            return true;
        }

        public static double Quantise(double x, double q, int bits, int mode, double dith, double mu = 0.0)
        {
            if (bits >= 24 && mode < 2 && dith == 0.0) return x;   // effectively transparent

            switch (mode)
            {
                case 5: return YmQuant(x, YmSingle);   // YM2149 volume register, one channel
                case 6: return YmQuant(x, YmTriple);   // three channels summed (table replay)
                case 4: // general compander (non-linear converters, companded storage)
                {
                    if (mu <= 0.0) return QuantLinear(x + dith, q, bits, false);
                    double lm = Math.Log(1.0 + mu);
                    double c = Math.Sign(x) * Math.Log(1.0 + mu * Math.Abs(x)) / lm;
                    c = QuantLinear(c + dith, q, bits, false);
                    return Math.Sign(c) * (Math.Exp(Math.Abs(c) * lm) - 1.0) / mu;
                }
                case 2: // mu-law, quantised in the compressed domain
                {
                    double c = Math.Sign(x) * Math.Log(1.0 + MU * Math.Abs(x)) / LnMu1;
                    c = QuantLinear(c + dith, q, bits, false);
                    return Math.Sign(c) * (Math.Pow(1.0 + MU, Math.Abs(c)) - 1.0) / MU;
                }
                case 3: // A-law
                {
                    double ax = Math.Abs(x);
                    double c = ax < 1.0 / A ? A * ax / LnA1 : (1.0 + Math.Log(A * ax)) / LnA1;
                    c = Math.Sign(x) * c;
                    c = QuantLinear(c + dith, q, bits, false);
                    double ac = Math.Abs(c);
                    double e = ac < 1.0 / LnA1 ? ac * LnA1 / A : Math.Exp(ac * LnA1 - 1.0) / A;
                    return Math.Sign(c) * e;
                }
                case 1:
                    return QuantLinear(x + dith, q, bits, true);
                default:
                    return QuantLinear(x + dith, q, bits, false);
            }
        }

        // ── YM2149 sample replay ──────────────────────────────────────────
        // The chip has no DAC: samples were played by writing the 4-bit
        // volume register at the replay rate.  Its levels are logarithmic,
        // halving every two steps (0 = silent).  Replay routines either used
        // one channel (16 levels) or summed all three through a lookup table.
        // The output is unipolar; the sample is mapped onto 0..1 and back.
        static readonly double[] YmSingle = BuildYm(false);
        static readonly double[] YmTriple = BuildYm(true);

        static double YmLevel(int v) => v == 0 ? 0.0 : Math.Pow(2.0, (v - 15) / 2.0);

        static double[] BuildYm(bool three)
        {
            var set = new SortedSet<double>();
            if (!three) for (int v = 0; v < 16; v++) set.Add(YmLevel(v));
            else
                for (int a = 0; a < 16; a++)
                    for (int b = 0; b < 16; b++)
                        for (int c = 0; c < 16; c++)
                            set.Add(Math.Round((YmLevel(a) + YmLevel(b) + YmLevel(c)) / 3.0, 9));
            var arr = new double[set.Count];
            set.CopyTo(arr);
            return arr;
        }

        static double YmQuant(double x, double[] levels)
        {
            double u = (Math.Clamp(x, -1.0, 1.0) + 1.0) * 0.5;
            int i = Array.BinarySearch(levels, u);
            if (i < 0)
            {
                i = ~i;
                if (i >= levels.Length) i = levels.Length - 1;
                else if (i > 0 && u - levels[i - 1] < levels[i] - u) i--;
            }
            return levels[i] * 2.0 - 1.0;
        }

        static double QuantLinear(double x, double q, int bits, bool truncate)
        {
            if (bits <= 1)
                return x >= 0.0 ? 0.5 : -0.5;               // 1 bit: sign only (mid-rise)
            double v = truncate ? Math.Floor(x * q) : Math.Round(x * q, MidpointRounding.AwayFromZero);
            if (v > q - 1.0) v = q - 1.0;                   // two's complement range
            if (v < -q) v = -q;
            return v / q;
        }

        static double Rand01(ref uint s)
        {
            s ^= s << 13; s ^= s >> 17; s ^= s << 5;
            return (s >> 8) * (1.0 / 16777216.0);
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  Background builder.  One thread per machine; it sleeps until kicked,
    //  then (re)builds every cached layer whose DeviceSnapshot is missing or
    //  was made with other settings.  A settings change part-way through a
    //  build abandons that build and starts again with the newest settings,
    //  so dragging a Recording knob coalesces into one final rebuild.
    // ─────────────────────────────────────────────────────────────────────────
    internal sealed class AdcBuilder : IDisposable
    {
        readonly Func<AdcSettings>                _current;
        readonly Func<List<WaveSnapshot>>         _layers;
        readonly Action                           _prepare;
        readonly AutoResetEvent                   _kick = new AutoResetEvent(false);
        readonly Thread                           _thread;
        volatile bool                             _stop;

        /// <summary>Layers waiting for (or in) a rebuild - for the GUI.</summary>
        public volatile int Pending;

        public AdcBuilder(Func<AdcSettings> current, Func<List<WaveSnapshot>> layers, Action prepare = null)
        {
            _current = current;
            _layers  = layers;
            _prepare = prepare;
            _thread  = new Thread(Run)
            {
                IsBackground = true,
                Name         = "Pedal Tracker - ADC builder",
                Priority     = ThreadPriority.BelowNormal,
            };
        }

        /// <summary>
        /// Safe to call from the audio thread.  The thread itself starts on
        /// the first kick, so a machine that never turns the emulation on
        /// never runs one.
        /// </summary>
        public void Kick()
        {
            if (_stop) return;
            if (Volatile.Read(ref _started) == 0 && Interlocked.CompareExchange(ref _started, 1, 0) == 0)
                _thread.Start();
            _kick.Set();
        }
        int _started;
        internal bool ThreadStarted => Volatile.Read(ref _started) != 0;

        void Run()
        {
            while (!_stop)
            {
                _kick.WaitOne();
                if (_stop) break;
                try { _prepare?.Invoke(); } catch { }
                try { BuildAll(); } catch { /* never let the builder die */ }
            }
        }

        void BuildAll()
        {
            for (int pass = 0; pass < 8 && !_stop; pass++)
            {
                var s = _current();
                if (s == null) { Pending = 0; return; }       // emulation is off
                List<WaveSnapshot> layers;
                try { layers = _layers(); } catch { return; }

                int todo = 0;
                foreach (var l in layers) if (!Fresh(l, s)) todo++;
                Pending = todo;
                if (todo == 0) return;

                bool moved = false;
                foreach (var l in layers)
                {
                    if (_stop) return;
                    if (Fresh(l, s)) continue;
                    var dev = AdcProcessor.Build(l, s, () => _stop || !s.Equals(_current()));
                    if (dev == null) { moved = true; break; }
                    l.Device = dev;
                    if (Pending > 0) Pending--;
                }
                if (!moved && s.Equals(_current())) { Pending = 0; return; }
            }
        }

        internal static bool Fresh(WaveSnapshot l, AdcSettings s)
        {
            var d = l.Device;
            return d != null && s.Equals(d.Settings);
        }

        public void Dispose()
        {
            _stop = true;
            try { _kick.Set(); } catch { }
        }
    }

    /// <summary>
    /// Per-block Reconstruction settings, read once per Work() from the
    /// machine's parameters (or its machine model) and handed to every voice.
    /// </summary>
    internal struct DacBlock
    {
        public int    Clock;          // 0 variable, 1 fixed drop-sample, 2 fixed linear, 3 fixed hermite
        public double ClockPhase;     // shared fixed clock, phase at block start [0,1)
        public double ClockInc;       // fixed clock periods per engine sample
        public double FixedClock;     // fixed output clock in Hz (may differ from the record rate)
        public int    DevRate;        // machine rate from the current settings
        public float  Jitter;         // 0..1

        // Reconstruction (anti-imaging) filter after the DAC.
        public int    ReconType;      // FilterUnit type
        public float  ReconCutoff;    // fraction of the basis clock's Nyquist
        public float  ReconRes;       // 0..1
        public bool   ReconTrack;     // basis = the voice clock (variable clock only)

        // Voice filter (the machine's own VCF / digital filter), fixed in Hz.
        public int    VoiceType;      // FilterUnit type, 0 = none
        public float  VoiceFc;        // Hz
        public float  VoiceRes;       // 0..1
        public float  VoiceDyn;       // extra cutoff at note start (x fc), decays away
        public float  VoiceDynTau;    // seconds

        public bool   DeEmphasis;
        public BiquadCoef DeEmph;     // 15/50 us shelf at the engine rate
        public float  Drive;          // 0..1
        public float  DcR;            // DC blocker pole for the drive stage
        public float  Noise;          // linear amplitude
        public float  Level;          // linear
        public float  Wet;            // 0..1
        public double EngineRate;

        // Home computers (v1.1)
        public double PeriodClock;    // > 0: the voice clock is this / an integer period (Paula)
        public int    MinPeriod;      // fastest period the chip can run
        public int    VolumeSteps;    // > 0: voice volume quantised to this many steps, max 1.0
        public int    Pan;            // 0 centre, 1 hard left, 2 hard right
    }

    // ─────────────────────────────────────────────────────────────────────────
    //  One filter stage, stereo, with its own state.  Types:
    //    0 off, 1 one-pole, 2 two-pole (res), 3 three-pole Butterworth,
    //    4 four-pole Butterworth (res), 6 six-pole Butterworth,
    //    7 analogue ladder (four-pole, resonant, saturating),
    //    8 clean ladder (four-pole, resonant; digital filters modelled on analogue)
    // ─────────────────────────────────────────────────────────────────────────
    internal sealed class FilterUnit
    {
        public const int OFF = 0, POLE1 = 1, POLE2 = 2, POLE3 = 3, POLE4 = 4, POLE6 = 6, LADDER = 7, LADDER_CLEAN = 8;
        public static readonly string[] TypeNames =
            { "none", "1-pole", "2-pole", "3-pole", "4-pole", "?", "6-pole", "analogue 4-pole ladder", "digital 4-pole" };

        public int   Type = -1;
        public float Fc = -1f, Res = -1f;
        int nsec;
        readonly BiquadCoef[] sec = new BiquadCoef[3];
        readonly float[] z = new float[12];        // [section*4 + ch*2 + {0,1}]
        float lg, lk, lcomp;                       // ladder: G, feedback, gain compensation
        readonly float[] ls = new float[8];        // ladder: [ch*4 + stage]

        public void Reset()
        {
            Array.Clear(z, 0, z.Length);
            Array.Clear(ls, 0, ls.Length);
        }

        public void Configure(int type, double fc, double res, double fs)
        {
            double hi = 0.45 * fs;
            if (fc > hi) fc = hi;
            if (fc < 20.0) fc = 20.0;
            if (type == Type && (float)res == Res && Math.Abs(fc - Fc) < 0.002 * fc) return;
            if (type != Type) Reset();
            Type = type; Fc = (float)fc; Res = (float)res;
            switch (type)
            {
                case POLE1: nsec = 1; sec[0] = BiquadCoef.OnePole(fc, fs); break;
                case POLE2: nsec = 1; sec[0] = BiquadCoef.LowPass(fc, fs, 0.7071 + res * 6.0); break;
                case POLE3: nsec = 2; sec[0] = BiquadCoef.OnePole(fc, fs); sec[1] = BiquadCoef.LowPass(fc, fs, 1.0); break;
                case POLE4:
                    nsec = 2;
                    sec[0] = BiquadCoef.LowPass(fc, fs, 0.5412);
                    sec[1] = BiquadCoef.LowPass(fc, fs, 1.3066 + res * 6.0);
                    break;
                case POLE6:
                    nsec = 3;
                    sec[0] = BiquadCoef.LowPass(fc, fs, 0.5176);
                    sec[1] = BiquadCoef.LowPass(fc, fs, 0.7071);
                    sec[2] = BiquadCoef.LowPass(fc, fs, 1.9319);
                    break;
                case LADDER:
                case LADDER_CLEAN:
                {
                    double g = Math.Tan(Math.PI * fc / fs);
                    lg = (float)(g / (1.0 + g));
                    lk = (float)(3.6 * Math.Clamp(res, 0.0, 1.0));
                    lcomp = 1f + 0.35f * lk;
                    nsec = 0;
                    break;
                }
                default: nsec = 0; break;
            }
        }

        public float Process(float x, int ch)
        {
            switch (Type)
            {
                case OFF: return x;
                case LADDER:
                case LADDER_CLEAN: return Ladder(x, ch, Type == LADDER);
            }
            int zb = ch * 2;
            for (int k = 0; k < nsec; k++)
            {
                ref BiquadCoef c = ref sec[k];
                int o = k * 4 + zb;
                float y = c.B0 * x + z[o];
                z[o]     = c.B1 * x - c.A1 * y + z[o + 1];
                z[o + 1] = c.B2 * x - c.A2 * y;
                x = y;
            }
            return x;
        }

        // Zero-delay-feedback four-pole ladder (Zavalishin's TPT form),
        // with a saturating input stage for the analogue variant.
        float Ladder(float x, int ch, bool analogue)
        {
            int b = ch * 4;
            float G = lg, k = lk;
            float S1 = ls[b] * (1f - G), S2 = ls[b + 1] * (1f - G), S3 = ls[b + 2] * (1f - G), S4 = ls[b + 3] * (1f - G);
            float G2 = G * G, G4 = G2 * G2;
            float sigma = G2 * G * S1 + G2 * S2 + G * S3 + S4;
            float y4 = (G4 * x + sigma) / (1f + k * G4);
            float u = x - k * y4;
            // Analogue: the input stage saturates.  Digital: a gentle limiter
            // in the same place keeps full resonance from running away.
            u = analogue ? FastTanh(u) : 2f * FastTanh(0.5f * u);
            float y = u;
            for (int i = 0; i < 4; i++)
            {
                float v = (y - ls[b + i]) * G;
                float o = v + ls[b + i];
                ls[b + i] = o + v;
                y = o;
            }
            return y * lcomp;
        }

        static float FastTanh(float x)
        {
            if (x > 3f) return 1f;
            if (x < -3f) return -1f;
            float x2 = x * x;
            return x * (27f + x2) / (27f + 9f * x2);
        }
    }
}

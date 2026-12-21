// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Headless checks for the sampler emulation in Pedal Tracker.  Not part of the machine
// build (the main csproj removes tests/**).  Run:
//   dotnet run --project tests/DacTests.csproj -c Release
//
// Each check prints PASS/FAIL with the measured numbers.

using System;
using System.Diagnostics;
using System.Threading;

namespace WDE.PedalTracker.Tests
{
    internal static class DacTests
    {
        const double ENGINE = 48000.0;
        static int _fail;

        static int Main()
        {
            Blep.Ensure();
            Interpolation.EnsureSinc16();
            Interpolation.EnsureSinc32();

            BlepStep();
            QuantiserSnr();
            VariableClockImagesAndAliasing();
            FixedClockDropSample();
            ReconFilterAttenuatesImages();
            LoopsAndRetriggerAreClean();
            DryWetAlignment();
            BuilderCoalesces();
            Cpu();
            EveryModelPlays();
            CompandedConverters();
            SpChannelsDiffer();
            EpsEngineRate();
            LadderStable();
            CpuHeaviestModel();
            PaulaPeriodGrid();
            PaulaPanAndVolume();
            AmigaFilters();
            AmigaOutputIsClean();
            YmTables();
            SteFilter();
            CasioSk();
            VssFuzz();
            MirageScanRate();
            Sp202LoFi();

            Console.WriteLine(_fail == 0 ? "\nALL PASS" : $"\n{_fail} FAILED");
            return _fail == 0 ? 0 : 1;
        }

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) _fail++;
        }

        // ── helpers ──────────────────────────────────────────────────────────
        static WaveSnapshot Sine(double freq, double rate, int n, double amp = 0.8, bool loop = false,
                                 bool ping = false, bool stereo = false, int loopStart = -1, int loopEnd = -1)
        {
            int pad = WavetableAccess.MAX_PAD;
            var L = new float[n + 2 * pad];
            var R = new float[n + 2 * pad];
            for (int i = 0; i < n; i++)
            {
                L[pad + i] = (float)(amp * Math.Sin(2 * Math.PI * freq * i / rate));
                R[pad + i] = stereo ? (float)(amp * Math.Cos(2 * Math.PI * freq * i / rate)) : L[pad + i];
            }
            return new WaveSnapshot
            {
                SlotIndex = 1, Name = "sine", ChannelCount = stereo ? 2 : 1, SampleRate = (int)rate,
                RootNote = 60, Length = n,
                LoopStart = loop ? (loopStart >= 0 ? loopStart : n / 4) : 0,
                LoopEnd   = loop ? (loopEnd   >= 0 ? loopEnd   : n - n / 8) : n,
                Looped = loop, PingPong = ping, Volume = 1f, L = L, R = R, PadHead = pad, PadTail = pad,
            };
        }

        static AdcSettings Adc(int rate, int bits = 24, int quant = 0, int filter = 0)
            => new AdcSettings(rate, bits, quant, false, filter, 0f, false, false);

        static DacBlock Block(int clock = 0, int filter = 0, float cutoff = 0.9f, bool track = true,
                              int devRate = 8000, float wet = 1f, float drive = 0f, float jitter = 0f)
            => new DacBlock
            {
                Clock = clock, ClockPhase = 0, ClockInc = devRate / ENGINE, FixedClock = devRate, DevRate = devRate,
                Jitter = jitter, ReconType = filter == 0 ? FilterUnit.OFF : filter == 1 ? FilterUnit.POLE1
                                          : filter == 2 ? FilterUnit.POLE2 : FilterUnit.POLE4,
                ReconCutoff = cutoff, ReconRes = 0f, ReconTrack = track,
                DeEmphasis = false, DeEmph = BiquadCoef.Shelf(15e-6, 50e-6, ENGINE), Drive = drive,
                DcR = (float)(1.0 - 2.0 * Math.PI * 10.0 / ENGINE), Noise = 0f, Level = 1f, Wet = wet,
                EngineRate = ENGINE,
            };

        static Voice Start(WaveSnapshot snap, int midi = 60)
        {
            var v = new Voice();
            v.Reset();
            v.Snap = snap;
            v.Increment = VoiceRender.IncrementFor(midi, snap, ENGINE);
            v.BaseIncrement = v.Increment;
            v.CurrentMidi = midi;
            v.Active = true;
            v.CurrentGain = 1f;          // skip the attack ramp for measurements
            v.TargetGain = 1f;
            v.Volume = 1f;
            v.Dac.NeedsReset = true;
            return v;
        }

        static float[] Run(Voice v, int total, DacBlock p, int block = 256, Interp interp = Interp.Cubic)
        {
            var outL = new float[total];
            var bl = new float[block]; var br = new float[block];
            for (int done = 0; done < total; done += block)
            {
                int n = Math.Min(block, total - done);
                Array.Clear(bl, 0, n); Array.Clear(br, 0, n);
                DacRender.Render(v, bl, br, n, interp, in p);
                Array.Copy(bl, 0, outL, done, n);
                double ph = p.ClockPhase + n * p.ClockInc;
                p.ClockPhase = ph - Math.Floor(ph);
            }
            return outL;
        }

        // Amplitude of one frequency (Hann window, single-bin DFT).
        static double Level(float[] x, int start, int len, double freq)
        {
            double re = 0, im = 0, wsum = 0;
            for (int i = 0; i < len; i++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (len - 1));
                double a = 2 * Math.PI * freq * i / ENGINE;
                re += x[start + i] * w * Math.Cos(a);
                im -= x[start + i] * w * Math.Sin(a);
                wsum += w;
            }
            return 2.0 * Math.Sqrt(re * re + im * im) / wsum;
        }

        static double Db(double a) => 20.0 * Math.Log10(Math.Max(a, 1e-12));

        // ── checks ───────────────────────────────────────────────────────────
        static void BlepStep()
        {
            var acc = new float[DacState.BUF];
            var dl  = new float[DacState.BUF];
            Blep.Step(acc, dl, 0, 0.37, 1f);
            float bas = 0f, max = 0f, first = 0f, last = 0f;
            for (int i = 0; i < 2 * Blep.TAPS; i++)
            {
                bas += dl[i];
                float y = bas + acc[i];
                if (i == 0) first = y;
                if (y > max) max = y;
                last = y;
            }
            Check(Math.Abs(first) < 1e-3 && Math.Abs(last - 1f) < 1e-6 && max < 1.12f,
                  $"band-limited step: starts {first:F4}, settles {last:F6}, overshoot {(max - 1) * 100:F1} %");
        }

        static void QuantiserSnr()
        {
            var src = Sine(997, 48000, 48000, amp: 0.99);
            foreach (var (bits, quant, expect, label) in new[]
                     { (8, 0, 49.9, "8-bit round"), (12, 0, 74.0, "12-bit round"), (16, 0, 98.1, "16-bit round"),
                       (8, 2, 37.0, "8-bit mu-law") })
            {
                var dev = AdcProcessor.Build(src, Adc(48000, bits, quant), () => false);
                double sig = 0, err = 0;
                int pad = DeviceSnapshot.PAD;
                for (int i = 1000; i < 47000; i++)
                {
                    double s = src.L[src.PadHead + i];
                    double e = dev.L[pad + i] - s;
                    sig += s * s; err += e * e;
                }
                double snr = 10 * Math.Log10(sig / err);
                bool ok = quant == 0 ? Math.Abs(snr - expect) < 2.0 : snr > expect - 3 && snr < expect + 6;
                Check(ok, $"{label} SNR {snr:F1} dB (theory ~{expect:F1})");
            }

            // mu-law keeps quiet signals cleaner than linear 8-bit.
            var quiet = Sine(997, 48000, 48000, amp: 0.02);
            double SnrOf(int quant)
            {
                var d = AdcProcessor.Build(quiet, Adc(48000, 8, quant), () => false);
                double s2 = 0, e2 = 0;
                for (int i = 1000; i < 47000; i++)
                {
                    double s = quiet.L[quiet.PadHead + i], e = d.L[DeviceSnapshot.PAD + i] - s;
                    s2 += s * s; e2 += e * e;
                }
                return 10 * Math.Log10(s2 / e2);
            }
            double lin = SnrOf(0), mu = SnrOf(2);
            Check(mu > lin + 10, $"quiet -34 dB tone: mu-law {mu:F1} dB vs linear {lin:F1} dB");
        }

        static void VariableClockImagesAndAliasing()
        {
            // 1100 Hz recorded at 7 kHz, played at the root pitch.  A held
            // (zero-order) output has images at k*7000 +- 1100 with sinc
            // weights; the ones above 24 kHz must not fold back.
            var src = Sine(1100, 48000, 48000 * 2);
            var dev = AdcProcessor.Build(src, Adc(7000), () => false);
            src.Device = dev;
            var v = Start(src);
            var y = Run(v, 48000, Block(devRate: 7000));
            int s0 = 8000, len = 32768;
            double f = Level(y, s0, len, 1100);
            double SincRel(double fr) => Math.Abs(Math.Sin(Math.PI * fr / 7000) / (Math.PI * fr / 7000))
                                        / (Math.Sin(Math.PI * 1100 / 7000) / (Math.PI * 1100 / 7000));
            double i59 = Level(y, s0, len, 5900), i81 = Level(y, s0, len, 8100), i129 = Level(y, s0, len, 12900);
            Console.WriteLine($"      fundamental {Db(f):F1} dB; images 5.9k {Db(i59 / f):F1} (theory {Db(SincRel(5900)):F1}), " +
                              $"8.1k {Db(i81 / f):F1} ({Db(SincRel(8100)):F1}), 12.9k {Db(i129 / f):F1} ({Db(SincRel(12900)):F1})");
            bool imagesOk = Math.Abs(Db(i59 / f) - Db(SincRel(5900))) < 0.5 &&
                            Math.Abs(Db(i81 / f) - Db(SincRel(8100))) < 0.5 &&
                            Math.Abs(Db(i129 / f) - Db(SincRel(12900))) < 0.5;
            Check(imagesOk, "variable clock: zero-order-hold images at the expected levels");

            // Folded images (29.1k -> 18.9k, 26.9k -> 21.1k would be 21.1k).
            double a189 = Level(y, s0, len, 18900);
            double a160 = Level(y, s0, len, 16000);              // nothing should be here
            Check(Db(a189 / f) < -75 && Db(a160 / f) < -90,
                  $"variable clock: no fold-back aliasing (18.9k {Db(a189 / f):F1} dB, 16k floor {Db(a160 / f):F1} dB)");

            // The same with a naive staircase at the engine rate would alias:
            // show the difference for the record.
            var naive = new float[48000];
            int pad = DeviceSnapshot.PAD;
            for (int i = 0; i < naive.Length; i++)
            {
                int idx = (int)(i * 7000.0 / ENGINE);
                naive[i] = dev.L[pad + Math.Min(idx, dev.Length - 1)];
            }
            double n189 = Level(naive, s0, len, 18900), nf = Level(naive, s0, len, 1100);
            double n160 = Level(naive, s0, len, 16000);
            Console.WriteLine($"      (naive staircase for comparison: 18.9k {Db(n189 / nf):F1} dB, 16k {Db(n160 / nf):F1} dB)");
        }

        static void FixedClockDropSample()
        {
            // Fixed 8 kHz clock, note an octave up: the drop-sample engine
            // plays every other device sample, so 1 kHz becomes 2 kHz, and the
            // images sit at the fixed clock (8k +- 2k), not at a moved one.
            var src = Sine(1000, 48000, 48000 * 3);
            src.Device = AdcProcessor.Build(src, Adc(8000), () => false);
            var v = Start(src, 72);
            var y = Run(v, 48000, Block(clock: 1, devRate: 8000));
            int s0 = 8000, len = 32768;
            double f2 = Level(y, s0, len, 2000), f6 = Level(y, s0, len, 6000), f10 = Level(y, s0, len, 10000);
            double f1 = Level(y, s0, len, 1000);
            Check(Db(f2) > -4 && Db(f6 / f2) < -6 && Db(f6 / f2) > -20 && Db(f1 / f2) < -60,
                  $"fixed drop-sample: 2 kHz at {Db(f2):F1} dB, image 6k {Db(f6 / f2):F1} dB, 10k {Db(f10 / f2):F1} dB, 1k {Db(f1 / f2):F1} dB");

            // At a fifth up the positions fall between device samples:
            // drop-sample repeats/skips (pitch-dependent distortion), linear
            // interpolates.  Compare the non-harmonic junk between the tone
            // and the clock image (8000 - 1498 = 6502 Hz, outside the scan).
            double fifth = 1000 * Math.Pow(2, 7 / 12.0);
            double Junk(int clock)
            {
                var vv = Start(src, 67);
                var yy = Run(vv, 48000, Block(clock: clock, devRate: 8000));
                double sig = Level(yy, s0, len, fifth), junk = 0;
                for (double fq = 100; fq < 6000; fq += 23.0)
                    if (Math.Abs(fq - fifth) > 150) junk = Math.Max(junk, Level(yy, s0, len, fq));
                return Db(junk / sig);
            }
            double jd = Junk(1), jl = Junk(2);
            Check(jl < jd - 6, $"fixed clock at a fifth: worst spur {jd:F1} dB drop-sample, {jl:F1} dB linear");
        }

        static void ReconFilterAttenuatesImages()
        {
            var src = Sine(1100, 48000, 48000 * 2);
            src.Device = AdcProcessor.Build(src, Adc(7000), () => false);
            int s0 = 8000, len = 32768;
            double ImageRel(int type)
            {
                var v = Start(src);
                var y = Run(v, 48000, Block(filter: type, devRate: 7000, cutoff: 0.9f));
                return Db(Level(y, s0, len, 5900) / Level(y, s0, len, 1100));
            }
            double off = ImageRel(0), f6 = ImageRel(1), f12 = ImageRel(2), f24 = ImageRel(3);
            Check(f6 < off - 3 && f12 < f6 - 3 && f24 < f12 - 3,
                  $"reconstruction filter on the 5.9k image: off {off:F1}, 6 dB {f6:F1}, 12 dB {f12:F1}, 24 dB {f24:F1}");
        }

        static void LoopsAndRetriggerAreClean()
        {
            // A 480 Hz sine (100-sample period at 48 kHz) looped over a whole
            // number of periods, so the source itself has no jump.  The DAC
            // output can then only move by about one held step per engine
            // sample (two when drop-sample skips a sample), plus the overlap
            // of neighbouring band-limited steps.
            foreach (var ping in new[] { false, true })
            foreach (var clock in new[] { 0, 1, 2 })
            {
                var src = Sine(480, 48000, 30000, loop: true, ping: ping, stereo: true, loopStart: 7500, loopEnd: 26300);
                src.Device = AdcProcessor.Build(src, Adc(22050, 12), () => false);
                var v = Start(src, 64);
                var p = Block(clock: clock, filter: 3, devRate: 22050, jitter: 0.2f);
                var y = Run(v, 48000 * 4, p, block: 200);
                bool finite = true; double maxStep = 0, peak = 0;
                for (int i = 1; i < y.Length; i++)
                {
                    if (!float.IsFinite(y[i])) { finite = false; break; }
                    if (i > 2000) maxStep = Math.Max(maxStep, Math.Abs(y[i] - y[i - 1]));
                    peak = Math.Max(peak, Math.Abs(y[i]));
                }
                double played = 480.0 * Math.Pow(2, 4 / 12.0);
                double held = 2 * Math.PI * played / 22050.0 * 0.8;          // one device step
                double limit = 1.6 * (clock == 1 ? 2.0 : 1.0) * held;
                Check(finite && v.Active && maxStep < limit,
                      $"loop {(ping ? "ping-pong" : "forward")}, clock {clock}: peak {peak:F3}, max step {maxStep:F4} (limit {limit:F4})");
            }

            // Drive and jitter at the top of their range stay finite and bounded.
            {
                var src = Sine(480, 48000, 30000, loop: true, stereo: true, loopStart: 7500, loopEnd: 26300);
                src.Device = AdcProcessor.Build(src, Adc(16000, 8), () => false);
                var v = Start(src, 64);
                var y = Run(v, 48000 * 2, Block(clock: 0, filter: 2, devRate: 16000, drive: 1f, jitter: 1f));
                bool finite = true; double peak = 0;
                foreach (var x in y) { if (!float.IsFinite(x)) finite = false; peak = Math.Max(peak, Math.Abs(x)); }
                Check(finite && peak < 1.5, $"full drive and jitter: finite, peak {peak:F3}");
            }

            // Retrigger while sounding: the deferred-trigger fade must stay click free.
            var s2 = Sine(220, 48000, 48000 * 2);
            s2.Device = AdcProcessor.Build(s2, Adc(26040, 12), () => false);
            var vr = Start(s2);
            var pr = Block(devRate: 26040, filter: 2);
            var buf = new float[256]; var bufR = new float[256];
            double worst = 0; float prev = 0f; bool okR = true;
            for (int b = 0; b < 400; b++)
            {
                if (b % 37 == 10)
                {
                    vr.HasPendingTrigger = true; vr.PendingSnap = s2; vr.PendingMidi = 60 + (b % 5);
                    vr.PendingPos = 0; vr.TargetGain = 0f;
                }
                Array.Clear(buf, 0, 256); Array.Clear(bufR, 0, 256);
                DacRender.Render(vr, buf, bufR, 256, Interp.Cubic, in pr);
                for (int i = 0; i < 256; i++)
                {
                    if (!float.IsFinite(buf[i])) okR = false;
                    worst = Math.Max(worst, Math.Abs(buf[i] - prev));
                    prev = buf[i];
                }
            }
            Check(okR && worst < 0.08, $"retrigger while sounding: max sample step {worst:F4}");
        }

        static void DryWetAlignment()
        {
            // Machine rate = source rate, 24 bits: the DAC path is the source
            // held for one sample (a half-sample delay).  With the dry side
            // delayed by Blep.D the two should line up to within a sample.
            var src = Sine(300, 48000, 48000);
            src.Device = AdcProcessor.Build(src, Adc(48000, 24), () => false);
            var wet = Run(Start(src), 20000, Block(devRate: 48000, wet: 1f));
            var dry = Run(Start(src), 20000, Block(devRate: 48000, wet: 0f));
            int bestLag = 0; double best = double.MinValue;
            for (int lag = -4; lag <= 4; lag++)
            {
                double c = 0;
                for (int i = 2000; i < 18000; i++) c += wet[i] * dry[i + lag];
                if (c > best) { best = c; bestLag = lag; }
            }
            Check(Math.Abs(bestLag) <= 1, $"dry/wet alignment: best lag {bestLag} samples");
        }

        static void BuilderCoalesces()
        {
            var layers = new System.Collections.Generic.List<WaveSnapshot>();
            for (int i = 0; i < 6; i++) layers.Add(Sine(200 + 50 * i, 44100, 200000));
            AdcSettings cur = Adc(8000);
            using var b = new AdcBuilder(() => Volatile.Read(ref cur), () => new System.Collections.Generic.List<WaveSnapshot>(layers));
            var sw = Stopwatch.StartNew();
            for (int r = 8000; r <= 44000; r += 3000) { Volatile.Write(ref cur, Adc(r, 12)); b.Kick(); Thread.Sleep(3); }
            var final = Adc(31250, 10, 2, 2);
            Volatile.Write(ref cur, final); b.Kick();
            while (sw.ElapsedMilliseconds < 10000)
            {
                bool all = true;
                foreach (var l in layers) if (l.Device == null || !final.Equals(l.Device.Settings)) all = false;
                if (all && b.Pending == 0) break;
                Thread.Sleep(5);
            }
            bool done = true;
            foreach (var l in layers) if (l.Device == null || !final.Equals(l.Device.Settings)) done = false;
            Check(done, $"builder: settles on the final settings after rapid changes ({sw.ElapsedMilliseconds} ms for 6 x 200k-sample layers)");
        }

        static void Cpu()
        {
            // 16 stereo voices, variable clock, 24 dB tracking filter, drive,
            // jitter, notes spread over two octaves.  Report the real-time load.
            var src = Sine(330, 44100, 44100 * 4, loop: true, stereo: true);
            src.Device = AdcProcessor.Build(src, Adc(32000, 12), () => false);
            var voices = new Voice[16];
            for (int t = 0; t < 16; t++) voices[t] = Start(src, 52 + t * 2);
            var p = Block(filter: 3, devRate: 32000, drive: 0.3f, jitter: 0.1f);
            var l = new float[256]; var r = new float[256];
            int blocks = (int)(ENGINE * 10 / 256);
            // warm up
            for (int b = 0; b < 200; b++) foreach (var v in voices) DacRender.Render(v, l, r, 256, Interp.Cubic, in p);
            var sw = Stopwatch.StartNew();
            for (int b = 0; b < blocks; b++)
            {
                Array.Clear(l, 0, 256); Array.Clear(r, 0, 256);
                foreach (var v in voices) DacRender.Render(v, l, r, 256, Interp.Cubic, in p);
            }
            double secs = sw.Elapsed.TotalSeconds;
            double load = secs / 10.0 * 100.0;
            Check(load < 25.0, $"CPU: 16 stereo voices for 10 s of audio took {secs * 1000:F0} ms ({load:F2} % of one core)");
        }

        // ── machine models ───────────────────────────────────────────────────
        static DacBlock ModelBlock(SamplerModel m, int rate, int variant = 0, int tone = 100, int reso = 0,
                                   int grit = 0, int age = 0)
        {
            var b = new DacBlock
            {
                DeEmph = BiquadCoef.Shelf(15e-6, 50e-6, ENGINE), DcR = (float)(1.0 - 2.0 * Math.PI * 10.0 / ENGINE),
                Level = 1f, Wet = 1f, EngineRate = ENGINE,
            };
            Models.Apply(ref b, m, rate, tone, reso, grit, age, variant, ENGINE);
            return b;
        }

        static double Rms(float[] y, int a, int b)
        {
            double s = 0; for (int i = a; i < b; i++) s += y[i] * (double)y[i];
            return Math.Sqrt(s / (b - a));
        }

        static void EveryModelPlays()
        {
            var src = Sine(440, 44100, 44100 * 2, amp: 0.5, stereo: true);
            double srcRms = 0.5 / Math.Sqrt(2);
            for (int i = 1; i < Models.All.Length; i++)
            {
                var m = Models.All[i];
                int rate = m.DefaultRate;
                var s = Models.MakeAdc(m, 0, 0, false);
                src.Device = AdcProcessor.Build(src, s, () => false);
                bool ok = true; string lv = "";
                foreach (int midi in new[] { 48, 60, 72 })
                {
                    var v = Start(src, midi);
                    var p = ModelBlock(m, rate);
                    if (i == Models.SP1200) Models.ApplyTrack(ref p, i, 0, 6, 100, 0);   // raw channel
                    var y = Run(v, 24000, p);
                    bool finite = true; foreach (var x in y) if (!float.IsFinite(x)) finite = false;
                    double db = Db(Rms(y, 4000, 24000) / srcRms);
                    lv += $" {db:F1}";
                    if (!finite || db < -6 || db > 4) ok = false;
                }
                Check(ok, $"model {m.Name,-18} {s.SampleRate / 1000.0:F2} kHz {s.Bits}-bit: level vs source (dB) at C3/C4/C5:{lv}");
            }
        }

        static void CompandedConverters()
        {
            // Quiet tone (-40 dBFS): the MPC60's non-linear 12-bit should beat
            // linear 12-bit, and the Emax's companded 8-bit should land near
            // linear 12-bit, far above linear 8-bit.
            var quiet = Sine(997, 48000, 48000, amp: 0.01);
            double SnrOf(AdcSettings st)
            {
                var d = AdcProcessor.Build(quiet, st, () => false);
                double s2 = 0, e2 = 0;
                for (int i = 1000; i < 47000; i++)
                {
                    double sv = quiet.L[quiet.PadHead + i], e = d.L[DeviceSnapshot.PAD + i] - sv;
                    s2 += sv * sv; e2 += e * e;
                }
                return 10 * Math.Log10(s2 / e2);
            }
            double lin12 = SnrOf(Adc(48000, 12)), lin8 = SnrOf(Adc(48000, 8));
            double mpc = SnrOf(new AdcSettings(48000, 12, 4, false, 0, 0f, false, false, Mu: 9.3));
            double emax = SnrOf(new AdcSettings(48000, 8, 4, false, 0, 0f, false, false, Mu: 68));
            Check(mpc > lin12 + 9 && emax > lin8 + 18 && Math.Abs(emax - lin12) < 6,
                  $"quiet tone SNR: MPC60 non-linear 12-bit {mpc:F1} dB vs linear 12-bit {lin12:F1}; Emax companded 8-bit {emax:F1} vs linear 8-bit {lin8:F1}");
        }

        static void SpChannelsDiffer()
        {
            // A 10 kHz tone loses less on each brighter channel pair: 1-2 (SSM2044),
            // 3-4 and 5-6 (fixed), 7-8 (unfiltered).
            var m = Models.Get(Models.SP1200);
            var src = Sine(10000, 44100, 44100, amp: 0.5);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            double Level6k(int track)
            {
                var v = Start(src);
                var p = ModelBlock(m, 26040);
                Models.ApplyTrack(ref p, Models.SP1200, 0, track, 100, 0);
                var y = Run(v, 30000, p);
                return Db(Level(y, 12000, 16384, 10000));
            }
            double c1 = Level6k(0), c3 = Level6k(2), c5 = Level6k(4), c7 = Level6k(6);
            Check(c1 < c3 - 0.5 && c3 < c5 - 0.5 && c5 < c7 - 0.5,
                  $"SP-1200 10 kHz through channels 1/3/5/7: {c1:F1} / {c3:F1} / {c5:F1} / {c7:F1} dB");
        }

        static void EpsEngineRate()
        {
            // 1.1 kHz on the 31.25 kHz engine: an image at 30.15 kHz folds?  No -
            // it sits above 24 kHz and is band-limited away; check the 52 kHz
            // engine instead moves nothing into the audio band and the 31.25k
            // engine's first image (31.25 - 1.1 = 30.15k) is absent, while the
            // variable-clock S950 at 7.5 kHz has its image at 6.4 kHz.
            var eps = Models.Get(11);
            var src = Sine(1100, 44100, 44100 * 2);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(eps, 31250, 0, false), () => false);
            var y = Run(Start(src), 30000, ModelBlock(eps, 31250, 0));
            double f = Level(y, 8000, 16384, 1100);
            bool clean = Db(Level(y, 8000, 16384, 17850) / f) < -60;   // fold of 30.15k at 48k would be 17.85k
            var s950 = Models.Get(2);
            var s2 = Sine(1100, 44100, 44100 * 2);
            s2.Device = AdcProcessor.Build(s2, Models.MakeAdc(s950, 7500, 0, false), () => false);
            var y2 = Run(Start(s2), 30000, ModelBlock(s950, 7500, 0, tone: 200));
            double img = Db(Level(y2, 8000, 16384, 6400) / Level(y2, 8000, 16384, 1100));
            Check(clean && img > -60 && img < -10,
                  $"EPS 31.25k engine: no fold-back ({clean}); S950 at 7.5 kHz, tone open: 6.4k image {img:F1} dB");
        }

        static void LadderStable()
        {
            var f = new FilterUnit();
            bool ok = true; double peak = 0;
            foreach (int type in new[] { FilterUnit.LADDER, FilterUnit.LADDER_CLEAN })
            foreach (double fc in new[] { 100.0, 2000.0, 15000.0, 21000.0 })
            {
                f.Configure(type, fc, 1.0, ENGINE);
                f.Reset();
                for (int i = 0; i < 48000; i++)
                {
                    float x = (i % 480) < 240 ? 0.9f : -0.9f;
                    float y = f.Process(x, 0);
                    if (!float.IsFinite(y) || Math.Abs(y) > 50) { ok = false; break; }
                    peak = Math.Max(peak, Math.Abs(y));
                }
            }
            Check(ok && peak < 8.0, $"ladder filters at full resonance, square wave in: stable, peak {peak:F2}");
        }

        static void CpuHeaviestModel()
        {
            var m = Models.Get(8);   // Emulator III: variable clock, stereo, analogue ladder per voice
            var src = Sine(330, 44100, 44100 * 4, loop: true, stereo: true);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            var voices = new Voice[16];
            for (int t = 0; t < 16; t++) voices[t] = Start(src, 52 + t * 2);
            var p = ModelBlock(m, 44100, reso: 30, grit: 30, age: 30);
            var l = new float[256]; var r = new float[256];
            int blocks = (int)(ENGINE * 10 / 256);
            for (int b = 0; b < 200; b++) foreach (var v in voices) DacRender.Render(v, l, r, 256, Interp.Cubic, in p);
            var sw = Stopwatch.StartNew();
            for (int b = 0; b < blocks; b++)
            {
                Array.Clear(l, 0, 256); Array.Clear(r, 0, 256);
                foreach (var v in voices) DacRender.Render(v, l, r, 256, Interp.Cubic, in p);
            }
            double load = sw.Elapsed.TotalSeconds / 10.0 * 100.0;
            Check(load < 30.0, $"CPU, Emulator III model, 16 stereo voices: {load:F2} % of one core");
        }

        // ── home computers ───────────────────────────────────────────────────
        static double ZeroCrossFreq(float[] y, int a, int b)
        {
            int first = -1, last = -1, n = 0;
            for (int i = a + 1; i < b; i++)
                if (y[i - 1] < 0f && y[i] >= 0f)
                {
                    double t = i - 1 + y[i - 1] / (y[i - 1] - y[i]);
                    if (first < 0) first = i; else n++;
                    last = i;
                    if (n == 0) firstT = t; lastT = t;
                }
            return n > 0 ? n * ENGINE / (lastT - firstT) : 0.0;
        }
        static double firstT, lastT;

        static void PaulaPeriodGrid()
        {
            // 1 kHz recorded at 16574 Hz (period 214), played a fifth up.  An
            // exact fifth needs period 142.84; Paula uses 143.
            var m = Models.Get(Models.AMIGA500);
            var src = Sine(1000, 44100, 44100 * 4);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            var v = Start(src, 67);
            var y = Run(v, 48000 * 3, ModelBlock(m, 16574, variant: 2));
            double f = ZeroCrossFreq(y, 4000, 100000);     // the sample ends at about 2.6 s
            double ideal = 1000 * Math.Pow(2, 7 / 12.0);
            double paula = 1000 * (3546895.0 / 143) / (3546895.0 / 214);
            Check(Math.Abs(f - paula) < 0.3 && Math.Abs(f - ideal) > 1.0,
                  $"Paula period grid: played {f:F2} Hz; period 143 gives {paula:F2}, an exact fifth {ideal:F2}");
        }

        static void PaulaPanAndVolume()
        {
            var m = Models.Get(Models.AMIGA500);
            var src = Sine(440, 44100, 44100);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            bool panOk = true;
            for (int t = 0; t < 4; t++)
            {
                var p = ModelBlock(m, 16574, variant: 0);
                Models.ApplyTrack(ref p, Models.AMIGA500, 0, t, 100, 0);
                var v = Start(src);
                var l = new float[8192]; var r = new float[8192];
                for (int o = 0; o < 8192; o += 256)
                {
                    var bl = new float[256]; var br = new float[256];
                    DacRender.Render(v, bl, br, 256, Interp.Cubic, in p);
                    Array.Copy(bl, 0, l, o, 256); Array.Copy(br, 0, r, o, 256);
                }
                double el = Rms(l, 2000, 8192), er = Rms(r, 2000, 8192);
                bool left = t == 0 || t == 3;
                if (left ? !(el > 0.05 && er == 0) : !(er > 0.05 && el == 0)) panOk = false;
            }
            // Volume 0.503 and 0.5 land on the same 64-step value (32/64).
            double LevelAt(float vol)
            {
                var v = Start(src); v.Volume = vol;
                var y = Run(v, 12000, ModelBlock(m, 16574, variant: 2));
                return Rms(y, 3000, 12000);
            }
            double a1 = LevelAt(0.5f), a2 = LevelAt(0.503f), a3 = LevelAt(0.52f);
            Check(panOk && Math.Abs(a1 - a2) < 1e-6 && a3 > a1 * 1.01,
                  $"Paula: tracks 1-4 panned L R R L ({panOk}); volume steps of 1/64 ({a1:F4} = {a2:F4} < {a3:F4})");
        }

        static void AmigaFilters()
        {
            // 6 kHz tone: A1200 LED off passes it, A500 LED off loses some to
            // the 4.9 kHz RC, LED on loses much more.
            var src = Sine(6000, 44100, 44100, amp: 0.5);
            double At(int model, int variant)
            {
                var m = Models.Get(model);
                src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 28836, 0, false), () => false);
                var y = Run(Start(src), 30000, ModelBlock(m, 28836, variant: variant));
                return Db(Level(y, 12000, 16384, 6000 * 28836.0 / 28836.0 * (3546895.0 / Math.Round(3546895.0 / 28836)) / (3546895.0 / 123)));
            }
            double a1200 = At(Models.AMIGA1200, 2), a500 = At(Models.AMIGA500, 2), led = At(Models.AMIGA500, 3);
            Check(a1200 > a500 + 2 && a500 > led + 6,
                  $"Amiga 6 kHz: A1200 {a1200:F1} dB, A500 {a500:F1} dB, A500 + LED {led:F1} dB");
        }

        static void AmigaOutputIsClean()
        {
            // A real Amiga's output stage doesn't saturate a full-scale sample.
            // Grit still does, on purpose.
            var src = Sine(440, 28836, 28836, amp: 0.99);
            (double level, double h3) At(int model, int grit)
            {
                var m = Models.Get(model);
                src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 28836, 0, false), () => false);
                double f = 440 * (3546895.0 / Math.Round(3546895.0 / 28836)) / 28836.0;
                var y = Run(Start(src), 40000, ModelBlock(m, 28836, variant: 2, grit: grit));
                double l1 = Level(y, 12000, 16384, f);
                return (l1, Db(Level(y, 12000, 16384, 3 * f) / l1));
            }
            foreach (int model in new[] { Models.AMIGA500, Models.AMIGA1200 })
            {
                var (l, h) = At(model, 0);
                var (_, hg) = At(model, 60);
                Check(l > 0.95 && h < -45 && hg > -30,
                      $"{Models.Get(model).Name}: full-scale sine at {l:F3}, 3rd harmonic {h:F1} dB (Grit 60: {hg:F1} dB)");
            }
        }

        static void YmTables()
        {
            var tone = Sine(997, 48000, 48000, amp: 0.7);
            double SnrOf(int q)
            {
                var d = AdcProcessor.Build(tone, new AdcSettings(48000, 8, q, false, 0, 0f, false, true), () => false);
                double s2 = 0, e2 = 0;
                for (int i = 1000; i < 47000; i++)
                {
                    double sv = tone.L[tone.PadHead + i], e = d.L[DeviceSnapshot.PAD + i] - sv;
                    s2 += sv * sv; e2 += e * e;
                }
                return 10 * Math.Log10(s2 / e2);
            }
            double one = SnrOf(5), three = SnrOf(6), lin8 = SnrOf(0);
            Check(three > one + 10 && one < 25,
                  $"YM2149 replay, -3 dBFS tone: one channel {one:F1} dB, three-channel table {three:F1} dB (linear 8-bit {lin8:F1})");
        }

        static void SteFilter()
        {
            var m = Models.Get(Models.ATARI_STE);
            double At(double freq)
            {
                var src = Sine(freq, 44100, 44100, amp: 0.5);
                src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 25033, 0, true), () => false);
                var y = Run(Start(src), 30000, ModelBlock(m, 25033, variant: 0));
                return Db(Level(y, 12000, 16384, freq));
            }
            // Relative to 3 kHz; a 0.5-amplitude tone reads -6 dB absolute.
            double f3 = At(3000), f9 = At(9000) - f3, f11 = At(11500) - f3;
            Check(f3 > -8 && f9 < -2 && f11 < f9 - 6,
                  $"STE at 25 kHz, drop-sample (4-pole at 10 kHz, then 16 kHz), relative to 3 kHz: 9k {f9:F1}, 11.5k {f11:F1} dB");
        }

        // ── budget samplers (v1.2) ───────────────────────────────────────────
        static double Residual(float[] y, int a, int len, double f)
        {
            double r = Rms(y, a, a + len), fund = Level(y, a, len, f) / Math.Sqrt(2);
            return Math.Sqrt(Math.Max(r * r - fund * fund, 1e-24)) / Math.Max(fund, 1e-12);
        }

        static void CasioSk()
        {
            // No input filter: a 6 kHz tone recorded at 9387 Hz aliases to 3387 Hz.
            // The melody filter takes the 6 kHz playback image down; the bypass
            // mod lets it through.
            var m = Models.Get(Models.CASIO_SK);
            var src = Sine(6000, 44100, 44100, amp: 0.5);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            var stock = Run(Start(src), 30000, ModelBlock(m, 9387, variant: 0));
            var bypass = Run(Start(src), 30000, ModelBlock(m, 9387, variant: 1));
            double alias = Db(Level(bypass, 12000, 16384, 3387) / 0.5);
            double imgStock = Db(Level(stock, 12000, 16384, 6000) / Level(stock, 12000, 16384, 3387));
            double imgBypass = Db(Level(bypass, 12000, 16384, 6000) / Level(bypass, 12000, 16384, 3387));
            Check(alias > -6 && imgBypass > imgStock + 6,
                  $"Casio SK: 6 kHz recorded at 9.38 kHz aliases to 3.39 kHz at {alias:F1} dB; 6 kHz image vs alias: stock {imgStock:F1}, bypass mod {imgBypass:F1} dB");
        }

        static void VssFuzz()
        {
            var m = Models.Get(Models.YAMAHA_VSS30);
            var src = Sine(440, 44100, 44100, amp: 0.7);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 0, 0, false), () => false);
            double clean = Db(Residual(Run(Start(src), 30000, ModelBlock(m, 16000, variant: 0)), 12000, 16384, 440));
            double fuzz = Db(Residual(Run(Start(src), 30000, ModelBlock(m, 16000, variant: 1)), 12000, 16384, 440));
            Check(fuzz > clean + 6,
                  $"Yamaha VSS-30, 440 Hz at -3 dBFS: everything but the tone, clean {clean:F1} dB, fuzz {fuzz:F1} dB");
        }

        static void MirageScanRate()
        {
            // The ES5503 steps in whole samples at its scan rate: a fifth up
            // leaves drop-sample residue at both scan rates, far above what
            // linear interpolation would leave.
            var m = Models.Get(Models.MIRAGE);
            var src = Sine(1100, 44100, 44100 * 2, amp: 0.5);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 29412, 0, false), () => false);
            double Res(int variant, bool linear)
            {
                var p = ModelBlock(m, 29412, variant: variant);
                p.VoiceType = FilterUnit.OFF; p.Drive = 0f; p.Noise = 0f;   // the clock alone
                if (linear) p.Clock = 2;
                var y = Run(Start(src, 67), 30000, p);
                return Db(Residual(y, 12000, 16384, 1100 * Math.Pow(2, 7 / 12.0)));
            }
            double s32 = Res(0, false), s24 = Res(1, false), lin = Res(0, true);
            Check(s32 > lin + 6 && s24 > lin + 6,
                  $"Ensoniq Mirage, a fifth up: drop-sample residue {s32:F1} dB at the 29.4 kHz scan, {s24:F1} dB at 38.5 kHz (linear would leave {lin:F1})");
        }

        static void Sp202LoFi()
        {
            // Lo-Fi 2 (3.91 kHz) held on the 31.25 kHz output: the 2.9 kHz image of
            // a 1 kHz tone sits at the zero-order-hold level (-9.2 dB); linear
            // interpolation gives the sinc-squared level (-18.4 dB).
            var m = Models.Get(Models.BOSS_SP202);
            var src = Sine(1000, 44100, 44100, amp: 0.5);
            src.Device = AdcProcessor.Build(src, Models.MakeAdc(m, 3906, 0, false), () => false);
            double Img(int variant)
            {
                var y = Run(Start(src), 30000, ModelBlock(m, 3906, variant: variant));
                return Db(Level(y, 12000, 16384, 2906) / Level(y, 12000, 16384, 1000));
            }
            double drop = Img(0), lin = Img(1);
            Check(Math.Abs(drop + 9.2) < 1.5 && Math.Abs(lin + 18.4) < 2.5,
                  $"Boss SP-202 Lo-Fi 2, 1 kHz: 2.9 kHz image, drop-sample {drop:F1} dB (theory -9.2), interpolated {lin:F1} dB (theory -18.4)");
        }
    }
}

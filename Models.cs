// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Machine models: classic samplers from the late 1980s on, the Amiga and
// Atari computers, and budget sampling keyboards and boxes, each described
// as a converter and output chain that the DAC engine can run.
//
// Akai, MPC, E-mu, Emulator, Emax, SP-1200, Ensoniq, EPS, ASR-10, Mirage,
// Roland, Boss, Dr. Sample, Casio, Yamaha, PortaSound, Commodore, Amiga and
// Atari, and the model names below, are trademarks of their respective
// owners.  This project is independent and is not affiliated with,
// authorised by, or endorsed by any of them.  The names are used only to
// describe the hardware each model emulates.
//
// Every figure here comes from published specifications, reviews or
// service notes (see the README for the list).  Where the sources say
// nothing - most often how a machine changed pitch, or the exact filter
// orders and corner frequencies - the model makes a stated assumption, and
// the Notes line says so.  Nothing was measured from a real unit.

using System;

namespace WDE.PedalTracker
{
    internal sealed class SamplerModel
    {
        public string Name, Year, Summary, Notes;

        // Recording
        public int[]  Rates;              // selectable rates; null = continuous RateMin..RateMax
        public int    RateMin, RateMax, DefaultRate;
        public int    Bits;
        public int    Quant;              // AdcSettings quantiser (0 round, 4 companded)
        public double Mu;                 // compander constant for Quant 4
        public double AdcRatio;           // input filter corner, fraction of the sample rate
        public int    AdcPoles;           // Butterworth order (0 = none)
        public bool   SoftClip;           // analogue input stage soft-clips before the ADC
        public bool   Mono;               // the machine sampled in mono

        // Playback
        public int    Clock;              // DacBlock.Clock
        public int    FixedClock;         // fixed output clock in Hz; 0 = the sample rate
        public string[] Variants = Array.Empty<string>();

        public int    ReconType;          // FilterUnit type of the anti-imaging filter
        public float  ReconCutoff;        // fraction of the clock's Nyquist
        public bool   ReconTrack;         // follows the voice clock (variable clock)
        public float  ReconHz;            // if > 0, a fixed corner in Hz instead

        public int    VoiceType;          // the machine's own filter (0 = none)
        public float  VoiceFc;            // its default corner in Hz (20 kHz = open)
        public float  VoiceRes;           // its default resonance
        public bool   Resonant;           // Reso applies

        public float  Drive;              // output stage saturation at Grit 0
        public double NoiseDb;            // DAC/output noise floor

        // Home computers (v1.1)
        public double PeriodClock;        // Paula colour clock (pitch on a period grid)
        public int    MinPeriod;
        public int    VolumeSteps;        // Paula's 0..64 volume
        public bool   Amiga;              // Variant = LED filter and panning
        public bool   AtariYm;            // Variant = YM replay table

        public int SnapRate(int requested)
        {
            if (requested <= 0) return DefaultRate;
            if (Amiga && requested == RATE_AS_WAVE) return RATE_AS_WAVE;
            if (Rates == null) return Math.Clamp(requested, RateMin, RateMax);
            int best = Rates[0];
            foreach (int r in Rates) if (Math.Abs(r - requested) < Math.Abs(best - requested)) best = r;
            return best;
        }

        /// <summary>Rate value for the Amigas: every sample keeps its own rate.</summary>
        public const int RATE_AS_WAVE = 1;

        public string RateText(int rate) => rate == RATE_AS_WAVE ? "as the wave" : rate >= 10000
            ? (rate / 1000.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " kHz"
            : rate.ToString(System.Globalization.CultureInfo.InvariantCulture) + " Hz";
    }

    internal static class Models
    {
        public const int CUSTOM = 0;
        public const int SP1200 = 5;
        public const int AMIGA500 = 16, AMIGA1200 = 17, ATARI_ST = 18, ATARI_STE = 19;
        public const int CASIO_SK = 20, YAMAHA_VSS30 = 21, MIRAGE = 22, AKAI_S01 = 23, BOSS_SP202 = 24;
        const double PAL_CLOCK = 3546895.0;
        public const int DEFAULT = 2;     // Akai S950

        const int V = 0, DROP = 1, LIN = 2, HERM = 3;

        public static readonly SamplerModel[] All =
        {
            new SamplerModel { Name = "Custom", Year = "", Summary = "Every converter setting by hand (the v1.0 controls).", Notes = "" },

            new SamplerModel
            {
                Name = "Akai S900", Year = "1986",
                Summary = "12-bit linear, 7.5-40 kHz, variable clock, steep tracking output filter",
                Notes = "Bandwidth is 0.4 x the rate (Akai's own convention). The steep, non-resonant output filter that " +
                        "follows the playback clock is taken from published analysis of the S950 and assumed the same here.",
                RateMin = 7500, RateMax = 40000, DefaultRate = 40000,
                Bits = 12, AdcRatio = 0.4, AdcPoles = 6, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE6, ReconCutoff = 0.8f, ReconTrack = true,
                Drive = 0.12f, NoiseDb = -88,
            },
            new SamplerModel
            {
                Name = "Akai S950", Year = "1988",
                Summary = "12-bit linear, 7.5-48 kHz, variable clock, 6-pole tracking output filter, soft saturation",
                Notes = "Input bandwidth 0.4 x the rate; pitch by changing the playback clock; a non-resonant 6th-order " +
                        "Butterworth output filter whose corner follows the recording bandwidth and the playback pitch " +
                        "(published reverse-engineering).",
                RateMin = 7500, RateMax = 48000, DefaultRate = 48000,
                Bits = 12, AdcRatio = 0.4, AdcPoles = 6, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE6, ReconCutoff = 0.8f, ReconTrack = true,
                Drive = 0.15f, NoiseDb = -88,
            },
            new SamplerModel
            {
                Name = "Akai S1000", Year = "1988",
                Summary = "16-bit linear, 44.1/22.05 kHz, interpolated fixed-rate playback, 18 dB digital filter",
                Notes = "Pitch by a 24-bit interpolation/decimation engine at a fixed rate; an 18 dB/oct non-resonant " +
                        "digital filter (open by default). The interpolator order and the output filter are assumed.",
                Rates = new[] { 44100, 22050 }, DefaultRate = 44100,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8,
                Clock = HERM, FixedClock = 44100, ReconType = FilterUnit.POLE6, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.POLE3, VoiceFc = 20000,
                Drive = 0.05f, NoiseDb = -94,
            },
            new SamplerModel
            {
                Name = "Akai S3000", Year = "1993",
                Summary = "16-bit, 64x oversampled ADC, 20-bit 8x oversampled DAC, 12 dB resonant filter",
                Notes = "44.1/22.05 kHz, 28-bit internal processing, resonant 12 dB/oct digital filter. The playback " +
                        "interpolator is assumed to be the S1000's.",
                Rates = new[] { 44100, 22050 }, DefaultRate = 44100,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8,
                Clock = HERM, FixedClock = 44100, ReconType = FilterUnit.POLE6, ReconCutoff = 0.95f,
                VoiceType = FilterUnit.POLE2, VoiceFc = 20000, Resonant = true,
                Drive = 0f, NoiseDb = -98,
            },
            new SamplerModel
            {
                Name = "E-mu SP-1200", Year = "1987",
                Summary = "12-bit linear, 26.04 kHz, drop-sample pitch, per-channel analogue filters",
                Notes = "Channels 1-2: SSM2044 4-pole filters that open with the level and decay; 3-6: fixed filters, " +
                        "each pair a little brighter; 7-8: unfiltered. Tracks 1-16 map to channels 1-8 twice. The fixed " +
                        "corners, the input filter order and the input stage curve are estimates.",
                Rates = new[] { 26040 }, DefaultRate = 26040,
                Bits = 12, AdcRatio = 0.42, AdcPoles = 4, SoftClip = true, Mono = true,
                Clock = DROP, FixedClock = 26040, ReconType = FilterUnit.OFF,
                VoiceType = FilterUnit.LADDER, VoiceFc = 7000, Resonant = true,
                Variants = new[] { "Per channel (authentic)", "All channels dynamic", "All unfiltered" },
                Drive = 0.2f, NoiseDb = -86,
            },
            new SamplerModel
            {
                Name = "E-mu Emax", Year = "1986",
                Summary = "12-bit converter companded into 8-bit memory, up to 42 kHz, analogue resonant filters",
                Notes = "Variable-rate playback is inferred (E-mu introduced fixed-rate playback with the Emax II). The " +
                        "companding curve is modelled to give about 12-bit resolution on quiet signals.",
                Rates = new[] { 42000, 27778, 22050 }, DefaultRate = 27778,
                Bits = 8, Quant = 4, Mu = 68, AdcRatio = 0.45, AdcPoles = 4, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE2, ReconCutoff = 0.9f, ReconTrack = true,
                VoiceType = FilterUnit.LADDER, VoiceFc = 14000, VoiceRes = 0.1f, Resonant = true,
                Drive = 0.18f, NoiseDb = -82,
            },
            new SamplerModel
            {
                Name = "E-mu Emax II", Year = "1989",
                Summary = "16-bit, 20-39 kHz, fixed-rate playback, 24 dB resonant digital filter",
                Notes = "Rates 20, 22.05, 27.78, 31.25 and 39.06 kHz; mono sampling; a fixed playback rate; a digital " +
                        "filter designed to sound like analogue. The playback rate (39.06 kHz) and linear interpolation " +
                        "are assumed.",
                Rates = new[] { 39063, 31250, 27778, 22050, 20000 }, DefaultRate = 39063,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8, Mono = true,
                Clock = LIN, FixedClock = 39063, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.LADDER_CLEAN, VoiceFc = 18000, Resonant = true,
                Drive = 0.06f, NoiseDb = -92,
            },
            new SamplerModel
            {
                Name = "E-mu Emulator III", Year = "1987",
                Summary = "16-bit stereo, 44.1/33.3 kHz, CEM3387 analogue filters per voice",
                Notes = "Each voice has a CEM3387 (a 3-pole lowpass plus a resonant 4-pole lowpass). Variable-rate " +
                        "playback is inferred, as for the Emax.",
                Rates = new[] { 44100, 33333 }, DefaultRate = 44100,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8,
                Clock = V, ReconType = FilterUnit.POLE3, ReconCutoff = 0.9f, ReconTrack = true,
                VoiceType = FilterUnit.LADDER, VoiceFc = 16000, VoiceRes = 0.05f, Resonant = true,
                Drive = 0.15f, NoiseDb = -90,
            },
            new SamplerModel
            {
                Name = "Akai MPC60", Year = "1988",
                Summary = "40 kHz, 16-bit converters, non-linear 12-bit storage, 18 kHz response",
                Notes = "Samples are stored in a non-linear 12-bit format for lower noise, modelled as a gentle " +
                        "compander worth about two extra bits on quiet signals. Fixed 40 kHz playback with linear " +
                        "interpolation is assumed.",
                Rates = new[] { 40000 }, DefaultRate = 40000,
                Bits = 12, Quant = 4, Mu = 9.3, AdcRatio = 0.45, AdcPoles = 8, Mono = true,
                Clock = LIN, FixedClock = 40000, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                Drive = 0.12f, NoiseDb = -90,
            },
            new SamplerModel
            {
                Name = "Akai MPC3000", Year = "1994",
                Summary = "16-bit linear stereo, 44.1 kHz, 12 dB resonant filter per voice",
                Notes = "A 12 dB/oct dynamic resonant lowpass per voice (open by default). Linear interpolation at a " +
                        "fixed 44.1 kHz is assumed.",
                Rates = new[] { 44100 }, DefaultRate = 44100,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8,
                Clock = LIN, FixedClock = 44100, ReconType = FilterUnit.POLE6, ReconCutoff = 0.95f,
                VoiceType = FilterUnit.POLE2, VoiceFc = 20000, Resonant = true,
                Drive = 0.08f, NoiseDb = -96,
            },
            new SamplerModel
            {
                Name = "Ensoniq EPS", Year = "1988",
                Summary = "13-bit samples, 6.25-52 kHz, playback rate set by the voice count",
                Notes = "The engine runs at 31.25 kHz with 20 voices, 39 kHz with 16 and 52 kHz with 12; 13-bit words, " +
                        "floating-point output conversion. The rate list is approximate and linear interpolation is " +
                        "assumed.",
                Rates = new[] { 52083, 44643, 39063, 31250, 26042, 20833, 15625, 10417, 6250 }, DefaultRate = 31250,
                Bits = 13, AdcRatio = 0.45, AdcPoles = 4, Mono = true,
                Clock = LIN, FixedClock = 31250, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.POLE4, VoiceFc = 20000,
                Variants = new[] { "20 voices (31.25 kHz)", "16 voices (39.06 kHz)", "12 voices (52.08 kHz)" },
                Drive = 0.08f, NoiseDb = -90,
            },
            new SamplerModel
            {
                Name = "Ensoniq ASR-10", Year = "1992",
                Summary = "16-bit stereo, 64x sigma-delta ADC, 29.76/44.1 kHz system rate",
                Notes = "Samples at 29.76 or 44.1 kHz; most effects run the system at 30 kHz. Linear interpolation is " +
                        "assumed.",
                Rates = new[] { 44100, 29762 }, DefaultRate = 29762,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8,
                Clock = LIN, FixedClock = 29762, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.POLE4, VoiceFc = 20000,
                Variants = new[] { "30 kHz system", "44.1 kHz system" },
                Drive = 0.05f, NoiseDb = -96,
            },
            new SamplerModel
            {
                Name = "Roland S-550", Year = "1987",
                Summary = "12-bit, 30/15 kHz, 16-bit DAC, digital TVF, 14.5 kHz LC output filter",
                Notes = "The service notes list a 14.5 kHz LC output filter (modelled as 3-pole). Fixed 30 kHz playback " +
                        "with linear interpolation is assumed.",
                Rates = new[] { 30000, 15000 }, DefaultRate = 30000,
                Bits = 12, AdcRatio = 0.45, AdcPoles = 6, Mono = true,
                Clock = LIN, FixedClock = 30000, ReconType = FilterUnit.POLE3, ReconHz = 14500,
                VoiceType = FilterUnit.POLE2, VoiceFc = 20000, Resonant = true,
                Drive = 0.1f, NoiseDb = -90,
            },
            new SamplerModel
            {
                Name = "Roland S-760", Year = "1994",
                Summary = "16-bit stereo, 16-48 kHz, differential interpolation, 21.5 kHz response",
                Notes = "Response 10 Hz-21.5 kHz (-3 dB) at 44.1 kHz. Interpolation modelled as 4-point; resonant TVF " +
                        "assumed.",
                Rates = new[] { 48000, 44100, 32000, 24000, 22050, 16000 }, DefaultRate = 44100,
                Bits = 16, AdcRatio = 0.47, AdcPoles = 8,
                Clock = HERM, FixedClock = 44100, ReconType = FilterUnit.POLE6, ReconCutoff = 0.975f,
                VoiceType = FilterUnit.POLE2, VoiceFc = 20000, Resonant = true,
                Drive = 0.03f, NoiseDb = -96,
            },
            new SamplerModel
            {
                Name = "Casio FZ-1", Year = "1987",
                Summary = "16-bit linear, 36/18/9 kHz, linear interpolation (drop-sample via cross time)",
                Notes = "Linear interpolation by default; a non-zero loop cross time switches to drop-sample, with more " +
                        "aliasing (published tests). Fixed 36 kHz playback is assumed.",
                Rates = new[] { 36000, 18000, 9000 }, DefaultRate = 36000,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 6, Mono = true,
                Clock = LIN, FixedClock = 36000, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.POLE2, VoiceFc = 20000,
                Variants = new[] { "Linear (cross time 0)", "Drop-sample (cross time on)" },
                Drive = 0.1f, NoiseDb = -88,
            },

            // Amiga rates are PAL: PAL_CLOCK / period 123, 160, 214 and 428, so a
            // sample played at its root lands on a whole period.  (Up to 1.8.1 the
            // first was 28867, the NTSC figure, which played 1.8 cents flat; songs
            // saved with it snap to 28836.)
            // ── Home computers (v1.1) ─────────────────────────────────────
            new SamplerModel
            {
                Name = "Commodore Amiga 500", Year = "1987",
                Summary = "Paula: 4 x 8-bit, period clock up to ~28.8 kHz, 6 dB 4.9 kHz filter, LED filter",
                Notes = "Each voice's rate is the PAL colour clock (3,546,895 Hz) divided by a whole period, so pitches " +
                        "sit on that grid; volume is 0-64. A fixed 6 dB/oct RC filter (~4.9 kHz) is always on and the " +
                        "LED filter adds a 12 dB/oct Butterworth at ~3.3 kHz. Hard panning puts tracks 1 and 4 left, " +
                        "2 and 3 right (repeating every four tracks). The sampler's input filter is assumed.",
                Rates = new[] { 28836, 22168, 16574, 8287 }, DefaultRate = 16574,
                Bits = 8, AdcRatio = 0.5, AdcPoles = 2, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE1, ReconHz = 4900,
                PeriodClock = PAL_CLOCK, MinPeriod = 113, VolumeSteps = 64, Amiga = true,
                Variants = new[] { "LED off, hard pan", "LED on, hard pan", "LED off, centred", "LED on, centred" },
                Drive = 0f, NoiseDb = -80,          // clean output stage; Grit adds saturation
            },
            new SamplerModel
            {
                Name = "Commodore Amiga 1200", Year = "1992",
                Summary = "Paula: 4 x 8-bit, period clock, no fixed filter (brighter than the A500), LED filter",
                Notes = "As the A500 but without the fixed 4.9 kHz filter, so the held steps and their images come " +
                        "through. The LED filter is the same 12 dB/oct ~3.3 kHz Butterworth.",
                Rates = new[] { 28836, 22168, 16574, 8287 }, DefaultRate = 16574,
                Bits = 8, AdcRatio = 0.5, AdcPoles = 2, Mono = true,
                Clock = V, ReconType = FilterUnit.OFF,
                PeriodClock = PAL_CLOCK, MinPeriod = 113, VolumeSteps = 64, Amiga = true,
                Variants = new[] { "LED off, hard pan", "LED on, hard pan", "LED off, centred", "LED on, centred" },
                Drive = 0f, NoiseDb = -84,
            },
            new SamplerModel
            {
                Name = "Atari ST (YM2149)", Year = "1985",
                Summary = "Samples played through the YM2149's 4-bit logarithmic volume register",
                Notes = "No DAC: replay code writes the volume register at a timer rate, either one channel (16 " +
                        "levels, halving every two steps) or all three summed through a table. Software mixing at a " +
                        "fixed rate with drop-sample pitching is assumed, as are the rate range and the lack of an " +
                        "output filter.",
                RateMin = 5000, RateMax = 20000, DefaultRate = 12500,
                Bits = 8, Quant = 6, Mono = true,
                Clock = DROP, ReconType = FilterUnit.OFF, AtariYm = true,
                Variants = new[] { "Three-channel table", "Single channel (4-bit log)" },
                Drive = 0.05f, NoiseDb = -76,
            },
            new SamplerModel
            {
                Name = "Atari STE (DMA)", Year = "1989",
                Summary = "8-bit stereo DMA at 6.26/12.5/25/50 kHz, 4-pole filter at 40 % of the rate, 16 kHz 2-pole",
                Notes = "Atari's documentation: the DAC is followed by a four-pole switched low-pass at 40 % of the " +
                        "sample rate, then a fixed two-pole 16 kHz filter into the LMC1992 volume/tone chip. Players " +
                        "mixed in software at the DMA rate; drop-sample mixing is assumed by default.",
                Rates = new[] { 50066, 25033, 12517, 6258 }, DefaultRate = 25033,
                Bits = 8, AdcRatio = 0.45, AdcPoles = 4,
                Clock = DROP, ReconType = FilterUnit.POLE4, ReconCutoff = 0.8f,
                VoiceType = FilterUnit.POLE2, VoiceFc = 16000,
                Variants = new[] { "Drop-sample replay", "Interpolating replay" },
                Drive = 0.03f, NoiseDb = -82,
            },

            // ── Budget samplers (v1.2) ────────────────────────────────────
            new SamplerModel
            {
                Name = "Casio SK-1 / SK-8", Year = "1985",
                Summary = "8-bit, 9.38 kHz, no input filter, ~4 kHz melody filter after the voices",
                Notes = "The SK-1, SK-5, SK-8 and SK-10 share the same 8-bit, 9.38 kHz sampling (the SK-5 and SK-8 " +
                        "hold four 0.7 s or two 1.4 s samples). The service manual shows no input filter, so the " +
                        "recording aliases. Pitching by changing each voice's clock is inferred, and the melody " +
                        "filter's ~4 kHz corner and 2-pole order are assumed from modders' reports.",
                Rates = new[] { 9387 }, DefaultRate = 9387,
                Bits = 8, AdcPoles = 0, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE2, ReconHz = 4000,
                Variants = new[] { "Melody filter (stock)", "Filter bypass mod" },
                Drive = 0.12f, NoiseDb = -66,
            },
            new SamplerModel
            {
                Name = "Yamaha VSS-30", Year = "1987",
                Summary = "8-bit, 16 or 9 kHz through the YM2416, built-in fuzz",
                Notes = "Two sampling grades, 16 kHz (1.8 s) and 9 kHz (3.5 s), 8-bit, mono, through Yamaha's " +
                        "YM2416. No filter is listed. Variable-clock playback, the input filter, a gentle output " +
                        "roll-off and the shape of the fuzz are assumed.",
                Rates = new[] { 16000, 9000 }, DefaultRate = 16000,
                Bits = 8, AdcRatio = 0.45, AdcPoles = 2, Mono = true,
                Clock = V, ReconType = FilterUnit.POLE2, ReconCutoff = 0.95f, ReconTrack = true,
                Variants = new[] { "Clean", "Fuzz on" },
                Drive = 0.1f, NoiseDb = -66,
            },
            new SamplerModel
            {
                Name = "Ensoniq Mirage", Year = "1984",
                Summary = "8-bit, 10-33 kHz, ES5503 drop-sample at a fixed scan rate, CEM3328 resonant 4-pole",
                Notes = "The ES5503 steps through samples in whole steps at a scan rate set by its enabled " +
                        "oscillators (1 MHz / (n+2)). 32 oscillators (29.4 kHz) is assumed; the variant gives the " +
                        "24-oscillator ESQ-1 rate. Each voice has a Curtis CEM3328 resonant 4-pole. The input " +
                        "filter is assumed. Cut to $899 in 1988, the cheapest sampler of its day.",
                RateMin = 10000, RateMax = 33000, DefaultRate = 29412,
                Bits = 8, AdcRatio = 0.42, AdcPoles = 4, Mono = true,
                Clock = DROP, FixedClock = 29412, ReconType = FilterUnit.POLE2, ReconCutoff = 0.9f,
                VoiceType = FilterUnit.LADDER, VoiceFc = 12000, VoiceRes = 0.15f, Resonant = true,
                Variants = new[] { "Scan 29.4 kHz (32 osc)", "Scan 38.5 kHz (24 osc)" },
                Drive = 0.15f, NoiseDb = -74,
            },
            new SamplerModel
            {
                Name = "Akai S01", Year = "1992",
                Summary = "16-bit linear, fixed 32 kHz, 8x oversampled input filter",
                Notes = "Akai's budget rack: 16-bit linear at a fixed 32 kHz, mono, with an 8x oversampling filter " +
                        "(manual and reviews). Interpolated playback at 32 kHz, as on the S1000, and the output " +
                        "filter are assumed.",
                Rates = new[] { 32000 }, DefaultRate = 32000,
                Bits = 16, AdcRatio = 0.45, AdcPoles = 8, Mono = true,
                Clock = LIN, FixedClock = 32000, ReconType = FilterUnit.POLE4, ReconCutoff = 0.9f,
                Drive = 0.04f, NoiseDb = -90,
            },
            new SamplerModel
            {
                Name = "Boss SP-202 Dr. Sample", Year = "1998",
                Summary = "16-bit, Hi-Fi 31.25 / Standard 15.63 / Lo-Fi 7.81 / Lo-Fi 2 3.91 kHz",
                Notes = "Four grades from a 1 MHz clock (31.25, 15.63, 7.81 and 3.91 kHz), 16-bit converters, " +
                        "stereo. A fixed 31.25 kHz output that holds each stored sample (drop-sample) at the lower " +
                        "grades is assumed, as are the input and output filters.",
                Rates = new[] { 31250, 15625, 7813, 3906 }, DefaultRate = 31250,
                Bits = 16, AdcRatio = 0.42, AdcPoles = 4,
                Clock = DROP, FixedClock = 31250, ReconType = FilterUnit.POLE2, ReconHz = 13000,
                Variants = new[] { "Drop-sample (assumed)", "Interpolated (assumed)" },
                Drive = 0.05f, NoiseDb = -86,
            },
        };

        public static readonly string[] Names = Array.ConvertAll(All, m => m.Name);

        public static SamplerModel Get(int index) => All[Math.Clamp(index, 0, All.Length - 1)];

        // Character controls (all models): Tone 0..200 (100 = as the machine),
        // Reso 0..100, Grit 0..100, Age 0..100, Variant, Stereo.
        public static AdcSettings MakeAdc(SamplerModel m, int rateParam, int grit, bool stereo, int variant = 0)
        {
            int rate = m.SnapRate(rateParam);
            int quant = m.AtariYm ? (variant == 1 ? 5 : 6) : m.Quant;
            bool asWave = m.Amiga && rate == SamplerModel.RATE_AS_WAVE;
            if (asWave) rate = m.Rates[0];
            return new AdcSettings(
                SampleRate: rate,
                Bits:       m.Bits,
                Quantizer:  quant,
                Dither:     false,
                Filter:     0,
                GainDb:     grit * 0.09f,                // up to +9 dB into the converter
                Emphasis:   false,
                Mono:       m.Mono && !stereo,
                Mu:         m.Mu,
                FilterRatio: m.AdcRatio,
                FilterPoles: m.AdcPoles,
                SoftClip:   m.SoftClip,
                AsWave:     asWave);
        }

        public static int OutputClock(SamplerModel m, int rate, int variant)
        {
            if (m.Clock == V) return rate;
            switch (m.Name)
            {
                case "Ensoniq EPS":    return variant == 1 ? 39063 : variant == 2 ? 52083 : 31250;
                case "Ensoniq ASR-10": return variant == 1 ? 44100 : 29762;
                case "Roland S-760":   return rate >= 48000 ? 48000 : 44100;
                case "Ensoniq Mirage": return variant == 1 ? 38462 : 29412;
            }
            return m.FixedClock > 0 ? m.FixedClock : rate;
        }

        public static int ClockMode(SamplerModel m, int variant)
        {
            if (m.Name == "Casio FZ-1" && variant == 1) return DROP;
            if (m.Name == "Atari STE (DMA)" && variant == 1) return LIN;
            if (m.Name == "Boss SP-202 Dr. Sample" && variant == 1) return LIN;
            return m.Clock;
        }

        /// <summary>Fill the model-driven fields of a DacBlock.</summary>
        public static void Apply(ref DacBlock b, SamplerModel m, int rate, int tone, int reso, int grit, int age,
                                 int variant, double engineRate)
        {
            int clock = OutputClock(m, rate, variant);
            b.Clock      = ClockMode(m, variant);
            b.FixedClock = clock;
            b.ClockInc   = clock / engineRate;
            b.DevRate    = rate;

            double toneOct = (Math.Clamp(tone, 0, 200) - 100) / 100.0 * 2.0;     // +-2 octaves
            float  res     = m.Resonant ? Math.Clamp(m.VoiceRes + reso / 100f, 0f, 1f) : 0f;

            b.ReconType  = m.ReconType;
            b.ReconTrack = m.ReconTrack;
            b.ReconRes   = 0f;
            b.ReconCutoff = m.ReconHz > 0 ? (float)(m.ReconHz / (0.5 * (b.Clock == V ? rate : clock))) : m.ReconCutoff;

            b.VoiceType = m.VoiceType;
            b.VoiceFc   = (float)(m.VoiceFc * Math.Pow(2.0, toneOct));
            b.VoiceRes  = res;
            b.VoiceDyn  = 0f;
            b.VoiceDynTau = 0f;
            if (m.VoiceType == 0 && b.ReconType > 0)
                b.ReconCutoff = (float)Math.Min(b.ReconCutoff * Math.Pow(2.0, toneOct * 0.75), 1.5);

            b.PeriodClock = m.PeriodClock;
            b.MinPeriod   = m.MinPeriod;
            b.VolumeSteps = m.VolumeSteps;
            b.Pan         = 0;
            if (m.Amiga && (variant == 1 || variant == 3))
            {
                // LED filter: 12 dB/oct Butterworth at ~3.3 kHz; Tone moves it.
                b.VoiceType = FilterUnit.POLE2;
                b.VoiceFc   = (float)(3300 * Math.Pow(2.0, toneOct));
                b.VoiceRes  = 0f;
            }

            if (m.Name == "Casio SK-1 / SK-8" && variant == 1)
                b.ReconType = FilterUnit.OFF;          // the melody-filter bypass mod

            float a = age / 100f, g = grit / 100f;
            b.Jitter  = 0.35f * a * a;
            b.Noise   = (float)Math.Pow(10.0, (m.NoiseDb + 30.0 * a) / 20.0);
            b.Drive   = Math.Clamp(m.Drive + 0.6f * g, 0f, 1f);
            if (m.Name == "Yamaha VSS-30" && variant == 1)
                b.Drive = Math.Max(b.Drive, 0.9f);     // the built-in fuzz
            b.DeEmphasis = false;
        }

        /// <summary>
        /// Per-track differences.  The SP-1200's eight channels have different
        /// output filters (track t uses channel t % 8), and the Amiga's hard-pan
        /// variants put each track on a Paula channel.  A machine with a single
        /// track is not hard-panned: it would only ever use channel 0 (left),
        /// and is placed by its connection's panning instead.
        /// </summary>
        public static bool HasPerTrack(int model, int variant, int tracks)
            => model == SP1200 || ((model == AMIGA500 || model == AMIGA1200) && variant <= 1 && tracks != 1);

        public static void ApplyTrack(ref DacBlock b, int model, int variant, int track, int tone, int reso)
        {
            if (model == AMIGA500 || model == AMIGA1200)
            {
                // Paula's channels 0 and 3 are left, 1 and 2 right.
                int ch = track % 4;
                b.Pan = (ch == 0 || ch == 3) ? 1 : 2;
                return;
            }

            double toneMul = Math.Pow(2.0, (Math.Clamp(tone, 0, 200) - 100) / 100.0 * 2.0);
            float res = Math.Clamp(reso / 100f, 0f, 1f);
            int pair = (track % 8) / 2;
            if (variant == 1) pair = 0;
            if (variant == 2) pair = 3;
            switch (pair)
            {
                case 0:  // SSM2044, opens with the hit and settles back
                    b.VoiceType = FilterUnit.LADDER; b.VoiceFc = (float)(7000 * toneMul); b.VoiceRes = res;
                    b.VoiceDyn = 0.6f; b.VoiceDynTau = 0.12f;
                    break;
                case 1:  // fixed, darker pair
                    b.VoiceType = FilterUnit.POLE4; b.VoiceFc = (float)(8500 * toneMul); b.VoiceRes = 0f;
                    b.VoiceDyn = 0f;
                    break;
                case 2:  // fixed, brighter pair
                    b.VoiceType = FilterUnit.POLE4; b.VoiceFc = (float)(11000 * toneMul); b.VoiceRes = 0f;
                    b.VoiceDyn = 0f;
                    break;
                default: // unfiltered outputs
                    b.VoiceType = FilterUnit.OFF; b.VoiceDyn = 0f;
                    break;
            }
        }
    }
}

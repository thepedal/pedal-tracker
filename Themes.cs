// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 thepedal
//
// Pedal Tracker - panel themes: one per machine model, one for clean playback.
//
// A theme picks a kit (the layout and the shape of the controls, PanelKits.cs)
// and its colours.  They are our own designs that borrow the mood of each era
// and kind of machine; none copies a real front panel, and no logos are used.

namespace WDE.PedalTracker
{
    internal enum Kit { Clean, Blueprint, Rack, Drum, Keys, Desk, Toy }

    /// <summary>Colours are 0xRRGGBB.</summary>
    internal sealed record Theme(
        Kit Kit,
        uint Face,      // the front panel
        uint Panel,     // raised or inset areas on it
        uint Ink,       // text on Face and Panel
        uint Dim,       // quieter text on Face and Panel
        uint Line,      // engraving, borders
        uint A,         // main accent
        uint B,         // second accent
        uint Scr,       // screen background
        uint ScrInk,    // screen text and the output trace
        uint ScrDim,    // screen quiet text and the held trace
        uint Cap,       // knob, fader and slider caps
        uint Mark,      // the pointer on them
        bool Flip = false);

    internal static class Themes
    {
        public static readonly Theme Clean =
            new(Kit.Clean, 0xF2EEE3, 0xE5DFD0, 0x1D1C1A, 0x5E584E, 0xC9C1AE, 0xE5432D, 0x1F6F8B, 0xF2EEE3, 0x1D1C1A, 0x5E584E, 0x1D1C1A, 0xF2EEE3);

        // Same order as Models.All.
        static readonly Theme[] All =
        {
            // Custom
            new(Kit.Blueprint, 0x12397A, 0x163F86, 0xF2F7FF, 0xA9C4F2, 0x3E69B4, 0xFFD84D, 0x7FE3FF, 0x0D2E66, 0xF2F7FF, 0x7FA9EE, 0xF2F7FF, 0x12397A),
            // S900: pale grey, green glass
            new(Kit.Rack, 0xD5D6D2, 0xC4C6C1, 0x23262A, 0x555A5E, 0x9DA09B, 0x2459A8, 0xB3402E, 0xA9BC5A, 0x1C2609, 0x4B5B1E, 0x34383C, 0xF4F4EE),
            // S950: ivory and burnt orange
            new(Kit.Rack, 0xE9E1CC, 0xDACFB4, 0x2C261C, 0x665B47, 0xB9AC8D, 0xC2501A, 0x2E6B62, 0x2C3A2A, 0xB9F28B, 0x6FA05A, 0x4A4236, 0xFFD9A0, true),
            // S1000: cool silver, blue glass
            new(Kit.Rack, 0xC7CDD6, 0xB5BCC8, 0x1B212B, 0x4A5361, 0x8D96A5, 0xB8202E, 0x20549C, 0x173A9C, 0xEAF1FF, 0x86A6F2, 0x222832, 0xFFFFFF),
            // S3000: deep plum, white glass
            new(Kit.Rack, 0x2E2838, 0x3B3448, 0xEFEAF7, 0xB1A6C4, 0x574D68, 0x8FE3D2, 0xF29CB7, 0xDCE7F2, 0x1A2540, 0x667694, 0x15121B, 0x8FE3D2, true),
            // SP-1200: steel blue and signal red
            new(Kit.Drum, 0x3D4856, 0x323C49, 0xF0F3F6, 0xB3BECB, 0x596779, 0xFF4B3E, 0xF7C948, 0x2A0D0B, 0xFF6A52, 0xB8483B, 0xE8ECF0, 0xFF4B3E),
            // Emax: slate and yellow
            new(Kit.Keys, 0x23292B, 0x2E3638, 0xF1F3EE, 0xA4AFAE, 0x4A5557, 0xFFD400, 0x57C7B6, 0x0C1A17, 0x7CFFD9, 0x3D9C86, 0xFFD400, 0x23292B),
            // Emax II: ink and violet
            new(Kit.Keys, 0x1C1A2C, 0x29263E, 0xF0EEFF, 0xA9A4CC, 0x4B4670, 0xB18CFF, 0xFF8FA3, 0x120A24, 0xE0CCFF, 0x8E72C9, 0xB18CFF, 0x1C1A2C, true),
            // Emulator III: sand and oxblood
            new(Kit.Rack, 0xCDB997, 0xBCA680, 0x2A1D14, 0x5C4835, 0x97815D, 0x7D1F2B, 0x2F4F4F, 0x221611, 0xFFB45E, 0xB0713A, 0x3A2419, 0xF3E3C3),
            // MPC60: fog and cobalt
            new(Kit.Drum, 0xCFD2D4, 0xBDC2C6, 0x1F2430, 0x4B5362, 0x959DA6, 0x1D4ED8, 0xE0562B, 0xB9C9C0, 0x14231C, 0x4C6558, 0x2B3140, 0xFFFFFF),
            // MPC3000: biscuit and maroon
            new(Kit.Drum, 0xDCCFB8, 0xCBBB9F, 0x2B2119, 0x625240, 0xA99676, 0x8C1C3A, 0xD98E04, 0x20342D, 0xBDF0C9, 0x6D9E80, 0x40332A, 0xFFE9C4, true),
            // EPS: black and aqua
            new(Kit.Keys, 0x141618, 0x1F2326, 0xEEF4F5, 0x9AA7AB, 0x3C4549, 0x19D3C5, 0xF45B69, 0x04110F, 0x5CF7E4, 0x2F9A8E, 0x19D3C5, 0x141618),
            // ASR-10: black and hot magenta
            new(Kit.Keys, 0x17131A, 0x251E2A, 0xF8F0F8, 0xB5A3B8, 0x4B3D52, 0xFF3E8A, 0x3ED9FF, 0x05131A, 0x7DE8FF, 0x3B8FA6, 0xFF3E8A, 0x17131A, true),
            // S-550: pine and phosphor
            new(Kit.Rack, 0x1D3A35, 0x27493F, 0xE8F5EC, 0x9FC2B0, 0x43695D, 0x7CF29A, 0xFFC857, 0x061208, 0x6BFF8E, 0x2F9C4B, 0x0F211D, 0x7CF29A),
            // S-760: graphite and amber glass
            new(Kit.Rack, 0x3A3A3C, 0x48484B, 0xF4F1EA, 0xBBB6AC, 0x666669, 0xFF9F1C, 0x6EC1E4, 0x2B1600, 0xFFB52E, 0xB5751A, 0x1C1C1E, 0xFF9F1C, true),
            // FZ-1: cocoa and lime
            new(Kit.Keys, 0x2B211C, 0x3A2D26, 0xF6EFE6, 0xBBA898, 0x5E4A3F, 0xB9F227, 0xFF7A45, 0xC6D3B4, 0x1C2614, 0x5B6B4A, 0xB9F227, 0x2B211C),
            // Amiga 500: blue desk, orange highlights
            new(Kit.Desk, 0x0B53A5, 0xFFFFFF, 0x0A0A14, 0x43527A, 0x0A0A14, 0xFF8A00, 0x0B53A5, 0x0A0A14, 0xFFFFFF, 0xFF8A00, 0xFF8A00, 0x0A0A14),
            // Amiga 1200: grey desk, soft blue
            new(Kit.Desk, 0x9A9AA2, 0xD0D0D6, 0x101014, 0x45454F, 0x101014, 0x5B84C4, 0xE7B7A2, 0x101014, 0xE8E8F0, 0x7FA6E0, 0x5B84C4, 0xFFFFFF),
            // Atari ST: green desk, black and white
            new(Kit.Desk, 0x3FB54A, 0xFFFFFF, 0x000000, 0x4A4A4A, 0x000000, 0x000000, 0x3FB54A, 0xFFFFFF, 0x000000, 0x3A9443, 0x000000, 0xFFFFFF, true),
            // Atari STE: teal desk, rose
            new(Kit.Desk, 0x1E8C93, 0xFDFBF5, 0x14141A, 0x4E4E58, 0x14141A, 0xD6336C, 0x1E8C93, 0x14141A, 0xFDFBF5, 0xF58AB0, 0xD6336C, 0xFFFFFF, true),
            // SK-1: coral toy
            new(Kit.Toy, 0xF26B5B, 0xFFF3DF, 0x33203A, 0x6B4A66, 0xB9422F, 0x2BB3A3, 0xFFC93C, 0x33203A, 0xFFE9A8, 0xC78FB0, 0x33203A, 0xFFFFFF),
            // VSS-30: lilac toy
            new(Kit.Toy, 0x8C7AE6, 0xF7F2FF, 0x231A4C, 0x5A4F8A, 0x5B49B8, 0xFF5D8F, 0x3DDC97, 0x231A4C, 0xBDF7E0, 0x8F86D8, 0x231A4C, 0xFFFFFF, true),
            // Mirage: midnight and ember
            new(Kit.Keys, 0x101A2E, 0x1A2742, 0xF2F0E8, 0x9FB0CF, 0x35466B, 0xFF7B1C, 0x6FD0FF, 0x1B0700, 0xFF8A3C, 0xB2531B, 0xFF7B1C, 0x101A2E, true),
            // S01: olive half-rack
            new(Kit.Rack, 0x4B5239, 0x59614A, 0xF5F3E3, 0xC9CBB0, 0x767E5F, 0xF2E205, 0xFF8552, 0x1F2A12, 0xD9F27E, 0x86A045, 0x23271A, 0xF2E205),
            // SP-202: ice blue and tangerine
            new(Kit.Drum, 0xA9C7D9, 0x93B4C9, 0x13222E, 0x34495A, 0x6C8EA5, 0xE8590C, 0x2F6F4F, 0x13222E, 0xFFB27A, 0xB07A55, 0x13222E, 0xFFB27A, true),
        };

        public static Theme For(int model) => model >= 0 && model < All.Length ? All[model] : Clean;
        public static int Count => All.Length;
    }
}

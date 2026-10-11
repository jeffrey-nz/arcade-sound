// The band: plays a Song (chords + melody + styles) into a stereo buffer.
//
// From pickle-park's Band.cs (tools/sound), moved here whole: the same voices, the same
// arithmetic, with the sample rate taken from the Mix rather than a constant (so at 24 kHz
// every sample is what pickle-park rendered) and PicklePark.Sim's Rng replaced by this
// engine's identical one. See docs/ENGINE.md, "The band".

using System;
using System.Collections.Generic;

namespace ArcadeSound
{
    public static partial class Band
    {
        /// pickle-park's rate: a phone speaker has nothing above 12 kHz to lose.
        public const int DefaultRate = 24000;
        public const int Channels = 2;

        // FLOW. A song plays its form `Passes` times before it loops, the second pass varied
        // (another lead voice, a countermelody, busier drums, a breakdown that builds back up).
        // Intro() renders a song's "ready…" bars, played once before the loop; Transition()
        // renders the one-bar roll-and-riser that carries the score into a faster theme.

        // ── RENDERING A SONG ─────────────────────────────────────────────────────────

        /// The loop (or the whole jingle), interleaved stereo.
        public static float[] Play(Song s, int rate = DefaultRate)
        {
            float beat = 60f / s.Bpm;
            int bars = Notation.BarCount(s);
            int passes = Math.Max(1, s.Passes);
            float seconds = passes * bars * 4f * beat + (s.Loop ? 0f : 1.0f);
            var m = new Mix((int)(seconds * rate), s.Loop, beat, s.Swing, s.Name.Length * 7919 + 17, rate);
            var chords = Notation.Chords(s);
            var melody = Notation.Melody(s);

            for (int pass = 0; pass < passes; pass++)
            {
                int off = pass * bars * 8;
                bool second = pass > 0;
                var lead = second && s.Lead2 != Voice.None ? s.Lead2 : s.Lead;

                // ── THE TUNE ─────────────────────────────────────────────────────────
                foreach (var n in melody)
                {
                    float at = m.Time(off + n.At), dur = m.Time(off + n.At + n.Len) - at;
                    Note(m, lead, at, dur * 0.94f, n.Midi, 0.16f, -0.05f, 0.22f);
                            // The anthem's second pass doubles the tune an octave down, off to one
                    // side: a section, not a louder soloist.
                    if (second && s.Lead2 == s.Lead) Note(m, lead, at, dur * 0.94f, n.Midi - 12, 0.08f, 0.6f, 0.2f);
                }

                // ── THE CHANGES ──────────────────────────────────────────────────────
                for (int ci = 0; ci < chords.Count; ci++)
                {
                    var c = chords[ci];
                    var next = chords[(ci + 1) % chords.Count];
                    var cc = new Chord { Root = c.Root, Tones = c.Tones, At = c.At + off, Len = c.Len };
                    int bar = c.At / 8;
                    bool broken = second && s.Breakdown && bars == 16 && bar >= 8 && bar < 12;
                    Bass(m, s, cc, next, broken);
                    if (!broken) Comp(m, s, cc);
                    if (s.Pad != Voice.None) Pad(m, s.Pad, cc);
                    if (second && s.Counter != Voice.None && !broken) Counter(m, s.Counter, cc);
                }

                // ── THE KIT ──────────────────────────────────────────────────────────
                for (int bar = 0; bar < bars; bar++)
                {
                    bool broken = second && s.Breakdown && bars == 16 && bar >= 8 && bar < 12;
                    bool phraseStart = bar % s.Phrase == 0;
                    bool phraseEnd = bar % s.Phrase == s.Phrase - 1;
                    int b0 = off + bar * 8;
                    if (broken)
                    {
                        // The breakdown: kick and claps, and a riser across its last bar
                        // that lands on the crash of the final phrase.
                        Kick(m, m.Time(b0), 0.26f);
                        Clap(m, m.Time(b0 + 2), 0.12f); Clap(m, m.Time(b0 + 6), 0.12f);
                        if (bar == 11) Riser(m, m.Time(b0), m.Time(b0 + 8) - m.Time(b0), 0.10f);
                        continue;
                    }
                    Drums(m, s.Drums, b0, bar, phraseStart, phraseEnd && s.Loop, second);
                }
            }

            return Master.Classic(m, s.Level, s.Loop);
        }

        /// A song's intro: `IntroBars` of "ready…" — the band tuning up to the downbeat.
        /// Interleaved stereo; null when the song has none.
        public static float[] Intro(Song s, int rate = DefaultRate)
        {
            if (s.IntroBars <= 0) return null;
            float beat = 60f / s.Bpm;
            var m = new Mix((int)(s.IntroBars * 4f * beat * rate), false, beat, s.Swing, 99, rate);
            var first = Notation.Chords(s)[0];
            int last = (s.IntroBars - 1) * 8;
            // A stab of the first chord on each bar, a pulse of hats, a riser over the lot
            // and a fill down the last two beats into the song's bar one.
            for (int bar = 0; bar < s.IntroBars; bar++)
            {
                PlayChord(m, s.Comp == Voice.None ? Voice.Organ : s.Comp, m.Time(bar * 8), beat * 1.5f, Voicing(first, 60), 0.05f, 0f, 0.3f);
                Kick(m, m.Time(bar * 8), 0.28f);
                for (int e = 0; e < 8; e++) Hat(m, m.Time(bar * 8 + e), 0.035f, false);
            }
            Riser(m, 0f, s.IntroBars * 4f * beat, 0.09f);
            for (int e = 4; e < 8; e++) Tom(m, m.Time(last + e), 190f - (e - 4) * 25f, 0.15f);
            return Master.Classic(m, s.Level * 0.9f, false);
        }

        /// One bar that carries the score into game point: a snare roll that grows, toms,
        /// and a riser. The point theme's first beat is the landing.
        public static float[] Transition(float bpm, int rate = DefaultRate)
        {
            float beat = 60f / bpm;
            var m = new Mix((int)(4f * beat * rate), false, beat, 0f, 7, rate);
            for (int i = 0; i < 16; i++)
                Snare(m, i * beat * 0.25f, 0.05f + i * 0.009f);
            Tom(m, beat * 3f, 170f, 0.16f); Tom(m, beat * 3.5f, 120f, 0.18f);
            Riser(m, 0f, 4f * beat, 0.14f);
            OrchHit(m, 0f, beat, new[] { 60, 64, 67 }, 0.05f);
            return Master.Classic(m, 0.8f, false);
        }

        public static void Bass(Mix m, Song s, Chord ch, Chord next, bool broken)
        {
            int root = BassMidi(ch.Root);
            int third = root + ch.Tones[1], fifth = root + 7, oct = root + 12;
            const float G = 0.22f;
            void N(int e, int len, int midi, bool pop = false)
                => BassNote(m, s.BassVoice, m.Time(ch.At + e), m.Time(ch.At + e + len) - m.Time(ch.At + e), midi, G, pop);
            if (broken) { N(0, Math.Min(8, ch.Len), root); return; }        // the breakdown: long notes
            switch (s.Bass)
            {
                case BassStyle.Walk:
                {
                    int target = BassMidi(next.Root);
                    int approach = target > root ? target - 1 : target + 1;
                    if (ch.Len >= 8) { N(0, 2, root); N(2, 2, third, true); N(4, 2, fifth); N(6, 2, approach, true); }
                    else { N(0, 2, root); N(2, 2, fifth, true); }
                    break;
                }
                case BassStyle.Rock:
                    for (int e = 0; e < ch.Len; e++) N(e, 1, (e % 4 == 2) ? oct : root, e % 4 == 2);
                    break;
                case BassStyle.Drive:
                    for (int e = 0; e < ch.Len; e++) N(e, 1, e % 4 == 3 ? fifth : root);
                    break;
                case BassStyle.Pulse:
                    for (int e = 0; e < ch.Len; e++) N(e, 1, e % 2 == 0 ? root : oct);
                    break;
                case BassStyle.Half:
                    N(0, Math.Min(4, ch.Len), root);
                    if (ch.Len > 4) N(4, 4, fifth);
                    break;
                case BassStyle.BoomChick:
                    // The boom of a boom-chick (the comp's Chop is the chick), the oom of an
                    // oom-pah: the root on one, the fifth on three, and a walk up into the
                    // next chord when it changes.
                    N(0, 2, root);
                    if (ch.Len > 4)
                    {
                        int target = BassMidi(next.Root);
                        if (next.Root != ch.Root) { N(4, 1, fifth); N(6, 1, target > root ? target - 2 : target + 2); N(7, 1, target > root ? target - 1 : target + 1); }
                        else N(4, 2, fifth);
                    }
                    break;
            }
        }

        // ── CHORDS: COMPING, PADS, COUNTERMELODY ─────────────────────────────────────

        public static int[] Voicing(Chord ch, int floor)
        {
            var v = new int[ch.Tones.Length];
            for (int i = 0; i < v.Length; i++) v[i] = floor + ((ch.Root + ch.Tones[i]) % 12);
            return v;
        }

        public static void Comp(Mix m, Song s, Chord ch)
        {
            if (s.Comp == Voice.None || s.CompStyle == CompStyle.None) return;
            var v = Voicing(ch, 60);
            int r = 48 + ch.Root % 12;
            var power = new[] { r, r + 7, r + 12 };
            float beat = m.Beat;
            void Hit(int e, float beats, int[] notes, float g)
                => PlayChord(m, s.Comp, m.Time(ch.At + e), beats * beat, notes, g, 0.25f, 0.2f);
            switch (s.CompStyle)
            {
                case CompStyle.Stabs:     // off-beat skanks
                    for (int e = 1; e < ch.Len; e += 2) Hit(e, 0.28f, v, 0.045f);
                    break;
                case CompStyle.Power:     // chugging power chords, eighths with an accent
                    for (int e = 0; e < ch.Len; e++) Hit(e, e % 4 == 0 ? 0.45f : 0.38f, power, e % 4 == 0 ? 0.06f : 0.04f);
                    break;
                case CompStyle.Pad:
                    Hit(0, ch.Len * 0.5f - 0.1f, v, 0.03f);
                    break;
                case CompStyle.Battle:    // palm-muted 3-3-2
                    for (int e = 0; e < ch.Len; e++)
                    {
                        bool accent = e == 0 || e == 3 || e == 6;
                        Hit(e, accent ? 0.35f : 0.15f, power, accent ? 0.065f : 0.025f);
                    }
                    break;
                case CompStyle.Hits:
                    Hit(0, 1.2f, power, 0.06f);
                    if (ch.Len > 3) Hit(3, 0.6f, v, 0.04f);
                    break;
                case CompStyle.Chop:      // the chick of a boom-chick, the pah of an oom-pah: two and four
                    for (int e = 2; e < ch.Len; e += 4) Hit(e, 0.35f, v, 0.05f);
                    break;
                case CompStyle.Charleston: // a jazz pianist's comp: on one, and the and of two
                    Hit(0, 0.6f, v, 0.045f);
                    if (ch.Len > 3) Hit(3, 0.45f, v, 0.04f);
                    break;
            }
        }

        public static void Pad(Mix m, Voice v, Chord ch)
        {
            var notes = Voicing(ch, 55);
            float at = m.Time(ch.At), dur = m.Time(ch.At + ch.Len) - at;
            PlayChord(m, v, at, dur, notes, v == Voice.Organ ? 0.012f : 0.028f, 0f, 0.3f, pad: true);
        }

        /// The second pass's countermelody: the chord's tones as running eighths, up and
        /// back, an octave above the tune's floor, panned opposite the lead.
        public static void Counter(Mix m, Voice v, Chord ch)
        {
            var tones = Voicing(ch, 72);
            int n = tones.Length, cycle = Math.Max(1, 2 * n - 2);
            for (int e = 0; e < ch.Len; e++)
            {
                int k = e % cycle;
                int idx = k < n ? k : 2 * n - 2 - k;
                Note(m, v, m.Time(ch.At + e), m.Beat * 0.45f, tones[idx], 0.06f, 0.55f, 0.25f);
            }
        }

        // ── THE KIT ──────────────────────────────────────────────────────────────────

        public static void Drums(Mix m, DrumStyle style, int b0, int bar, bool phraseStart, bool fill, bool second)
        {
            float T(int e) => m.Time(b0 + e);
            switch (style)
            {
                case DrumStyle.Swing:
                    if (phraseStart) Crash(m, T(0), 0.05f);
                    Kick(m, T(0), 0.26f); Kick(m, T(4), 0.2f);
                    Snare(m, T(2), 0.11f); Snare(m, T(6), 0.13f);
                    foreach (int e in new[] { 0, 2, 3, 4, 6, 7 }) Ride(m, T(e), e % 2 == 0 ? 0.05f : 0.03f);
                    if (second) { foreach (int e in new[] { 1, 3, 5, 7 }) Tambourine(m, T(e), 0.035f); Cowbell(m, T(0), 0.05f); }
                    if (fill) { Snare(m, T(5), 0.09f); Snare(m, T(7), 0.11f); }
                    break;
                case DrumStyle.Rock:
                    if (phraseStart) Crash(m, T(0), 0.07f);
                    Kick(m, T(0), 0.32f); Kick(m, T(3), 0.22f); Kick(m, T(4), 0.3f);
                    Snare(m, T(2), 0.18f); Snare(m, T(6), 0.18f);
                    if (second) Clap(m, T(6), 0.08f);
                    for (int e = 0; e < 8; e++)
                    {
                        if (second) Ride(m, T(e), e % 2 == 0 ? 0.05f : 0.03f);
                        else Hat(m, T(e), e % 2 == 0 ? 0.06f : 0.035f, e == 7 && !fill);
                    }
                    if (fill) { Tom(m, T(5), 170f, 0.15f); Tom(m, T(6), 140f, 0.16f); Tom(m, T(7), 110f, 0.17f); }
                    break;
                case DrumStyle.Anthem:
                    if (phraseStart) Crash(m, T(0), 0.08f);
                    Kick(m, T(0), 0.34f); Kick(m, T(3), 0.22f); Kick(m, T(4), 0.32f); Kick(m, T(7), 0.18f);
                    Snare(m, T(2), 0.19f); Snare(m, T(6), 0.19f); Clap(m, T(6), 0.07f);
                    for (int e = 0; e < 16; e++)
                        Hat(m, m.Time(b0 + e / 2) + (e % 2) * m.Beat * 0.25f, e % 4 == 0 ? 0.07f : 0.045f, false);
                    if (fill) { Snare(m, T(6), 0.12f); Snare(m, T(6) + m.Beat * 0.25f, 0.13f); Snare(m, T(7), 0.15f); Snare(m, T(7) + m.Beat * 0.25f, 0.17f); }
                    break;
                case DrumStyle.Battle:
                    if (phraseStart) Crash(m, T(0), 0.07f);
                    foreach (int e in new[] { 0, 2, 4, 6 }) Kick(m, T(e), 0.3f);
                    Snare(m, T(2), 0.17f); Snare(m, T(6), 0.17f);
                    foreach (int e in new[] { 1, 3, 5, 7 }) Hat(m, T(e), 0.07f, true);
                    foreach (int e in new[] { 0, 2, 4, 6 }) Hat(m, T(e), 0.045f, false);
                    if (second) foreach (int e in new[] { 0, 3, 6 }) Cowbell(m, T(e), 0.045f);
                    Tom(m, T(7), 120f, 0.1f);
                    if (fill) { Tom(m, T(4), 180f, 0.14f); Tom(m, T(5), 150f, 0.15f); Tom(m, T(6), 120f, 0.16f); Tom(m, T(7), 95f, 0.17f); }
                    break;
                case DrumStyle.Light:
                    Kick(m, T(0), 0.1f);
                    foreach (int e in new[] { 0, 2, 4, 6 }) Hat(m, T(e), 0.03f, false);
                    foreach (int e in new[] { 1, 3, 5, 7 }) Shaker(m, T(e), 0.03f);
                    if (second) Cowbell(m, T(4), 0.025f);
                    break;
                case DrumStyle.Train:
                    // Brushes on a snare: every eighth a sweep, the back beat a slap, and a soft
                    // kick under one and three. A bluegrass band's "train beat".
                    Kick(m, T(0), 0.14f); Kick(m, T(4), 0.12f);
                    for (int e = 0; e < 8; e++) Brush(m, T(e), e == 2 || e == 6 ? 0.10f : 0.04f, e == 2 || e == 6);
                    if (second) foreach (int e in new[] { 1, 3, 5, 7 }) Shaker(m, T(e), 0.025f);
                    if (phraseStart && second) Crash(m, T(0), 0.03f);
                    break;
                case DrumStyle.March:
                    // A marching band: the bass drum on one and three, the snare on two and four
                    // with a roll into the next bar, the cymbals at each phrase.
                    if (phraseStart) Crash(m, T(0), 0.06f);
                    Kick(m, T(0), 0.30f); Kick(m, T(4), 0.26f);
                    Snare(m, T(2), 0.12f); Snare(m, T(6), 0.12f);
                    for (int k = 0; k < (second ? 6 : 4); k++)
                        Snare(m, T(second ? 5 : 6) + k * m.Beat * 0.25f, 0.035f + k * 0.008f);
                    if (fill) { Snare(m, T(4), 0.09f); Snare(m, T(5), 0.1f); }
                    break;
                case DrumStyle.Chip:
                    // A noise channel and a triangle's kick, every hit a few steps of volume.
                    ChipKick(m, T(0), 0.30f); ChipKick(m, T(3), 0.2f); ChipKick(m, T(4), 0.28f);
                    ChipNoise(m, T(2), 0.12f, 0.09f); ChipNoise(m, T(6), 0.12f, 0.09f);
                    for (int e = 0; e < 8; e++) ChipNoise(m, T(e), e % 2 == 0 ? 0.035f : 0.02f, 0.018f);
                    if (fill) { ChipNoise(m, T(5), 0.08f, 0.05f); ChipNoise(m, T(7), 0.1f, 0.05f); }
                    break;
                case DrumStyle.LoFi:
                    // A sleepy boom-bap: a soft kick, a dull snare, swung hats, and the record's
                    // own crackle under it.
                    SoftKick(m, T(0), 0.2f); SoftKick(m, T(3), 0.12f); SoftKick(m, T(5), 0.14f);
                    Snare(m, T(2), 0.06f); Snare(m, T(6), 0.06f);
                    for (int e = 0; e < 8; e++) Hat(m, T(e), e % 2 == 0 ? 0.025f : 0.016f, false);
                    Crackle(m, T(0), m.Time(b0 + 8) - T(0));
                    break;
                case DrumStyle.Jazz:
                    // The ride's spang-a-lang, the hi-hat's foot on two and four, a feathered
                    // kick, and the snare's chatter now and then.
                    foreach (int e in new[] { 0, 2, 3, 4, 6, 7 }) Ride(m, T(e), e % 2 == 0 ? 0.05f : 0.032f);
                    Hat(m, T(2), 0.04f, false); Hat(m, T(6), 0.04f, false);
                    for (int e = 0; e < 8; e += 2) Kick(m, T(e), 0.07f);
                    if (second || bar % 2 == 1) { Snare(m, T(3), 0.03f); Snare(m, T(7), 0.04f); }
                    if (fill) { Snare(m, T(5), 0.06f); Snare(m, T(6), 0.07f); Snare(m, T(7), 0.09f); }
                    break;
                case DrumStyle.Fanfare:
                    if (bar == 0) { Crash(m, T(0), 0.08f); Kick(m, T(0), 0.3f); }
                    if (bar == 1) for (int e = 0; e < 8; e++) Snare(m, T(e), 0.05f + e * 0.012f);
                    if (bar == 2) { Crash(m, T(0), 0.1f); Kick(m, T(0), 0.34f); }
                    break;
            }
        }
    }
}

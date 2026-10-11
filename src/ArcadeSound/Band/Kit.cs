// The band's kit: kicks, snares, hats, cymbals, toms, hand percussion, risers.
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
        /// The lo-fi kit's kick: the kick without the beater's click, rounder and further off.
        public static void SoftKick(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.3f * m.Rate);
            float ph = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                ph = (ph + (46f + 80f * MathF.Exp(-t * 28f)) / m.Rate) % 1f;
                m.Add(start + i, MathF.Sin(2f * MathF.PI * ph) * MathF.Exp(-t * 9f) * MathF.Min(1f, t / 0.002f) * g, 0f, 0.02f);
                int k = m.Idx(start + i);
                if (k >= 0) m.Duck[k] = MathF.Max(m.Duck[k], MathF.Exp(-t * 7f));
            }
        }

        /// Brushes on a snare: a sweep of soft noise, or with `slap` a firmer stroke.
        public static void Brush(Mix m, float at, float g, bool slap)
        {
            int start = (int)(at * m.Rate), len = (int)((slap ? 0.12f : 0.09f) * m.Rate);
            var f = new Svf(m.Rate); f.Set(slap ? 3200f : 4800f, 0.7f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, u = t / (len / (float)m.Rate);
                float env = slap ? MathF.Exp(-t * 30f) : MathF.Sin(MathF.PI * u) * 0.8f;
                m.Add(start + i, f.Band(m.Rng.Value * 2f - 1f) * 2f * env * g, 0.1f, 0.2f);
            }
        }

        /// A chip's kick: the triangle swept down fast, in steps.
        public static void ChipKick(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.12f * m.Rate);
            float ph = 0.25f;                                              // the triangle's zero crossing
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                ph = (ph + (45f + 160f * MathF.Exp(-t * 40f)) / m.Rate) % 1f;
                float tri = 1f - 4f * MathF.Abs(ph - 0.5f);
                m.Add(start + i, MathF.Round(tri * 7.5f) / 7.5f * MathF.Exp(-t * 18f) * g, 0f, 0f);
                int k = m.Idx(start + i);
                if (k >= 0) m.Duck[k] = MathF.Max(m.Duck[k], MathF.Exp(-t * 7f));
            }
        }

        /// A chip's noise channel: a burst of stepped-volume noise, `secs` long.
        public static void ChipNoise(Mix m, float at, float g, float secs)
        {
            int start = (int)(at * m.Rate), len = (int)(secs * m.Rate);
            float held = 0f;
            for (int i = 0; i < len; i++)
            {
                if (i % 3 == 0) held = m.Rng.Value * 2f - 1f;          // the LFSR's coarse clock
                float env = MathF.Floor((1f - i / (float)len) * 15f) / 15f * MathF.Min(1f, i / (0.001f * m.Rate));
                m.Add(start + i, held * env * g, 0.2f, 0.05f);
            }
        }

        /// A record's crackle across `dur`: a few dozen tiny ticks and a breath of hiss.
        public static void Crackle(Mix m, float at, float dur)
        {
            int start = (int)(at * m.Rate), len = (int)(dur * m.Rate);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float white = m.Rng.Value * 2f - 1f;
                lp += (white - lp) * 0.08f;
                float tick = m.Rng.Value < 0.0009f ? (m.Rng.Value * 2f - 1f) * 0.6f : 0f;
                m.Add(start + i, (lp * 0.012f + tick * 0.05f), 0f, 0f);
            }
        }

        public static void Kick(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.3f * m.Rate);
            float ph = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                ph = (ph + (48f + 110f * MathF.Exp(-t * 32f)) / m.Rate) % 1f;
                float s = MathF.Sin(2f * MathF.PI * ph) * MathF.Exp(-t * 10f)
                        + (m.Rng.Value * 2f - 1f) * MathF.Exp(-t * 600f) * 0.4f;       // the beater's click
                m.Add(start + i, s * g, 0f, 0.02f);
                int k = m.Idx(start + i);
                if (k >= 0) m.Duck[k] = MathF.Max(m.Duck[k], MathF.Exp(-t * 7f));
            }
        }

        public static void Snare(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.2f * m.Rate);
            var f = new Svf(m.Rate); f.Set(2400f, 0.9f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float noise = f.Band(m.Rng.Value * 2f - 1f) * 2.2f * MathF.Exp(-t * 17f);
                float tone = MathF.Sin(2f * MathF.PI * 185f * t) * MathF.Exp(-t * 28f) * 0.6f;
                m.Add(start + i, (noise + tone) * g, 0.08f, 0.25f);
            }
        }

        public static void Clap(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.15f * m.Rate);
            var f = new Svf(m.Rate); f.Set(1300f, 1.2f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                // Three hands a few milliseconds apart, and the room after them.
                float e = t < 0.033f ? MathF.Exp(-(t % 0.011f) * 380f) : 0.7f * MathF.Exp(-(t - 0.033f) * 22f);
                m.Add(start + i, f.Band(m.Rng.Value * 2f - 1f) * 2.5f * e * g, -0.12f, 0.35f);
            }
        }

        public static void Hat(Mix m, float at, float g, bool open)
        {
            int start = (int)(at * m.Rate), len = (int)((open ? 0.16f : 0.045f) * m.Rate);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float white = m.Rng.Value * 2f - 1f;
                lp += (white - lp) * 0.3f;
                m.Add(start + i, (white - lp) * MathF.Exp(-t * (open ? 16f : 70f)) * g, 0.35f, 0.05f);
            }
        }

        /// The ride: a metallic cluster of square partials over sizzle.
        public static void Ride(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.5f * m.Rate);
            float[] fr = { 3180f, 4130f, 5270f, 6390f };
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, s = 0f;
                foreach (float f in fr) s += MathF.Sin(2f * MathF.PI * f * t) > 0f ? 1f : -1f;
                float white = m.Rng.Value * 2f - 1f; lp += (white - lp) * 0.3f;
                m.Add(start + i, (s * 0.12f + (white - lp) * 0.5f) * MathF.Exp(-t * 7f) * g, -0.35f, 0.08f);
            }
        }

        public static void Tambourine(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.12f * m.Rate);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float white = m.Rng.Value * 2f - 1f; lp += (white - lp) * 0.2f;
                float jingle = MathF.Sin(2f * MathF.PI * 7200f * t) * MathF.Sin(2f * MathF.PI * 5100f * t);
                m.Add(start + i, ((white - lp) * 0.7f + jingle * 0.4f) * MathF.Exp(-t * 28f) * g, 0.6f, 0.1f);
            }
        }

        public static void Shaker(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.07f * m.Rate);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, u = t / 0.07f;
                float white = m.Rng.Value * 2f - 1f; lp += (white - lp) * 0.25f;
                m.Add(start + i, (white - lp) * MathF.Sin(MathF.PI * u) * g, 0.45f, 0.05f);
            }
        }

        /// The cowbell — this is a farm.
        public static void Cowbell(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.22f * m.Rate);
            var f = new Svf(m.Rate); f.Set(760f, 2.2f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float sq = (MathF.Sin(2f * MathF.PI * 562f * t) > 0f ? 1f : -1f) + (MathF.Sin(2f * MathF.PI * 845f * t) > 0f ? 1f : -1f);
                m.Add(start + i, f.Band(sq) * 1.6f * MathF.Exp(-t * 16f) * g, -0.45f, 0.15f);
            }
        }

        public static void Crash(Mix m, float at, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(1.3f * m.Rate);
            float lp = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float white = m.Rng.Value * 2f - 1f; lp += (white - lp) * 0.3f;
                m.Add(start + i, (white - lp) * MathF.Exp(-t * 2.6f) * g, 0.25f, 0.2f);
            }
        }

        public static void Tom(Mix m, float at, float hz, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(0.3f * m.Rate);
            float ph = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                ph = (ph + hz * (0.7f + 0.3f * MathF.Exp(-t * 18f)) / m.Rate) % 1f;
                m.Add(start + i, MathF.Sin(2f * MathF.PI * ph) * MathF.Exp(-t * 9f) * g, (hz - 140f) / 120f, 0.2f);
            }
        }

        /// White noise through a low-pass that opens across `dur`, and a rising tone: the
        /// build into whatever comes next.
        public static void Riser(Mix m, float at, float dur, float g)
        {
            int start = (int)(at * m.Rate), len = (int)(dur * m.Rate);
            var f = new Svf(m.Rate);
            float ph = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, u = t / dur;
                if ((i & 31) == 0) f.Set(300f + 7000f * u * u, 1.3f);
                ph = (ph + (220f + 660f * u * u) / m.Rate) % 1f;
                float s = f.Low(m.Rng.Value * 2f - 1f) * 1.2f + MathF.Sin(2f * MathF.PI * ph) * 0.25f;
                m.Add(start + i, s * u * u * g, 0f, 0.3f);
            }
        }
    }
}

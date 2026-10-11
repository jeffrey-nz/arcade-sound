// Building blocks for sound effects: mono buffers you make, shape, layer and level.
//
// The games' cues are their own data (pickle-park's Sfx.cs, Homeward's Sfx.cs, a fighter's
// hits). What they kept rewriting is here instead: a swept-noise whoosh, a pitched thud, a
// tone sweep, metal partials, a crackle, layering and levelling, and the seeded variant
// nudge that keeps the twentieth repeat from being the first one again.
//
// Everything takes the rate explicitly and an Rng seed, so a cue is deterministic.

using System;
using System.Collections.Generic;

namespace ArcadeSound
{
    public static class SfxKit
    {
        public static float[] Buffer(float secs, int rate) => new float[Math.Max(1, (int)(secs * rate))];

        /// A swell envelope: up over `attack` (0..1 of the length), down over the rest.
        public static float Swell(float u, float attack)
        {
            if (u < attack) return MathF.Sin(u / attack * MathF.PI * 0.5f);
            float v = 1f - (u - attack) / (1f - attack);
            return v * v;
        }

        /// Noise through a band-pass sweeping f0 → f1 (exponentially), with a swell: air
        /// moving. A low sweep is a heavy swing; a high, short one is a jab.
        public static float[] Whoosh(int rate, float secs, float f0, float f1, float q, float attack, int seed, float gain = 1f)
        {
            var b = Buffer(secs, rate);
            var rng = new Rng(seed);
            var f = new Svf(rate);
            for (int i = 0; i < b.Length; i++)
            {
                float u = i / (float)b.Length;
                if ((i & 15) == 0) f.Set(f0 * MathF.Pow(f1 / f0, u), q);
                b[i] = f.Band(rng.Bipolar) * Swell(u, attack) * gain;
            }
            return b;
        }

        /// A pitched thud: a sine falling f0 → f1 with an exponential decay, plus a click.
        public static float[] Thud(int rate, float secs, float f0, float f1, float decay, float click, int seed, float gain = 1f)
        {
            var b = Buffer(secs, rate);
            var rng = new Rng(seed);
            float ph = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)rate;
                ph += (f1 + (f0 - f1) * MathF.Exp(-t * 30f)) / rate;
                float s = MathF.Sin(Dsp.TwoPi * ph) * MathF.Exp(-t * decay) + rng.Bipolar * MathF.Exp(-t * 300f) * click;
                b[i] = s * MathF.Min(1f, t / 0.0008f) * gain;
            }
            return b;
        }

        /// Filtered noise with an exponential decay (`hp`/`lp` 0 = off).
        public static float[] Noise(int rate, float secs, float decay, float hp, float lp, int seed, float gain = 1f, float attack = 0.001f)
        {
            var b = Buffer(secs, rate);
            var rng = new Rng(seed);
            var h = new Svf(rate); if (hp > 0f) h.Set(hp, 0.7f);
            var l = new Svf(rate); if (lp > 0f) l.Set(lp, 0.7f);
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)rate;
                float v = rng.Bipolar;
                if (hp > 0f) v = h.High(v, 0.7f);
                if (lp > 0f) v = l.Low(v);
                b[i] = v * MathF.Exp(-t * decay) * MathF.Min(1f, t / attack) * gain;
            }
            return b;
        }

        /// A tone sliding f0 → f1 (exponentially) under an envelope; `wave` 0 sine, 1 square,
        /// 2 saw (band-limited).
        public static float[] Sweep(int rate, float secs, float f0, float f1, int wave, float attack, float gain = 1f)
        {
            var b = Buffer(secs, rate);
            float ph = 0f;
            for (int i = 0; i < b.Length; i++)
            {
                float u = i / (float)b.Length;
                float hz = f0 * MathF.Pow(f1 / f0, u), dt = hz / rate;
                ph = (ph + dt) % 1f;
                float s = wave == 1 ? Dsp.Pulse(ph, dt, 0.5f) : wave == 2 ? Dsp.Saw(ph, dt) : MathF.Sin(Dsp.TwoPi * ph);
                b[i] = s * Swell(u, attack) * gain;
            }
            return b;
        }

        /// Struck metal: sine partials each with its own decay (a blade, a bell, a cymbal).
        public static float[] Ring(int rate, float secs, float[] hz, float[] amp, float[] decay, float gain = 1f)
        {
            var b = Buffer(secs, rate);
            for (int i = 0; i < b.Length; i++)
            {
                float t = i / (float)rate, s = 0f;
                for (int k = 0; k < hz.Length; k++)
                    if (hz[k] < rate * 0.45f) s += MathF.Sin(Dsp.TwoPi * hz[k] * t) * amp[k] * MathF.Exp(-t * decay[k]);
                b[i] = s * MathF.Min(1f, t / 0.0005f) * gain;
            }
            return b;
        }

        /// Crackle: `perSecond` random clicks (each a few samples of decaying noise) over a
        /// hiss, the density following `shape(u)`.
        public static float[] Crackle(int rate, float secs, float perSecond, float hiss, Func<float, float> shape, int seed, float gain = 1f)
        {
            var b = Buffer(secs, rate);
            var rng = new Rng(seed);
            var hp = new Svf(rate); hp.Set(2500f, 0.7f);
            float env = 0f, sign = 1f;
            for (int i = 0; i < b.Length; i++)
            {
                float u = i / (float)b.Length, d = shape(u);
                if (rng.Value < perSecond * d / rate) { env = 0.4f + 0.6f * rng.Value; sign = rng.Value < 0.5f ? -1f : 1f; }
                env *= 0.86f;
                b[i] = (hp.High(rng.Bipolar, 0.7f) * hiss * d + sign * env * rng.Value) * gain;
            }
            return b;
        }

        /// Add `add` into `into` at `at` seconds, scaled.
        public static void Add(float[] into, float[] add, float at, float gain, int rate)
        {
            int s = (int)(at * rate);
            for (int i = 0; i < add.Length && s + i < into.Length; i++) if (s + i >= 0) into[s + i] += add[i] * gain;
        }

        /// Layers: each (buffer, at seconds, gain) summed into one buffer long enough for all.
        public static float[] Layer(int rate, params (float[] b, float at, float gain)[] layers)
        {
            int n = 1;
            foreach (var l in layers) n = Math.Max(n, (int)(l.at * rate) + l.b.Length);
            var o = new float[n];
            foreach (var l in layers) Add(o, l.b, l.at, l.gain, rate);
            return o;
        }

        public static float[] Concat(params float[][] parts)
        {
            int n = 0; foreach (var p in parts) n += p.Length;
            var o = new float[n]; int at = 0;
            foreach (var p in parts) { Array.Copy(p, 0, o, at, p.Length); at += p.Length; }
            return o;
        }

        /// tanh drive (relative to the peak), for grit.
        public static float[] Drive(float[] b, float drive)
        {
            Master.Saturate(b, drive);
            return b;
        }

        /// A mono buffer through a short plate (Speech.Plate), with room added for the tail.
        public static float[] Room(float[] b, int rate, float seconds, float wet)
        {
            var o = new float[b.Length + (int)(seconds * rate)];
            Array.Copy(b, o, b.Length);
            Speech.Plate(o, rate, seconds, wet);
            return o;
        }

        /// Finish a cue: DC out (15 Hz high-pass), trimmed at -50 dB, levelled to `rmsDb`
        /// (or to `peak` if NaN) under `ceiling`, 1.5 ms in and 30 ms out (Homeward's cue
        /// chain).
        public static float[] Finish(float[] b, int rate, float rmsDb = float.NaN, float peak = 0.9f, float ceiling = 0.89f)
        {
            b = (float[])b.Clone();
            Master.RemoveDc(b, 1, rate, false);
            b = Speech.Trim(b, rate, -50f);
            var o = new MasterOptions { TargetLufs = float.NaN, TargetRmsDb = rmsDb, PeakLevel = peak, Ceiling = ceiling };
            Master.Level(b, 1, rate, o, false);
            Master.FadeHead(b, 1, (int)(0.0015f * rate));
            Master.FadeTail(b, 1, (int)(0.03f * rate));
            return b;
        }

        /// A string's hash that is the same in every process (string.GetHashCode is not:
        /// .NET randomises it per run, which would make every render different).
        public static int StableHash(string s)
        {
            uint h = 2166136261u;
            foreach (char c in s) { h ^= c; h *= 16777619u; }
            return (int)(h & 0x7FFFFFFF);
        }

        /// pickle-park's variants: take 0 is the reference; any other nudges pitch by up to
        /// ±8% and length by up to ±10%, seeded.
        public static (float bend, float len) Variant(int cueSeed, int variant)
        {
            if (variant == 0) return (1f, 1f);
            var rng = new Rng(cueSeed * 7919 + variant * 104729);
            return (1f + (rng.Value - 0.5f) * 0.16f, 1f + (rng.Value - 0.5f) * 0.20f);
        }
    }
}

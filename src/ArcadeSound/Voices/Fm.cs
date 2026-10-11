// Four-operator FM, the way a Yamaha YM2151 (OPM) does it: the CPS-1's music chip.
//
// ── THE CHIP, AND WHAT IS KEPT OF IT ─────────────────────────────────────────────────
//
// The YM2151 has eight channels of four sine operators. Each operator has a frequency
// multiple (MUL, 0.5..15, plus the inharmonic DT2 ratios ~1.41/1.57/1.73), a fine detune
// (DT1), a total level, and a four-stage envelope: attack rate, first decay down to a
// sustain level, a second decay while the key is held, release. Operators are wired by one
// of eight ALGORITHMS, and operator 1 can modulate itself (FEEDBACK, which turns its sine
// into something between a saw and noise). An LFO adds vibrato (PMS) and tremolo (AMS).
// Channel 8's last operator can be noise.
//
// All of that is here, in musician's units rather than register values: seconds instead
// of rates, a modulation index in radians instead of TL attenuation steps, cents instead of
// DT1 codes. What is not kept: the chip's 10-bit log-sine table and its quantised rates
// (the grit those add is the job of Master's DAC bits and the OKI stage, not this).
//
// ── ALGORITHMS (ops numbered 0..3; 0 has the feedback) ───────────────────────────────
//
//   0  0→1→2→3            one stack: the brightest, harshest (basses, leads, hits)
//   1  (0+1)→2→3
//   2  (0 + 1→2)→3
//   3  (0→1 + 2)→3
//   4  0→1, 2→3           two 2-op pairs: THE brass/strings/e-piano algorithm
//   5  0→1, 0→2, 0→3      one modulator, three carriers (organ-ish, choirs)
//   6  0→1, 2, 3          a pair plus two sines
//   7  0, 1, 2, 3         four sines: additive organ
//
// A patch is data (FmPatch) and the library (FmPatches) is a starting point: copy one,
// change it, give it a new name. Renders are cached per (patch, length, pitch, velocity),
// so a 16th-note bass line costs one note per distinct pitch.

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace ArcadeSound
{
    public sealed class FmOp
    {
        /// Frequency multiple of the note (YM2151 MUL; 0.5, 1..15, or DT2's 1.41 / 1.57 / 1.73).
        public float Ratio = 1f;
        /// Fine detune in cents (DT1).
        public float Detune = 0f;
        /// A fixed frequency in Hz instead of a multiple (for drums and noise; 0 = follow the note).
        public float Fixed = 0f;
        /// Carrier: output amplitude. Modulator: peak phase deviation in radians (the index).
        public float Level = 1f;
        /// Seconds to full (AR).
        public float Attack = 0.002f;
        /// Seconds to fall to Sustain (D1R).
        public float Decay = 0.3f;
        /// Level held after the first decay, 0..1 (D1L).
        public float Sustain = 1f;
        /// dB per second the sustain falls while the key is held (D2R).
        public float Decay2 = 0f;
        /// Seconds to fall 60 dB after key-off (RR).
        public float Release = 0.12f;
        /// 0..1: higher notes run every stage faster (KS). 1 = twice as fast an octave up.
        public float KeyScale = 0f;
        /// dB per octave above middle C the level drops (keeps a bright modulator from
        /// screaming at the top of the range).
        public float LevelScale = 0f;
        /// 0..1: how far velocity moves this op's level (a modulator's index = brightness).
        public float Velocity = 0.5f;
        /// Noise instead of a sine (the YM2151's noise generator, on any op here).
        public bool Noise;

        public FmOp Clone() => (FmOp)MemberwiseClone();
    }

    public sealed class FmPatch
    {
        public string Name = "patch";
        public int Algorithm = 4;
        /// Operator 0's self-modulation, radians (0 off; ~1 saw-like; >1.5 noisy).
        public float Feedback = 0f;
        public FmOp[] Ops = { new FmOp(), new FmOp(), new FmOp(), new FmOp() };
        /// Overall level, so the library sits within a few dB of itself at A4.
        public float Gain = 1f;
        /// Vibrato (PMS): depth in cents, rate, and how long into a note before it arrives.
        public float VibratoCents = 0f, VibratoHz = 5.5f, VibratoDelay = 0.2f;
        /// Tremolo (AMS): depth 0..1, rate.
        public float Tremolo = 0f, TremoloHz = 4f;
        /// A pitch offset at note-on, semitones, settling to 0 over PitchTime (a brass scoop
        /// when negative, a drum's drop when positive).
        public float PitchStart = 0f, PitchTime = 0.04f;
        /// Notes shorter than this are held this long (a stab still speaks).
        public float MinLength = 0.02f;

        public FmPatch Clone()
        {
            var p = (FmPatch)MemberwiseClone();
            p.Ops = new FmOp[4];
            for (int i = 0; i < 4; i++) p.Ops[i] = Ops[i].Clone();
            return p;
        }

        /// A copy with changes: FmPatches.Brass.With(p => p.Feedback = 0.9f).
        public FmPatch With(Action<FmPatch> change, string name = null)
        {
            var p = Clone();
            change(p);
            if (name != null) p.Name = name;
            return p;
        }
    }

    public static class Fm
    {
        private static readonly int[][][] Mods =
        {
            new[] { new int[0], new[] { 0 }, new[] { 1 }, new[] { 2 } },
            new[] { new int[0], new int[0], new[] { 0, 1 }, new[] { 2 } },
            new[] { new int[0], new int[0], new[] { 1 }, new[] { 0, 2 } },
            new[] { new int[0], new[] { 0 }, new int[0], new[] { 1, 2 } },
            new[] { new int[0], new[] { 0 }, new int[0], new[] { 2 } },
            new[] { new int[0], new[] { 0 }, new[] { 0 }, new[] { 0 } },
            new[] { new int[0], new[] { 0 }, new int[0], new int[0] },
            new[] { new int[0], new int[0], new int[0], new int[0] },
        };

        private static readonly bool[][] Carrier =
        {
            new[] { false, false, false, true }, new[] { false, false, false, true },
            new[] { false, false, false, true }, new[] { false, false, false, true },
            new[] { false, true, false, true }, new[] { false, true, true, true },
            new[] { false, true, true, true }, new[] { true, true, true, true },
        };

        public static bool IsCarrier(FmPatch p, int op) => Carrier[p.Algorithm][op];

        /// One note into a mix.
        public static void Note(Mix m, FmPatch p, float at, float dur, float midi, float vel, float gain, float pan,
                                float send, Bus bus = Bus.Main, float echo = 0f)
        {
            var buf = Cached(p, dur, midi, vel, m.Rate);
            int start = (int)(at * m.Rate);
            for (int i = 0; i < buf.Length; i++) m.Add(bus, start + i, buf[i] * gain, pan, send, echo);
        }

        private static readonly ConditionalWeakTable<FmPatch, ConcurrentDictionary<(int, int, int, int), float[]>> Cache = new();

        /// One note, mono: its gate is `dur` seconds, and it rings on through the release.
        /// A fresh copy, the caller's to change.
        public static float[] Render(FmPatch p, float dur, float midi, float vel, int rate)
            => (float[])Cached(p, dur, midi, vel, rate).Clone();

        /// The cached render itself: shared, so never write to it.
        private static float[] Cached(FmPatch p, float dur, float midi, float vel, int rate)
        {
            var c = Cache.GetValue(p, _ => new ConcurrentDictionary<(int, int, int, int), float[]>());
            // Exact keys (the floats' bits), never rounded: two notes that rounded to one key
            // would get whichever rendered first, and with songs rendering in parallel that is
            // the scheduler's choice: the render would differ run to run.
            var key = (BitConverter.SingleToInt32Bits(dur), BitConverter.SingleToInt32Bits(midi), BitConverter.SingleToInt32Bits(vel), rate);
            return c.GetOrAdd(key, _ => RenderNow(p, dur, midi, vel, rate));
        }

        private static float[] RenderNow(FmPatch p, float dur, float midi, float vel, int rate)
        {
            dur = MathF.Max(dur, p.MinLength);
            int alg = Math.Clamp(p.Algorithm, 0, 7);
            float baseHz = Dsp.Hz(midi);
            float oct = (midi - 60f) / 12f;
            float tail = 0f;
            var ops = p.Ops;
            var freq = new float[4]; var lvl = new float[4]; var ks = new float[4];
            for (int j = 0; j < 4; j++)
            {
                var o = ops[j];
                freq[j] = o.Fixed > 0f ? o.Fixed : baseHz * o.Ratio * MathF.Pow(2f, o.Detune / 1200f);
                ks[j] = MathF.Pow(2f, -o.KeyScale * oct);
                lvl[j] = o.Level * (1f - o.Velocity + o.Velocity * vel) * Dsp.Db(-o.LevelScale * MathF.Max(0f, oct));
                if (Carrier[alg][j]) tail = MathF.Max(tail, o.Release * ks[j]);
            }
            int len = (int)((dur + tail) * rate) + 1;
            var buf = new float[len];
            var ph = new float[4]; var outv = new float[4];
            float fb1 = 0f, fb2 = 0f;
            float vibDepth = MathF.Pow(2f, p.VibratoCents / 1200f) - 1f;
            uint seed = (uint)(midi * 977f) ^ 0x9E3779B9u;
            var mods = Mods[alg]; var car = Carrier[alg];
            // Envelope values at key-off, for the release to start from.
            var atOff = new float[4];
            for (int j = 0; j < 4; j++) atOff[j] = Held(ops[j], dur, ks[j]);

            for (int i = 0; i < len; i++)
            {
                float t = i / (float)rate;
                float pm = 1f;
                if (p.VibratoCents > 0f) pm += vibDepth * MathF.Sin(Dsp.TwoPi * p.VibratoHz * t) * Dsp.Ramp(t, p.VibratoDelay, 0.15f);
                if (p.PitchStart != 0f) pm *= MathF.Pow(2f, p.PitchStart * MathF.Exp(-t / MathF.Max(1e-4f, p.PitchTime)) / 12f);
                float s = 0f;
                for (int j = 0; j < 4; j++)
                {
                    var o = ops[j];
                    float env = t < dur ? Held(o, t, ks[j]) : atOff[j] * MathF.Exp(-(t - dur) * 6.9f / MathF.Max(1e-4f, o.Release * ks[j]));
                    float v;
                    if (o.Noise)
                    {
                        seed = seed * 1664525u + 1013904223u;
                        v = ((seed >> 8) & 0xFFFF) / 32768f - 1f;
                    }
                    else
                    {
                        float mod = 0f;
                        foreach (int k in mods[j]) mod += outv[k];
                        if (j == 0 && p.Feedback > 0f) mod += p.Feedback * 0.5f * (fb1 + fb2);
                        float f = o.Fixed > 0f ? freq[j] : freq[j] * pm;
                        ph[j] += f / rate;
                        if (ph[j] >= 1f) ph[j] -= MathF.Floor(ph[j]);
                        v = MathF.Sin(Dsp.TwoPi * ph[j] + mod);
                    }
                    outv[j] = v * env * lvl[j];
                    if (j == 0) { fb2 = fb1; fb1 = v * env; }
                    if (car[j]) s += outv[j];
                }
                if (p.Tremolo > 0f) s *= 1f - p.Tremolo * (0.5f + 0.5f * MathF.Sin(Dsp.TwoPi * p.TremoloHz * t));
                buf[i] = s * p.Gain;
            }
            return buf;
        }

        /// An operator's envelope while the key is held.
        private static float Held(FmOp o, float t, float ks)
        {
            float a = MathF.Max(1e-4f, o.Attack * ks);
            if (t < a)
            {
                float x = t / a;
                return (1f - MathF.Exp(-4f * x)) / (1f - MathF.Exp(-4f));
            }
            float u = t - a;
            float e = o.Sustain + (1f - o.Sustain) * MathF.Exp(-u * 4.6f / MathF.Max(1e-4f, o.Decay * ks));
            if (o.Decay2 > 0f) e *= MathF.Exp(-u * o.Decay2 * 0.1151f / ks);
            return e;
        }
    }
}

// Drum kits, as lanes a Track's beat grid can name.
//
//   DrumKit.Cps    a CPS-1 kit: each drum synthesised once (FM and noise), then put through
//                  the OKI ADPCM sampler (Oki.cs) the way Capcom's drum samples were, and
//                  cached. A deep sampled kick, a cracking snare with a long noise tail,
//                  crunchy hats, a washy crash, toms, a timpani tuned to the chord, claps.
//   DrumKit.Band   pickle-park's kit (Kit.cs) under the same lane names, clean.
//
// A lane is a delegate, so a game can add its own: kit.Lanes["gong"] = (m, at, vel, c) => …
//
// Lane names (both kits):  k kick · s snare · h closed hat · o open hat · c crash · r ride
//                          t1 t2 t3 toms high→low · tp timpani (on the chord root) · cl clap
//                          cb cowbell · tb tambourine · sh shaker · rs riser (one bar long)
//                          sr snare roll (a 32nd pair) · oh orchestra hit (the chord)

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace ArcadeSound
{
    public struct DrumContext
    {
        public float Gain, Pan, Send, StepSeconds;
        public int RootMidi;          // the chord's root near C3, for pitched lanes
        public int[] Chord;           // the chord's MIDI notes, for the orchestra hit
        public Bus Bus;
    }

    public delegate void DrumLane(Mix m, float at, float vel, DrumContext c);

    public sealed class DrumKit
    {
        public string Name;
        public Dictionary<string, DrumLane> Lanes = new Dictionary<string, DrumLane>();

        public DrumKit Clone(string name)
        {
            var k = new DrumKit { Name = name };
            foreach (var kv in Lanes) k.Lanes[kv.Key] = kv.Value;
            return k;
        }

        // ── THE CPS-1 KIT ─────────────────────────────────────────────────────────────

        public static DrumKit Cps => _cps ??= MakeCps();
        private static DrumKit _cps;

        private static DrumKit MakeCps()
        {
            var k = new DrumKit { Name = "cps" };
            DrumLane Sample(Func<int, float[]> make, float gain, float pan, float send) => (m, at, vel, c) =>
                m.Place(CpsDrums.Get(make, m.Rate), at, vel * gain * c.Gain, pan + c.Pan, send * c.Send, c.Bus);
            k.Lanes["k"] = (m, at, vel, c) =>
            {
                m.Place(CpsDrums.Get(CpsDrums.Kick, m.Rate), at, vel * 1.0f * c.Gain, c.Pan, 0.03f * c.Send, c.Bus);
                int s0 = (int)(at * m.Rate);
                for (int i = 0; i < (int)(0.3f * m.Rate); i += 8) m.MarkDuck(s0 + i, MathF.Exp(-i / (float)m.Rate * 7f));
            };
            k.Lanes["s"] = Sample(CpsDrums.Snare, 0.75f, 0.06f, 0.5f);
            k.Lanes["h"] = Sample(CpsDrums.Hat, 0.22f, 0.3f, 0.1f);
            k.Lanes["o"] = Sample(CpsDrums.OpenHat, 0.24f, 0.3f, 0.15f);
            k.Lanes["c"] = Sample(CpsDrums.Crash, 0.42f, -0.25f, 0.35f);
            k.Lanes["r"] = Sample(CpsDrums.Ride, 0.22f, -0.35f, 0.15f);
            k.Lanes["t1"] = Sample(r => CpsDrums.Tom(r, 196f), 0.62f, 0.35f, 0.35f);
            k.Lanes["t2"] = Sample(r => CpsDrums.Tom(r, 147f), 0.66f, 0f, 0.35f);
            k.Lanes["t3"] = Sample(r => CpsDrums.Tom(r, 104f), 0.7f, -0.35f, 0.35f);
            k.Lanes["cl"] = Sample(CpsDrums.Clap, 0.55f, -0.1f, 0.5f);
            k.Lanes["sr"] = (m, at, vel, c) =>
            {
                var b = CpsDrums.Get(CpsDrums.Snare, m.Rate);
                m.Place(b, at, vel * 0.5f * c.Gain, 0.06f + c.Pan, 0.5f * c.Send, c.Bus);
                m.Place(b, at + c.StepSeconds * 0.5f, vel * 0.42f * c.Gain, 0.06f + c.Pan, 0.5f * c.Send, c.Bus);
            };
            k.Lanes["tp"] = (m, at, vel, c) =>
            {
                int midi = c.RootMidi;
                while (midi > 50) midi -= 12;
                while (midi < 38) midi += 12;
                var b = CpsDrums.Get(r => CpsDrums.Timpani(r, midi), m.Rate, "tp" + midi);
                m.Place(b, at, vel * 0.85f * c.Gain, -0.2f + c.Pan, 0.4f * c.Send, c.Bus);
            };
            k.Lanes["oh"] = (m, at, vel, c) =>
            {
                if (c.Chord == null || c.Chord.Length == 0) return;
                string key = "oh" + string.Join(",", c.Chord);
                var b = CpsDrums.Get(r => CpsDrums.OrchHit(r, c.Chord), m.Rate, key);
                m.Place(b, at, vel * 0.7f * c.Gain, c.Pan, 0.5f * c.Send, c.Bus);
            };
            k.Lanes["cb"] = (m, at, vel, c) => ArcadeSound.Band.Cowbell(m, at, 0.05f * vel * c.Gain * 4f);
            k.Lanes["tb"] = (m, at, vel, c) => ArcadeSound.Band.Tambourine(m, at, 0.05f * vel * c.Gain * 4f);
            k.Lanes["sh"] = (m, at, vel, c) => ArcadeSound.Band.Shaker(m, at, 0.04f * vel * c.Gain * 4f);
            k.Lanes["rs"] = (m, at, vel, c) => ArcadeSound.Band.Riser(m, at, c.StepSeconds * 16f, 0.12f * vel * c.Gain * 4f);
            return k;
        }

        // ── PICKLE-PARK'S KIT UNDER THE SAME NAMES ────────────────────────────────────

        public static DrumKit Band => _band ??= MakeBand();
        private static DrumKit _band;

        private static DrumKit MakeBand()
        {
            var k = new DrumKit { Name = "band" };
            float G(float vel, DrumContext c) => vel * c.Gain;
            k.Lanes["k"] = (m, at, vel, c) => ArcadeSound.Band.Kick(m, at, 0.32f * G(vel, c));
            k.Lanes["s"] = (m, at, vel, c) => ArcadeSound.Band.Snare(m, at, 0.18f * G(vel, c));
            k.Lanes["h"] = (m, at, vel, c) => ArcadeSound.Band.Hat(m, at, 0.06f * G(vel, c), false);
            k.Lanes["o"] = (m, at, vel, c) => ArcadeSound.Band.Hat(m, at, 0.06f * G(vel, c), true);
            k.Lanes["c"] = (m, at, vel, c) => ArcadeSound.Band.Crash(m, at, 0.08f * G(vel, c));
            k.Lanes["r"] = (m, at, vel, c) => ArcadeSound.Band.Ride(m, at, 0.05f * G(vel, c));
            k.Lanes["t1"] = (m, at, vel, c) => ArcadeSound.Band.Tom(m, at, 190f, 0.16f * G(vel, c));
            k.Lanes["t2"] = (m, at, vel, c) => ArcadeSound.Band.Tom(m, at, 145f, 0.16f * G(vel, c));
            k.Lanes["t3"] = (m, at, vel, c) => ArcadeSound.Band.Tom(m, at, 105f, 0.17f * G(vel, c));
            k.Lanes["cl"] = (m, at, vel, c) => ArcadeSound.Band.Clap(m, at, 0.1f * G(vel, c));
            k.Lanes["cb"] = (m, at, vel, c) => ArcadeSound.Band.Cowbell(m, at, 0.05f * G(vel, c));
            k.Lanes["tb"] = (m, at, vel, c) => ArcadeSound.Band.Tambourine(m, at, 0.04f * G(vel, c));
            k.Lanes["sh"] = (m, at, vel, c) => ArcadeSound.Band.Shaker(m, at, 0.03f * G(vel, c));
            k.Lanes["rs"] = (m, at, vel, c) => ArcadeSound.Band.Riser(m, at, c.StepSeconds * 16f, 0.1f * G(vel, c));
            k.Lanes["sr"] = (m, at, vel, c) =>
            {
                ArcadeSound.Band.Snare(m, at, 0.09f * G(vel, c));
                ArcadeSound.Band.Snare(m, at + c.StepSeconds * 0.5f, 0.08f * G(vel, c));
            };
            return k;
        }
    }

    /// The CPS-1 kit's drums, each rendered once per rate and run through the OKI sampler.
    public static class CpsDrums
    {
        private static readonly ConcurrentDictionary<string, float[]> Cache = new ConcurrentDictionary<string, float[]>();

        /// A drum, rendered once per rate and crunched. Shared: read it, never write to it.
        public static float[] Get(Func<int, float[]> make, int rate, string key = null)
        {
            key = (key ?? make.Method.Name) + "@" + rate;
            return Cache.GetOrAdd(key, _ => OkiSampler.Cps1.Crunch(make(rate), rate));
        }

        /// A deep sampled kick: a sine falling from 150 to 46 Hz, a beater click, and a body
        /// long enough to be felt.
        public static float[] Kick(int sr)
        {
            int n = (int)(0.42f * sr);
            var b = new float[n];
            var rng = new Rng(11);
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                ph += (46f + 104f * MathF.Exp(-t * 26f)) / sr;
                float body = MathF.Sin(Dsp.TwoPi * ph) * MathF.Exp(-t * 7.5f);
                float click = rng.Bipolar * MathF.Exp(-t * 400f) * 0.5f + MathF.Sin(Dsp.TwoPi * 1800f * t) * MathF.Exp(-t * 250f) * 0.3f;
                b[i] = MathF.Tanh((body * 1.15f + click) * 1.6f) * 0.85f;
            }
            return b;
        }

        /// The SF2-era snare: a crack (two tuned modes) over a long, bright noise tail.
        public static float[] Snare(int sr)
        {
            int n = (int)(0.32f * sr);
            var b = new float[n];
            var rng = new Rng(23);
            var bp = new Svf(sr); bp.Set(3200f, 0.6f);
            var hp = new Svf(sr); hp.Set(900f, 0.7f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                float tone = (MathF.Sin(Dsp.TwoPi * 190f * t) + 0.6f * MathF.Sin(Dsp.TwoPi * 330f * t)) * MathF.Exp(-t * 30f);
                float w = rng.Bipolar;
                float noise = (bp.Band(w) * 1.4f + hp.High(w, 0.7f) * 0.5f) * MathF.Exp(-t * 11f);
                b[i] = MathF.Tanh((tone * 0.7f + noise * 1.1f) * 1.4f);
            }
            return b;
        }

        public static float[] Hat(int sr) => Metal(sr, 0.06f, 55f, 31);
        public static float[] OpenHat(int sr) => Metal(sr, 0.32f, 9f, 37);
        public static float[] Ride(int sr) => Metal(sr, 0.7f, 5f, 41, 0.6f);

        /// Hats: square partials at inharmonic ratios (the 808's six) plus noise, high-passed.
        private static float[] Metal(int sr, float secs, float decay, int seed, float bell = 0.25f)
        {
            int n = (int)(secs * sr);
            var b = new float[n];
            var rng = new Rng(seed);
            float[] f = { 205.3f, 304.4f, 369.6f, 522.7f, 540f, 800f };
            var hp = new Svf(sr); hp.Set(6500f, 0.7f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr, sq = 0f;
                foreach (float x in f) sq += MathF.Sin(Dsp.TwoPi * x * 2f * t) > 0f ? 1f : -1f;
                float v = sq / 6f * bell + rng.Bipolar * (1f - bell);
                b[i] = hp.High(v, 0.7f) * MathF.Exp(-t * decay) * MathF.Min(1f, t / 0.0005f) * 1.6f;
            }
            return b;
        }

        /// A crash: noise and metal washing out over a second and a half.
        public static float[] Crash(int sr)
        {
            int n = (int)(1.8f * sr);
            var b = new float[n];
            var rng = new Rng(53);
            var hp = new Svf(sr); hp.Set(3000f, 0.6f);
            float[] f = { 432f, 587f, 791f, 1103f, 1421f, 1877f };
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr, s = 0f;
                for (int k = 0; k < f.Length; k++) s += MathF.Sin(Dsp.TwoPi * f[k] * t + 3f * MathF.Sin(Dsp.TwoPi * f[k] * 1.47f * t));
                float v = hp.High(rng.Bipolar * 0.8f + s / f.Length * 0.4f, 0.7f);
                b[i] = v * MathF.Exp(-t * 2.2f) * MathF.Min(1f, t / 0.002f) * 1.3f;
            }
            return b;
        }

        /// A tom: a sine settling down a fifth, with a skin's noise.
        public static float[] Tom(int sr, float hz)
        {
            int n = (int)(0.4f * sr);
            var b = new float[n];
            var rng = new Rng((int)hz);
            float ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                ph += hz * (0.75f + 0.5f * MathF.Exp(-t * 16f)) / sr;
                b[i] = (MathF.Sin(Dsp.TwoPi * ph) * MathF.Exp(-t * 7f) + rng.Bipolar * MathF.Exp(-t * 60f) * 0.25f) * 0.95f;
            }
            return b;
        }

        /// A clap: three hands a few ms apart and the room after them.
        public static float[] Clap(int sr)
        {
            int n = (int)(0.25f * sr);
            var b = new float[n];
            var rng = new Rng(61);
            var bp = new Svf(sr); bp.Set(1400f, 1.1f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                float e = t < 0.033f ? MathF.Exp(-(t % 0.011f) * 380f) : 0.7f * MathF.Exp(-(t - 0.033f) * 18f);
                b[i] = bp.Band(rng.Bipolar) * 2.6f * e;
            }
            return b;
        }

        /// A timpani on `midi`: the FM patch, struck.
        public static float[] Timpani(int sr, int midi) => Fm.Render(FmPatches.Timpani, 0.5f, midi, 0.9f, sr);

        /// The orchestra hit, on a chord: FM stacked over three octaves, with a burst of noise.
        public static float[] OrchHit(int sr, int[] chord)
        {
            float[] sum = null;
            foreach (int x in chord)
                foreach (int o in new[] { -12, 0, 12 })
                {
                    var b = Fm.Render(FmPatches.OrchHit, 0.18f, x + o, 1f, sr);
                    if (sum == null) sum = new float[b.Length + sr / 50];
                    for (int i = 0; i < b.Length && i < sum.Length; i++) sum[i] += b[i] * (o == 0 ? 1f : 0.7f);
                }
            var rng = new Rng(71);
            for (int i = 0; i < Math.Min(sum.Length, sr / 10); i++) sum[i] += rng.Bipolar * MathF.Exp(-i / (float)sr * 40f) * 0.3f;
            float pk = Analysis.Peak(sum);
            for (int i = 0; i < sum.Length; i++) sum[i] /= pk;
            return sum;
        }
    }
}

// Physical-ish voices from Homeward (Cowming Home's Instruments.cs), ported to float and
// to the Mix: a Karplus–Strong pluck tuned exactly by an allpass, and a legato whistle
// that glides between touching notes. Neither is in pickle-park's band; both are better
// at what they do than anything an oscillator and a filter manage.

using System;
using System.Collections.Generic;

namespace ArcadeSound
{
    public struct Hit
    {
        public float At, Dur, Midi, Vel;
        public Hit(float at, float dur, float midi, float vel) { At = at; Dur = dur; Midi = midi; Vel = vel; }
    }

    public static class Physical
    {
        /// Karplus–Strong. A noise burst (low-passed by `bright`: how hard the pick) circulates
        /// in a delay one period long, losing its top each time round (`stretch`, 0..0.5),
        /// with an allpass making up the fraction of a sample so the pitch is exact.
        ///   t60     how long the open string rings (s)
        ///   relT60  how fast it is damped once released (s)
        public static void Pluck(Mix m, float at, float midi, float dur, float amp, float pan, float send,
                                 float t60 = 1.6f, float stretch = 0.3f, float bright = 0.6f, float relT60 = 0.12f,
                                 int seed = 1, Bus bus = Bus.Main, float echo = 0f)
        {
            int sr = m.Rate;
            float freq = Dsp.Hz(midi);
            float period = sr / freq;
            int N = Math.Max(2, (int)MathF.Floor(period - stretch - 0.1f));
            float d = period - stretch - N;
            float apc = (1f - d) / (1f + d);
            var buf = new float[N];
            var rng = new Rng(seed);
            float lp = 0f, mean = 0f;
            for (int i = 0; i < N; i++) { lp += bright * (rng.Bipolar - lp); buf[i] = lp; mean += lp; }
            mean /= N;
            float ss = 0f;
            for (int i = 0; i < N; i++) { buf[i] -= mean; ss += buf[i] * buf[i]; }
            float norm = ss > 0f ? 1f / MathF.Sqrt(ss / N) : 0f;
            for (int i = 0; i < N; i++) buf[i] *= norm * 0.5f;

            float g = DecayPerSample(t60, sr), gr = DecayPerSample(relT60, sr);
            int off = (int)(dur * sr);
            int len = (int)MathF.Min(off + relT60 * sr, t60 * sr);
            int fade = Math.Min(len / 2, (int)(0.01f * sr)), att = (int)(0.0015f * sr);
            int start = (int)(at * sr);
            int idx = 0;
            float prev = 0f, apIn = 0f, apOut = 0f, loss = g, a0 = 1f - stretch, a1 = stretch;
            for (int n = 0; n < len; n++)
            {
                if (n == off) loss = gr;
                float x = buf[idx];
                float f = (a0 * x + a1 * prev) * loss;
                prev = x;
                float ap = apc * f + apIn - apc * apOut;
                apIn = f; apOut = ap;
                buf[idx] = ap;
                if (++idx >= N) idx = 0;
                float s = x;
                if (n < att) s *= n / (float)att;
                int left = len - n;
                if (left < fade) s *= left / (float)fade;
                m.Add(bus, start + n, s * amp, pan, send, echo);
            }
        }

        /// A legato whistle (or a bird, or a fife): notes less than 30 ms apart are one
        /// phrase, gliding between pitches in 10 ms; each new note is re-tongued (a dip and
        /// a breath of noise), and vibrato arrives only once a note is held.
        public static void Whistle(Mix m, List<Hit> hits, float amp, float pan, float send, float vibCents = 30f,
                                   int seed = 1, float breath = 0.03f, float attack = 0.025f, float release = 0.07f,
                                   float tongueDepth = 0.35f, float glideMs = 10f, Bus bus = Bus.Main, float echo = 0f)
        {
            if (hits.Count == 0) return;
            hits.Sort((a, b) => a.At.CompareTo(b.At));
            var rng = new Rng(seed);
            int i = 0;
            while (i < hits.Count)
            {
                int j = i;
                while (j + 1 < hits.Count && hits[j + 1].At - (hits[j].At + hits[j].Dur) < 0.03f) j++;
                Phrase(m, hits, i, j, amp, pan, send, vibCents, rng, breath, attack, release, tongueDepth, glideMs, bus, echo);
                i = j + 1;
            }
        }

        private static void Phrase(Mix m, List<Hit> hits, int first, int last, float amp, float pan, float send, float vibCents,
                                   Rng rng, float breathAmt, float attack, float release, float tongueDepth, float glideMs,
                                   Bus bus, float echo)
        {
            int sr = m.Rate;
            float t0 = hits[first].At, tEnd = hits[last].At + hits[last].Dur;
            int len = (int)((tEnd - t0 + release) * sr);
            int start = (int)(t0 * sr);
            float freq = Dsp.Hz(hits[first].Midi);
            float glide = 1f - MathF.Exp(-1f / (glideMs * 0.001f * sr));
            float phase = 0f, vibPhase = rng.Value;
            var br = new Svf(sr); br.Set(2600f, 1.2f);
            int cur = first;
            float relStart = tEnd - t0;
            for (int n = 0; n < len; n++)
            {
                float ts = n / (float)sr;
                while (cur < last && t0 + ts >= hits[cur + 1].At) cur++;
                var h = hits[cur];
                float tn = t0 + ts - h.At;
                freq += (Dsp.Hz(h.Midi) - freq) * glide;
                float vib = vibCents * Smooth((tn - 0.16f) / 0.25f);
                float f = freq * (1f + vib * 0.000578f * MathF.Sin(Dsp.TwoPi * vibPhase));
                vibPhase += 5.3f / sr;
                phase += f / sr;
                if (phase > 1f) phase -= MathF.Floor(phase);
                float s = MathF.Sin(Dsp.TwoPi * phase) + 0.05f * MathF.Sin(2f * Dsp.TwoPi * phase) + 0.015f * MathF.Sin(3f * Dsp.TwoPi * phase);
                s += br.Band(rng.Bipolar) * breathAmt;
                float e = ts < attack ? Smooth(ts / attack) : 1f;
                if (ts > relStart) e *= MathF.Max(0f, 1f - (ts - relStart) / release);
                float tongue = cur > first ? 1f - tongueDepth * MathF.Max(0f, 1f - tn / 0.035f) : 1f;
                if (cur > first && tn < 0.018f) s += rng.Bipolar * 0.05f * (1f - tn / 0.018f);
                m.Add(bus, start + n, s * e * tongue * h.Vel * amp, pan, send, echo);
            }
        }

        public static float DecayPerSample(float t60, int sr) => MathF.Pow(0.001f, 1f / MathF.Max(1f, t60 * sr));

        public static float Smooth(float x)
        {
            x = MathF.Max(0f, MathF.Min(1f, x));
            return x * x * (3f - 2f * x);
        }
    }
}

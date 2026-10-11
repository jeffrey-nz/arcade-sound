// Finishing a mix: the room, the echo, the crunch bus, and the level.
//
// Two finishes:
//
//   Master.Classic(m, level, loop)   pickle-park's exactly: pads ducked under the kick, a
//                                    small Freeverb room, tanh drive 1.5, DC removed, peak
//                                    normalised to `level`, and a one-shot's last quarter
//                                    second faded. Kept bit-for-bit for games that ship it.
//
//   Master.Finish(m, options)        the superset: the same room and duck, plus the echo
//                                    bus, the OKI crunch bus, an output low-pass and DAC
//                                    bit depth (the CPS-1's colour), and LOUDNESS levelling
//                                    — integrated LUFS (BS.1770) or RMS dB — under a
//                                    ceiling held by Homeward's look-ahead limiter, which
//                                    wraps around a loop so the seam is never limited
//                                    differently on its two sides.
//
// Every stateful stage runs through Mix.Stream, so in a loop the body is processed as it
// sounds the second time round (its end's tails rung into its start), and an intro is
// processed once, as heard.

using System;

namespace ArcadeSound
{
    public sealed class MasterOptions
    {
        /// Room: how much of the reverb send comes back, and how long it rings.
        public float ReverbWet = 0.20f, ReverbFeedback = 0.80f, ReverbDamp = 0.25f;
        /// The pads dip under the kick by this much.
        public float DuckDepth = 0.45f;
        /// Echo: delay in seconds (set it from the tempo), feedback, and return level.
        public float EchoSeconds = 0.3f, EchoFeedback = 0.35f, EchoWet = 0.5f;
        /// The crunch bus's sampler (null leaves it clean).
        public OkiSampler Crunch = new OkiSampler();
        /// Soft saturation before levelling (0 = none). Classic uses 1.5.
        public float Drive = 1.2f;
        /// Output low-pass in Hz (0 = none): an arcade board's analogue filter.
        public float LowPassHz = 0f;
        /// DAC bit depth (0 = float). The YM3012 is a 10-bit floating DAC; 12 is a gentle grain.
        public int DacBits = 0;
        /// Levelling: integrated loudness target in LUFS, or (if NaN) RMS dBFS, or (if both
        /// NaN) the peak normalised to `PeakLevel`.
        public float TargetLufs = -14f, TargetRmsDb = float.NaN, PeakLevel = 0.9f;
        /// The ceiling the limiter holds after levelling.
        public float Ceiling = 0.89f;
        /// A one-shot's tail fade, seconds.
        public float TailFade = 0.25f;
    }

    public static class Master
    {
        // ── PICKLE-PARK'S FINISH, UNCHANGED ────────────────────────────────────────────

        public static float[] Classic(Mix m, float level, bool loop)
        {
            int n = m.N;
            for (int i = 0; i < n; i++)
            {
                float d = 1f - 0.45f * MathF.Min(1f, m.Duck[i]);
                m.L[i] += m.PadL[i] * d; m.R[i] += m.PadR[i] * d;
            }
            Reverb(m, loop, 0.80f, 0.25f, 0.20f);
            float peak = 1e-6f;
            for (int i = 0; i < n; i++) peak = MathF.Max(peak, MathF.Max(MathF.Abs(m.L[i]), MathF.Abs(m.R[i])));
            const float Drive = 1.5f;
            float norm = MathF.Tanh(Drive);
            var outBuf = new float[n * 2];
            float mean = 0f;
            for (int i = 0; i < n; i++)
            {
                float l = MathF.Tanh(m.L[i] / peak * Drive) / norm, r = MathF.Tanh(m.R[i] / peak * Drive) / norm;
                outBuf[i * 2] = l; outBuf[i * 2 + 1] = r;
                mean += l + r;
            }
            mean /= n * 2;
            float pk = 1e-6f;
            for (int i = 0; i < outBuf.Length; i++) { outBuf[i] -= mean; pk = MathF.Max(pk, MathF.Abs(outBuf[i])); }
            float k = level / pk;
            for (int i = 0; i < outBuf.Length; i++) outBuf[i] *= k;
            if (!loop) FadeTail(outBuf, 2, (int)(0.25f * m.Rate));
            return outBuf;
        }

        // ── THE SUPERSET ───────────────────────────────────────────────────────────────

        /// Finish a mix into interleaved stereo.
        public static float[] Finish(Mix m, MasterOptions o)
        {
            int n = m.N;
            bool loop = m.Loop;
            for (int i = 0; i < n; i++)
            {
                float d = 1f - o.DuckDepth * MathF.Min(1f, m.Duck[i]);
                m.L[i] += m.PadL[i] * d; m.R[i] += m.PadR[i] * d;
            }
            if (m.CrunchL != null)
            {
                if (o.Crunch != null)
                {
                    o.Crunch.Process(m.CrunchL, m.Rate, loop, m.LoopStart);
                    o.Crunch.Process(m.CrunchR, m.Rate, loop, m.LoopStart);
                }
                for (int i = 0; i < n; i++) { m.L[i] += m.CrunchL[i]; m.R[i] += m.CrunchR[i]; }
            }
            if (m.EchoSend != null) Echo(m, o.EchoSeconds, o.EchoFeedback, o.EchoWet);
            Reverb(m, loop, o.ReverbFeedback, o.ReverbDamp, o.ReverbWet);

            var outBuf = new float[n * 2];
            for (int i = 0; i < n; i++) { outBuf[i * 2] = m.L[i]; outBuf[i * 2 + 1] = m.R[i]; }
            if (o.LowPassHz > 0f) LowPass(outBuf, 2, m.Rate, o.LowPassHz, loop, m.LoopStart);
            RemoveDc(outBuf, 2, m.Rate, loop);
            if (o.Drive > 0f) Saturate(outBuf, o.Drive);
            Level(outBuf, 2, m.Rate, o, loop);
            if (o.DacBits > 0) Quantise(outBuf, o.DacBits);
            if (!loop && o.TailFade > 0f) FadeTail(outBuf, 2, (int)(o.TailFade * m.Rate));
            return outBuf;
        }

        /// Level a finished buffer (interleaved, `ch` channels): to loudness, then under the
        /// ceiling. Iterates because limiting lowers loudness (Homeward's Normalise).
        public static void Level(float[] b, int ch, int rate, MasterOptions o, bool loop)
        {
            if (!float.IsNaN(o.TargetLufs) || !float.IsNaN(o.TargetRmsDb))
            {
                for (int it = 0; it < 4; it++)
                {
                    float now = !float.IsNaN(o.TargetLufs) ? Analysis.Lufs(b, ch, rate) : Analysis.RmsDb(b);
                    float want = !float.IsNaN(o.TargetLufs) ? o.TargetLufs : o.TargetRmsDb;
                    if (float.IsNegativeInfinity(now) || float.IsNaN(now)) return;
                    float g = MathF.Min(Dsp.Db(want - now), 40f);
                    for (int i = 0; i < b.Length; i++) b[i] *= g;
                    Limit(b, ch, rate, o.Ceiling, loop);
                    if (MathF.Abs(want - now) < 0.1f) break;
                }
            }
            else if (!float.IsNaN(o.PeakLevel))
            {
                float pk = Analysis.Peak(b);
                if (pk > 1e-9f) for (int i = 0; i < b.Length; i++) b[i] *= o.PeakLevel / pk;
            }
            Limit(b, ch, rate, o.Ceiling, loop);
        }

        // ── STAGES ────────────────────────────────────────────────────────────────────

        /// A small room: four combs and two allpasses per side (Freeverb's shape), slightly
        /// different delays left and right for width, the delays scaled to the rate (at
        /// 24 kHz they are pickle-park's). Loops ring their end into their start.
        public static void Reverb(Mix m, bool loop, float feedback, float damp, float wet)
        {
            float s = m.Rate / 24000f;
            int[] Sc(params int[] d) { var r = new int[d.Length]; for (int i = 0; i < d.Length; i++) r[i] = Math.Max(1, (int)MathF.Round(d[i] * s)); return r; }
            Side(m.Send, m.L, Sc(607, 647, 695, 738), Sc(303, 240), loop, m.LoopStart, feedback, damp, wet);
            Side(m.Send, m.R, Sc(630, 670, 718, 761), Sc(326, 263), loop, m.LoopStart, feedback, damp, wet);
        }

        private static void Side(float[] input, float[] output, int[] combs, int[] aps, bool loop, int loopStart,
                                 float feedback, float damp, float wetGain)
        {
            int n = input.Length;
            var cb = new float[combs.Length][]; var cp = new int[combs.Length]; var lp = new float[combs.Length];
            for (int c = 0; c < combs.Length; c++) cb[c] = new float[combs[c]];
            var ab = new float[aps.Length][]; var ap = new int[aps.Length];
            for (int a = 0; a < aps.Length; a++) ab[a] = new float[aps[a]];
            var wet = new float[n];
            Mix.Stream(n, loop, loopStart, i =>
            {
                float x = input[i] * 0.3f, y = 0f;
                for (int c = 0; c < combs.Length; c++)
                {
                    float o = cb[c][cp[c]];
                    lp[c] = o * (1f - damp) + lp[c] * damp;
                    cb[c][cp[c]] = x + lp[c] * feedback;
                    cp[c] = (cp[c] + 1) % combs[c];
                    y += o;
                }
                for (int a = 0; a < aps.Length; a++)
                {
                    float o = ab[a][ap[a]];
                    ab[a][ap[a]] = y + o * 0.5f;
                    y = o - y;
                    ap[a] = (ap[a] + 1) % aps[a];
                }
                wet[i] = y * wetGain;
            });
            for (int i = 0; i < n; i++) output[i] += wet[i];
        }

        /// A ping-pong echo on the echo send: left first, then right, each repeat quieter.
        /// The sound of a CPS-1 driver spending a spare channel on a delayed copy of the lead.
        public static void Echo(Mix m, float seconds, float feedback, float wetGain)
        {
            int n = m.N, d = Math.Max(1, (int)(seconds * m.Rate));
            var bl = new float[d]; var br = new float[d];
            int p = 0;
            var wl = new float[n]; var wr = new float[n];
            Mix.Stream(n, m.Loop, m.LoopStart, i =>
            {
                float yl = bl[p], yr = br[p];
                bl[p] = m.EchoSend[i] + yr * feedback;
                br[p] = yl;
                p = (p + 1) % d;
                wl[i] = yl * wetGain; wr[i] = yr * wetGain;
            });
            for (int i = 0; i < n; i++) { m.L[i] += wl[i]; m.R[i] += wr[i]; m.Send[i] += (wl[i] + wr[i]) * 0.15f; }
        }

        /// Two-pole low-pass, loop-aware, on an interleaved buffer.
        public static void LowPass(float[] b, int ch, int rate, float hz, bool loop, int loopStart)
        {
            int n = b.Length / ch;
            for (int c = 0; c < ch; c++)
            {
                var f = Biquad.LowPass(hz, 0.7071f, rate);
                var y = new float[n];
                int cc = c;
                Mix.Stream(n, loop, loopStart, i => y[i] = (float)f.Run(b[i * ch + cc]));
                for (int i = 0; i < n; i++) b[i * ch + c] = y[i];
            }
        }

        /// DC: a loop loses its mean (a constant, so the seam is untouched); a one-shot goes
        /// through a 15 Hz high-pass (Homeward's Master.RemoveDc).
        public static void RemoveDc(float[] b, int ch, int rate, bool loop)
        {
            int n = b.Length / ch;
            for (int c = 0; c < ch; c++)
            {
                if (loop)
                {
                    double mean = 0;
                    for (int i = 0; i < n; i++) mean += b[i * ch + c];
                    mean /= Math.Max(1, n);
                    for (int i = 0; i < n; i++) b[i * ch + c] -= (float)mean;
                }
                else
                {
                    var f = Biquad.HighPass(15f, 0.7071f, rate);
                    for (int i = 0; i < n; i++) b[i * ch + c] = (float)f.Run(b[i * ch + c]);
                }
            }
        }

        /// tanh saturation relative to the peak, so it shapes the loud notes, not the level.
        public static void Saturate(float[] b, float drive)
        {
            float pk = Analysis.Peak(b);
            if (pk < 1e-9f) return;
            float norm = MathF.Tanh(drive);
            for (int i = 0; i < b.Length; i++) b[i] = MathF.Tanh(b[i] / pk * drive) / norm * pk;
        }

        public static void Quantise(float[] b, int bits)
        {
            float q = MathF.Pow(2f, bits - 1);
            for (int i = 0; i < b.Length; i++) b[i] = MathF.Round(b[i] * q) / q;
        }

        /// Homeward's limiter, in its provable form: the ideal gain per frame (ceiling over
        /// the frame's peak); the minimum of that over the next 4 ms (look-ahead, so the gain
        /// is already down when the peak arrives); averaged over 4 ms (a ramp, not a step:
        /// every average includes the peak's own window, so it is never above it); then
        /// released over 120 ms. The applied gain is never above the ideal gain, so nothing
        /// passes the ceiling. For a loop every window wraps, so both sides of the seam see
        /// the same gain.
        public static void Limit(float[] b, int ch, int rate, float ceiling, bool loop)
        {
            int n = b.Length / ch;
            if (n == 0) return;
            var g = new float[n];
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                float p = 0f;
                for (int c = 0; c < ch; c++) p = MathF.Max(p, MathF.Abs(b[i * ch + c]));
                g[i] = p > ceiling ? ceiling / p : 1f;
                if (g[i] < 1f) any = true;
            }
            if (!any) return;
            int att = Math.Max(1, (int)(0.004f * rate));
            int W(int k) => loop ? ((k % n) + n) % n : Math.Max(0, Math.Min(n - 1, k));
            // Look-ahead minimum over [i, i+att] with a monotonic deque.
            var h = new float[n];
            var dq = new int[n + att + 1]; int head = 0, tail = 0;
            for (int k = 0; k < n + att; k++)
            {
                float v = g[W(k)];
                while (tail > head && g[W(dq[tail - 1])] >= v) tail--;
                dq[tail++] = k;
                int i = k - att;
                if (i < 0) continue;
                while (dq[head] < i) head++;
                h[i] = g[W(dq[head])];
            }
            // Moving average over [i-att, i].
            var s = new float[n];
            double acc = 0;
            for (int k = -att; k <= 0; k++) acc += h[W(k)];
            for (int i = 0; i < n; i++)
            {
                s[i] = (float)(acc / (att + 1));
                acc += h[W(i + 1)] - h[W(i - att)];
            }
            for (int i = 0; i < n; i++) s[i] = MathF.Min(s[i], h[i]);
            // Release, warmed round the loop once when looping.
            float rel = MathF.Exp(-1f / (0.120f * rate));
            float env = 1f;
            for (int pass = loop ? 0 : 1; pass < 2; pass++)
                for (int i = 0; i < n; i++)
                {
                    env = s[i] < env ? s[i] : s[i] + (env - s[i]) * rel;
                    if (pass == 1) g[i] = env;
                }
            for (int i = 0; i < n; i++)
                for (int c = 0; c < ch; c++)
                {
                    float v = b[i * ch + c] * g[i];
                    b[i * ch + c] = MathF.Max(-ceiling, MathF.Min(ceiling, v));
                }
        }

        /// A one-shot ends in silence: the last `frames` fade (quadratic).
        public static void FadeTail(float[] b, int ch, int frames)
        {
            int n = b.Length / ch;
            int f = Math.Min(n, frames);
            for (int i = 0; i < f; i++)
            {
                float g = i / (float)f; g *= g;
                for (int c = 0; c < ch; c++) b[(n - 1 - i) * ch + c] *= g;
            }
        }

        /// A few milliseconds of fade in (no click on the strike).
        public static void FadeHead(float[] b, int ch, int frames)
        {
            int n = b.Length / ch;
            int f = Math.Min(n, frames);
            for (int i = 0; i < f; i++)
            {
                float g = i / (float)f;
                for (int c = 0; c < ch; c++) b[i * ch + c] *= g;
            }
        }
    }
}

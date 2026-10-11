// Measurements: what a gate can put a number on. See docs/ENGINE.md, "Checks".
//
// Gathered from the four games' checkers (pickle-park Sound.cs, Homeward's render gate,
// Moo Mash's Checks.cs) so a new game gets them all:
//
//   Peak, Rms, RmsDb, Dc          the basics: clipping, silence, a thump on start
//   Lufs                          integrated loudness, BS.1770-4 (K-weighted, gated), so
//                                 tracks can be held to one level by ear rather than by peak
//   SeamStep / TypicalStep        a loop's join against the music's own sample steps
//   SeamJumpDb                    5 ms RMS either side of the join (a level jump, not a click)
//   LongestGap, Lead, Trail       dead air inside, before and after
//   Width, Correlation            stereo sanity; how alike two renders are
//   LowPulse, Brightness          pickle-park's "how driving, how bright"
//   OggFrames                     the last Ogg page's granule: the exact length a player
//                                 will decode (ffmpeg's demuxer can be off by up to 128
//                                 frames on short mono files, Homeward found)

using System;
using System.IO;

namespace ArcadeSound
{
    public static class Analysis
    {
        public static float Peak(float[] b)
        {
            float p = 0f;
            foreach (float v in b) { float a = MathF.Abs(v); if (a > p) p = a; }
            return p;
        }

        public static float Rms(float[] b)
        {
            double s = 0;
            foreach (float v in b) s += v * v;
            return (float)Math.Sqrt(s / Math.Max(1, b.Length));
        }

        public static float RmsDb(float[] b) => Dsp.ToDb(Rms(b));

        public static float Dc(float[] b)
        {
            double s = 0;
            foreach (float v in b) s += v;
            return (float)(s / Math.Max(1, b.Length));
        }

        public static bool Finite(float[] b)
        {
            foreach (float v in b) if (float.IsNaN(v) || float.IsInfinity(v)) return false;
            return true;
        }

        public static float[] Mono(float[] b, int ch)
        {
            if (ch == 1) return b;
            var m = new float[b.Length / ch];
            for (int i = 0; i < m.Length; i++)
            {
                float s = 0f;
                for (int c = 0; c < ch; c++) s += b[i * ch + c];
                m[i] = s / ch;
            }
            return m;
        }

        /// Integrated loudness in LUFS (ITU-R BS.1770-4): K-weighting (the libebur128
        /// coefficients, computed for any rate), 400 ms blocks at 75% overlap, an absolute
        /// gate at -70 LUFS and a relative gate 10 LU under the ungated mean. A buffer
        /// shorter than a block is measured as one block.
        public static float Lufs(float[] b, int ch, int rate)
        {
            int n = b.Length / ch;
            if (n == 0) return float.NegativeInfinity;
            var z = new double[n];   // the K-weighted mean square per frame, channels summed
            for (int c = 0; c < ch; c++)
            {
                KWeight(rate, out var shelf, out var hp);
                for (int i = 0; i < n; i++)
                {
                    double y = hp.Run(shelf.Run(b[i * ch + c]));
                    z[i] += y * y;
                }
            }
            int block = Math.Min(n, (int)(0.4 * rate)), hop = Math.Max(1, block / 4);
            var blocks = new System.Collections.Generic.List<double>();
            var pre = new double[n + 1];
            for (int i = 0; i < n; i++) pre[i + 1] = pre[i] + z[i];
            for (int s = 0; s + block <= n; s += hop) blocks.Add((pre[s + block] - pre[s]) / block);
            if (blocks.Count == 0) blocks.Add(pre[n] / n);
            double L(double ms) => -0.691 + 10 * Math.Log10(Math.Max(1e-12, ms));
            double sum = 0; int cnt = 0;
            foreach (var x in blocks) if (L(x) > -70) { sum += x; cnt++; }
            if (cnt == 0) return float.NegativeInfinity;
            double rel = L(sum / cnt) - 10;
            sum = 0; cnt = 0;
            foreach (var x in blocks) if (L(x) > -70 && L(x) > rel) { sum += x; cnt++; }
            return cnt == 0 ? float.NegativeInfinity : (float)L(sum / cnt);
        }

        private static void KWeight(int fs, out Biquad shelf, out Biquad hp)
        {
            double f0 = 1681.974450955533, G = 3.999843853973347, Q = 0.7071752369554196;
            double K = Math.Tan(Math.PI * f0 / fs), Vh = Math.Pow(10, G / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
            double a0 = 1 + K / Q + K * K;
            shelf = new Biquad
            {
                B0 = (Vh + Vb * K / Q + K * K) / a0, B1 = 2 * (K * K - Vh) / a0, B2 = (Vh - Vb * K / Q + K * K) / a0,
                A1 = 2 * (K * K - 1) / a0, A2 = (1 - K / Q + K * K) / a0,
            };
            f0 = 38.13547087602444; Q = 0.5003270373238773;
            K = Math.Tan(Math.PI * f0 / fs);
            a0 = 1 + K / Q + K * K;
            hp = new Biquad { B0 = 1, B1 = -2, B2 = 1, A1 = 2 * (K * K - 1) / a0, A2 = (1 - K / Q + K * K) / a0 };
        }

        /// The music's own sample-to-sample steps: the `p` quantile of |x[i] - x[i-1]|.
        public static float TypicalStep(float[] mono, float p = 0.999f)
        {
            if (mono.Length < 3) return 0f;
            var d = new float[mono.Length - 1];
            for (int i = 1; i < mono.Length; i++) d[i - 1] = MathF.Abs(mono[i] - mono[i - 1]);
            Array.Sort(d);
            return d[(int)(p * (d.Length - 1))];
        }

        /// The step a loop takes at its join: last sample to the loop start's sample.
        public static float SeamStep(float[] mono, int loopStart) => MathF.Abs(mono[mono.Length - 1] - mono[loopStart]);

        /// The level either side of the join: 5 ms RMS before the end against 5 ms RMS from
        /// the loop start, in dB. A join can be smooth sample to sample and still jump.
        public static float SeamJumpDb(float[] mono, int loopStart, int rate)
        {
            int w = Math.Max(8, rate / 200);
            double a = 0, b = 0;
            for (int i = 0; i < w; i++)
            {
                float x = mono[mono.Length - 1 - i], y = mono[Math.Min(mono.Length - 1, loopStart + i)];
                a += x * x; b += y * y;
            }
            return MathF.Abs(Dsp.ToDb((float)Math.Sqrt(a / w)) - Dsp.ToDb((float)Math.Sqrt(b / w)));
        }

        /// The same level jump measured at every bar line inside the loop body: what the music
        /// itself does on a downbeat. A seam is only a fault if it jumps more than the music's
        /// own bar lines do (Homeward's rule: max(6 dB, their 90th percentile + 3 dB)).
        public static float BarJumpP90(float[] mono, int loopStart, int barFrames, int rate)
        {
            var jumps = new System.Collections.Generic.List<float>();
            int w = Math.Max(8, rate / 200);
            for (int at = loopStart + barFrames; at + w < mono.Length; at += barFrames)
            {
                double a = 0, b = 0;
                for (int i = 0; i < w; i++) { a += mono[at - 1 - i] * mono[at - 1 - i]; b += mono[at + i] * mono[at + i]; }
                jumps.Add(MathF.Abs(Dsp.ToDb((float)Math.Sqrt(a / w)) - Dsp.ToDb((float)Math.Sqrt(b / w))));
            }
            if (jumps.Count == 0) return 0f;
            jumps.Sort();
            return jumps[(int)(0.9f * (jumps.Count - 1))];
        }

        /// The longest run of 10 ms windows under `floorDb` (circular for a loop), seconds.
        public static float LongestGap(float[] mono, int rate, float floorDb = -50f, bool circular = false)
        {
            int w = Math.Max(1, rate / 100), frames = mono.Length / w;
            if (frames == 0) return 0f;
            float floor = Dsp.Db(floorDb);
            var quiet = new bool[frames];
            for (int f = 0; f < frames; f++)
            {
                double s = 0;
                for (int i = 0; i < w; i++) s += mono[f * w + i] * mono[f * w + i];
                quiet[f] = Math.Sqrt(s / w) < floor;
            }
            int best = 0, run = 0;
            for (int k = 0; k < (circular ? frames * 2 : frames); k++)
            {
                if (quiet[k % frames]) { run++; best = Math.Max(best, Math.Min(run, frames)); } else run = 0;
            }
            return best * w / (float)rate;
        }

        /// Seconds of near-silence before the first sound (`floor` x the peak).
        public static float Lead(float[] mono, int rate, float floorDb = -40f)
        {
            float th = Peak(mono) * Dsp.Db(floorDb);
            for (int i = 0; i < mono.Length; i++) if (MathF.Abs(mono[i]) > th) return i / (float)rate;
            return mono.Length / (float)rate;
        }

        /// Seconds of near-silence after the last sound.
        public static float Trail(float[] mono, int rate, float floorDb = -40f)
        {
            float th = Peak(mono) * Dsp.Db(floorDb);
            for (int i = mono.Length - 1; i >= 0; i--) if (MathF.Abs(mono[i]) > th) return (mono.Length - 1 - i) / (float)rate;
            return mono.Length / (float)rate;
        }

        /// Side over mid (how wide), and the correlation of left with right (a mix that
        /// cancels in mono has a negative one).
        public static (float width, float corr) Width(float[] st)
        {
            double mid = 0, side = 0, ll = 0, rr = 0, lr = 0;
            for (int i = 0; i + 1 < st.Length; i += 2)
            {
                float l = st[i], r = st[i + 1];
                mid += (l + r) * (l + r) * 0.25; side += (l - r) * (l - r) * 0.25;
                ll += l * l; rr += r * r; lr += l * r;
            }
            return ((float)Math.Sqrt(side / Math.Max(1e-12, mid)), (float)(lr / Math.Sqrt(Math.Max(1e-12, ll * rr))));
        }

        /// Pearson correlation of two buffers over their common length.
        public static float Correlation(float[] a, float[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
            for (int i = 0; i < n; i++) { sa += a[i]; sb += b[i]; saa += a[i] * a[i]; sbb += b[i] * b[i]; sab += a[i] * b[i]; }
            double cov = sab - sa * sb / n, va = saa - sa * sa / n, vb = sbb - sb * sb / n;
            return (float)(cov / Math.Sqrt(Math.Max(1e-12, va * vb)));
        }

        /// Signal-to-noise of `got` against `want` in dB (a wrong or shifted file scores low).
        public static float Snr(float[] want, float[] got)
        {
            int n = Math.Min(want.Length, got.Length);
            double s = 0, e = 0;
            for (int i = 0; i < n; i++) { s += want[i] * want[i]; double d = want[i] - got[i]; e += d * d; }
            return (float)(10 * Math.Log10(Math.Max(1e-12, s) / Math.Max(1e-12, e)));
        }

        /// pickle-park: kick-and-bass hits per second (below ~400 Hz, 10 ms frames, local
        /// peaks over 45% of the loudest).
        public static float LowPulse(float[] mono, int rate)
        {
            int win = Math.Max(1, rate / 400), frame = Math.Max(1, rate / 100);
            var lp = new float[mono.Length];
            float acc = 0f;
            for (int i = 0; i < mono.Length; i++) { acc += mono[i]; if (i >= win) acc -= mono[i - win]; lp[i] = acc / win; }
            int frames = mono.Length / frame;
            var e = new float[frames]; float max = 0f;
            for (int f = 0; f < frames; f++)
            {
                float s = 0f;
                for (int i = 0; i < frame; i++) s += lp[f * frame + i] * lp[f * frame + i];
                e[f] = MathF.Sqrt(s / frame); max = MathF.Max(max, e[f]);
            }
            int n = 0;
            for (int f = 1; f < frames - 1; f++) if (e[f] > e[f - 1] && e[f] >= e[f + 1] && e[f] > max * 0.45f) n++;
            return n / (mono.Length / (float)rate);
        }

        /// pickle-park: the energy of the first difference over the energy of the signal.
        public static float Brightness(float[] mono)
        {
            double d = 0, x = 0;
            for (int i = 1; i < mono.Length; i++) { float df = mono[i] - mono[i - 1]; d += df * df; x += mono[i] * mono[i]; }
            return (float)Math.Sqrt(d / Math.Max(1e-12, x));
        }

        /// The granule position of an Ogg Vorbis file's last page: its exact length in frames
        /// as a player decodes it. -1 if it cannot be read.
        public static long OggFrames(string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                for (int i = bytes.Length - 27; i >= 0; i--)
                {
                    if (bytes[i] != (byte)'O' || bytes[i + 1] != (byte)'g' || bytes[i + 2] != (byte)'g' || bytes[i + 3] != (byte)'S') continue;
                    return BitConverter.ToInt64(bytes, i + 6);
                }
            }
            catch (IOException) { }
            return -1;
        }
    }
}

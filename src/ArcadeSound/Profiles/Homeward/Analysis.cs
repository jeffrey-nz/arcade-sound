// arcade-sound profile Homeward (Cowming Home's double-precision synth). Moved from
// homeward-godot tools/sound/unity/ (89c8466), the Unity build's Assets/Scripts/Audio (and
// Tools/music/Analysis.cs) at the tag unity-final. The arithmetic, the seeds and the
// xorshift64 Rng are the fork's, and every tune and cue renders bit-identical to it
// (docs/ENGINE.md, "Profiles"). Changed: the namespace, `internal` types made public (the
// game's tunes and cues are in the game's assembly now), and Music's renderer split out as
// Renderer (Arrangement.Number replaces Arrangement.Tune, the game's enum).
//
// Measurements for the music gate: level, silence, loop seams, pitch (YIN), spectra.

namespace ArcadeSound.Profiles.Homeward
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class Analysis
    {
        public const int SR = Renderer.SampleRate;

        public sealed class Stats
        {
            public double Seconds, Peak, RmsDb, Dc, Lead, Trail, LongestGap, SeamStep, SeamStepRef, SeamJumpDb, SeamJumpRef;
            public int NonFinite;
        }

        public static float[] Channel(float[] x, int ch, int channels)
        {
            var o = new float[x.Length / channels];
            for (int i = 0; i < o.Length; i++) o[i] = x[i * channels + ch];
            return o;
        }

        public static float[] MonoSum(float[] x, int channels)
        {
            if (channels == 1) return x;
            var o = new float[x.Length / channels];
            for (int i = 0; i < o.Length; i++) { double s = 0; for (int c = 0; c < channels; c++) s += x[i * channels + c]; o[i] = (float)(s / channels); }
            return o;
        }

        static double Db(double g) { return 20 * Math.Log10(Math.Max(g, 1e-9)); }

        public static Stats Measure(float[] x, int channels, bool loops)
        {
            var st = new Stats();
            int frames = x.Length / channels;
            st.Seconds = (double)frames / SR;
            double ss = 0;
            for (int i = 0; i < x.Length; i++)
            {
                float v = x[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) { st.NonFinite++; continue; }
                st.Peak = Math.Max(st.Peak, Math.Abs(v));
                ss += v * (double)v;
            }
            st.RmsDb = Db(Math.Sqrt(ss / Math.Max(1, x.Length)));
            for (int c = 0; c < channels; c++)
            {
                double m = 0; for (int i = 0; i < frames; i++) m += x[i * channels + c];
                st.Dc = Math.Max(st.Dc, Math.Abs(m / Math.Max(1, frames)));
            }

            // silence: 10 ms windows below -50 dBFS
            var mono = MonoAbsWindowDb(x, channels, 0.010);
            const double th = -50;
            int win = (int)(0.010 * SR);
            int firstLoud = -1, lastLoud = -1;
            for (int w = 0; w < mono.Length; w++) if (mono[w] > th) { if (firstLoud < 0) firstLoud = w; lastLoud = w; }
            st.Lead = firstLoud < 0 ? st.Seconds : firstLoud * win / (double)SR;
            st.Trail = lastLoud < 0 ? st.Seconds : (frames - (lastLoud + 1) * win) / (double)SR;
            if (st.Trail < 0) st.Trail = 0;
            int run = 0, best = 0;
            int total = loops ? mono.Length * 2 : mono.Length;
            for (int k = 0; k < total; k++)
            {
                int w = k % mono.Length;
                if (mono[w] <= th) { run++; best = Math.Max(best, Math.Min(run, mono.Length)); } else run = 0;
            }
            if (!loops)
            {
                // for one-shots only gaps BETWEEN sound count; lead/trail are reported separately
                run = 0; best = 0;
                for (int w = Math.Max(0, firstLoud); w <= lastLoud; w++)
                { if (mono[w] <= th) { run++; best = Math.Max(best, run); } else run = 0; }
            }
            st.LongestGap = best * win / (double)SR;

            if (loops)
            {
                // Sample step across the seam against the loop's own distribution of steps.
                var steps = new List<double>(frames);
                for (int c = 0; c < channels; c++)
                    for (int i = 1; i < frames; i++) steps.Add(Math.Abs(x[i * channels + c] - x[(i - 1) * channels + c]));
                steps.Sort();
                st.SeamStepRef = steps[(int)(steps.Count * 0.999)];
                for (int c = 0; c < channels; c++)
                    st.SeamStep = Math.Max(st.SeamStep, Math.Abs(x[c] - x[(frames - 1) * channels + c]));

                // 5 ms RMS either side of the seam vs the same measure at every other 5 ms boundary.
                int w5 = (int)(0.005 * SR);
                Func<int, double> jump = at =>
                {
                    double a = 0, b = 0;
                    for (int i = 0; i < w5; i++)
                    {
                        int ia = ((at - 1 - i) % frames + frames) % frames, ib = (at + i) % frames;
                        for (int c = 0; c < channels; c++) { a += x[ia * channels + c] * (double)x[ia * channels + c]; b += x[ib * channels + c] * (double)x[ib * channels + c]; }
                    }
                    return Math.Abs(Db(Math.Sqrt(a / w5)) - Db(Math.Sqrt(b / w5)));
                };
                var jumps = new List<double>();
                for (int at = w5; at < frames - w5; at += w5) jumps.Add(jump(at));
                jumps.Sort();
                st.SeamJumpRef = jumps[(int)(jumps.Count * 0.99)];
                st.SeamJumpDb = jump(0);
            }
            return st;
        }

        /// The 90th-percentile 5 ms level jump across this tune's bar lines (seam excluded).
        public static double BarLineJump(float[] x, int channels, double barSec)
        {
            int frames = x.Length / channels;
            int w5 = (int)(0.005 * SR);
            var j = new List<double>();
            for (int bar = 1; ; bar++)
            {
                int at = (int)Math.Round(bar * barSec * SR);
                if (at + w5 >= frames) break;
                double a = 0, b = 0;
                for (int i = 0; i < w5; i++)
                    for (int c = 0; c < channels; c++)
                    {
                        double va = x[(at - 1 - i) * channels + c], vb = x[(at + i) * channels + c];
                        a += va * va; b += vb * vb;
                    }
                j.Add(Math.Abs(Db(Math.Sqrt(a / w5)) - Db(Math.Sqrt(b / w5))));
            }
            if (j.Count == 0) return 0;
            j.Sort();
            return j[(int)(j.Count * 0.9)];
        }

        static double[] MonoAbsWindowDb(float[] x, int channels, double sec)
        {
            int frames = x.Length / channels;
            int win = (int)(sec * SR);
            int nw = Math.Max(1, frames / win);
            var o = new double[nw];
            for (int w = 0; w < nw; w++)
            {
                double s = 0;
                for (int i = w * win; i < (w + 1) * win && i < frames; i++)
                    for (int c = 0; c < channels; c++) s += x[i * channels + c] * (double)x[i * channels + c];
                o[w] = Db(Math.Sqrt(s / (win * channels)));
            }
            return o;
        }

        /// YIN fundamental estimate over x[start .. start+W+tauMax). 0 if unvoiced.
        public static double Yin(float[] x, int start, int W, double fMin, double fMax)
        {
            int tauMin = Math.Max(2, (int)(SR / fMax));
            int tauMax = (int)(SR / fMin);
            if (start < 0 || start + W + tauMax + 2 >= x.Length) return 0;
            var d = new double[tauMax + 2];
            for (int tau = 1; tau <= tauMax + 1; tau++)
            {
                double s = 0;
                for (int i = 0; i < W; i++) { double e = x[start + i] - x[start + i + tau]; s += e * e; }
                d[tau] = s;
            }
            var cm = new double[tauMax + 2];
            cm[0] = 1; double run = 0;
            for (int tau = 1; tau <= tauMax + 1; tau++) { run += d[tau]; cm[tau] = run > 0 ? d[tau] * tau / run : 1; }
            int best = -1;
            for (int tau = tauMin; tau <= tauMax; tau++)
            {
                if (cm[tau] < 0.15)
                {
                    while (tau + 1 <= tauMax && cm[tau + 1] < cm[tau]) tau++;
                    best = tau; break;
                }
            }
            if (best < 0)
            {
                double m = double.MaxValue;
                for (int tau = tauMin; tau <= tauMax; tau++) if (cm[tau] < m) { m = cm[tau]; best = tau; }
                if (m > 0.4) return 0;
            }
            double a = cm[best - 1], b = cm[best], c2 = cm[best + 1];
            double den = a - 2 * b + c2;
            double shift = Math.Abs(den) > 1e-12 ? 0.5 * (a - c2) / den : 0;
            return SR / (best + shift);
        }

        public static double[] Magnitude(float[] x, int start, int size)
        {
            var re = new double[size]; var im = new double[size];
            for (int i = 0; i < size; i++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (size - 1));
                re[i] = (start + i < x.Length && start + i >= 0) ? x[start + i] * w : 0;
            }
            Fft(re, im);
            var m = new double[size / 2];
            for (int i = 0; i < m.Length; i++) m[i] = Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
            return m;
        }

        static void Fft(double[] re, double[] im)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2 * Math.PI / len;
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = i + k + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                        double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                    }
                }
            }
        }

        /// Spectral centroid (Hz) over [lo,hi] and the frequency of the strongest smoothed
        /// peak in [f1lo, f1hi] — a formant proxy.
        public static void Spectrum(float[] x, int start, out double centroid, out double f1)
        {
            const int N = 2048;
            var m = Magnitude(x, start, N);
            double binHz = (double)SR / N;
            double num = 0, den = 0;
            for (int i = (int)(80 / binHz); i < (int)(5000 / binHz); i++) { num += i * binHz * m[i]; den += m[i]; }
            centroid = den > 0 ? num / den : 0;
            // smooth over ~150 Hz so the harmonic comb becomes an envelope
            int half = (int)(75 / binHz);
            double best = -1; f1 = 0;
            for (int i = (int)(180 / binHz); i < (int)(1100 / binHz); i++)
            {
                double s = 0; for (int k = -half; k <= half; k++) s += m[i + k];
                if (s > best) { best = s; f1 = i * binHz; }
            }
        }

        public static void WriteWav(string path, float[] x, int channels)
        {
            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                int bytes = x.Length * 2;
                w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + bytes);
                w.Write(new[] { 'W', 'A', 'V', 'E' }); w.Write(new[] { 'f', 'm', 't', ' ' });
                w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(SR);
                w.Write(SR * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
                w.Write(new[] { 'd', 'a', 't', 'a' }); w.Write(bytes);
                foreach (var v in x)
                {
                    double c = Math.Max(-1, Math.Min(1, float.IsNaN(v) ? 0 : v));
                    w.Write((short)Math.Round(c * 32767));
                }
            }
        }
    }
}

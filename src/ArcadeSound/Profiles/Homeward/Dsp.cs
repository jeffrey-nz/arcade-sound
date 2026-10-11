// arcade-sound profile Homeward (Cowming Home's double-precision synth). Moved from
// homeward-godot tools/sound/unity/ (89c8466), the Unity build's Assets/Scripts/Audio (and
// Tools/music/Analysis.cs) at the tag unity-final. The arithmetic, the seeds and the
// xorshift64 Rng are the fork's, and every tune and cue renders bit-identical to it
// (docs/ENGINE.md, "Profiles"). Changed: the namespace, `internal` types made public (the
// game's tunes and cues are in the game's assembly now), and Music's renderer split out as
// Renderer (Arrangement.Number replaces Arrangement.Tune, the game's enum).
//
// The small DSP kit the music and the sound effects are built from.
//
// ── NO UnityEngine IN THIS FOLDER ────────────────────────────────────────────────────
//
// Everything under Assets/Scripts/Audio is plain C#. That is what lets Tools/music.sh
// render every tune and every cue to WAV and MEASURE them (peak, loudness, loop seam,
// pitch of each melody note) in a couple of seconds without booting Unity. The only
// Unity-facing file is Assets/Scripts/App/AudioDirector.cs. Keep it that way: the moment a
// UnityEngine type leaks in here, the gate stops compiling and the audio goes back to
// being an opinion.
//
// Everything here must also be safe to run on a background thread: no mutable statics.

namespace ArcadeSound.Profiles.Homeward
{
    using System;

    /// Deterministic xorshift. Same seed, same sound — on every platform, every run.
    public sealed class Rng
    {
        ulong _s;
        public Rng(ulong seed)
        {
            _s = seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;
            if (_s == 0) _s = 1;
            for (int i = 0; i < 4; i++) Next();
        }
        public ulong Next() { _s ^= _s << 13; _s ^= _s >> 7; _s ^= _s << 17; return _s; }
        public double Unit() { return (Next() >> 11) * (1.0 / 9007199254740992.0); }
        public double Bi() { return Unit() * 2.0 - 1.0; }
        public double Range(double a, double b) { return a + (b - a) * Unit(); }
    }

    public static class Dsp
    {
        public const double SR = Renderer.SampleRate;
        public const double TwoPi = Math.PI * 2.0;

        const int TableBits = 12;
        const int TableSize = 1 << TableBits;
        static readonly float[] SineTable = BuildSine();

        static float[] BuildSine()
        {
            var t = new float[TableSize + 1];
            for (int i = 0; i <= TableSize; i++) t[i] = (float)Math.Sin(TwoPi * i / TableSize);
            return t;
        }

        /// sin(2π·phase) for any phase (cycles), by table with linear interpolation.
        public static double Sin01(double phase)
        {
            phase -= Math.Floor(phase);
            double x = phase * TableSize;
            int i = (int)x;
            double f = x - i;
            return SineTable[i] + (SineTable[i + 1] - SineTable[i]) * f;
        }

        public static double MidiToHz(double midi) { return 440.0 * Math.Pow(2.0, (midi - 69.0) / 12.0); }
        public static double DbToGain(double db) { return Math.Pow(10.0, db / 20.0); }
        public static double GainToDb(double g) { return 20.0 * Math.Log10(Math.Max(g, 1e-12)); }

        /// Per-sample multiplier that decays by 60 dB over `t60` seconds.
        public static double DecayPerSample(double t60) { return Math.Pow(10.0, -3.0 / (Math.Max(t60, 1e-4) * SR)); }

        public static double Smooth(double x)
        {
            if (x <= 0) return 0; if (x >= 1) return 1;
            return x * x * (3 - 2 * x);
        }

        public static double Lerp(double a, double b, double t) { return a + (b - a) * t; }

        /// Equal-power pan, p in [-1,1].
        public static void Pan(double p, out double gl, out double gr)
        {
            double a = (Math.Max(-1, Math.Min(1, p)) + 1) * Math.PI * 0.25;
            gl = Math.Cos(a); gr = Math.Sin(a);
        }

        /// PolyBLEP residual for a band-limited saw/pulse.
        public static double PolyBlep(double t, double dt)
        {
            if (t < dt) { t /= dt; return t + t - t * t - 1.0; }
            if (t > 1.0 - dt) { t = (t - 1.0) / dt; return t * t + t + t + 1.0; }
            return 0.0;
        }

        public static double Rms(float[] x, int from, int count)
        {
            double s = 0; int n = 0;
            for (int i = from; i < from + count && i < x.Length; i++) { s += x[i] * (double)x[i]; n++; }
            return n == 0 ? 0 : Math.Sqrt(s / n);
        }
    }

    /// Topology-preserving state-variable filter (Simper). Cheap to retune per block.
    public struct Svf
    {
        double _ic1, _ic2, _a1, _a2, _a3, _k;
        public double Low, Band, High;

        public void Set(double hz, double q)
        {
            hz = Math.Max(10, Math.Min(hz, Dsp.SR * 0.45));
            double g = Math.Tan(Math.PI * hz / Dsp.SR);
            _k = 1.0 / Math.Max(q, 0.05);
            _a1 = 1.0 / (1.0 + g * (g + _k));
            _a2 = g * _a1;
            _a3 = g * _a2;
        }

        public void Tick(double v0)
        {
            double v3 = v0 - _ic2;
            double v1 = _a1 * _ic1 + _a2 * v3;
            double v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
            _ic1 = 2 * v1 - _ic1;
            _ic2 = 2 * v2 - _ic2;
            Low = v2; Band = v1; High = v0 - _k * v1 - v2;
        }

        /// Band-pass normalised to unity gain at the centre frequency.
        public double BandUnity { get { return Band * _k; } }
    }

    /// Where every voice of a tune writes: a stereo dry mix plus a mono reverb send.
    ///
    /// A looping bus WRAPS: a note (or a ring-out) that runs past the end of the loop is
    /// written back over the start. That single rule is what makes the loop seamless —
    /// the last bar's tails are already sounding when the first bar plays again, exactly as
    /// they would be on the second time round.
    public sealed class Bus
    {
        public readonly int N;
        public readonly bool Wrap;
        public readonly float[] L, R;
        public float[] Send; // released (reused as scratch) once the reverb has read it

        public Bus(int samples, bool wrap)
        {
            N = samples; Wrap = wrap;
            L = new float[N]; R = new float[N]; Send = new float[N];
        }

        /// Map an absolute sample index into the bus; -1 if it falls off a non-looping bus.
        public int Index(long i)
        {
            if (Wrap) { i %= N; if (i < 0) i += N; return (int)i; }
            return (i < 0 || i >= N) ? -1 : (int)i;
        }
    }

    /// A small Freeverb-style room: four combs and two allpasses per side, mono in.
    public sealed class Reverb
    {
        static readonly int[] CombBase = { 1116, 1277, 1422, 1557 };
        static readonly int[] ApBase = { 556, 341 };
        const int Spread = 23;

        readonly float[][] _combL = new float[4][], _combR = new float[4][];
        readonly float[][] _apL = new float[2][], _apR = new float[2][];
        readonly int[] _ciL = new int[4], _ciR = new int[4], _aiL = new int[2], _aiR = new int[2];
        readonly float[] _fsL = new float[4], _fsR = new float[4];
        readonly float _fb, _damp;

        public Reverb(double room, double damp)
        {
            double scale = Dsp.SR / 44100.0;
            for (int i = 0; i < 4; i++)
            {
                _combL[i] = new float[(int)(CombBase[i] * scale)];
                _combR[i] = new float[(int)((CombBase[i] + Spread) * scale)];
            }
            for (int i = 0; i < 2; i++)
            {
                _apL[i] = new float[(int)(ApBase[i] * scale)];
                _apR[i] = new float[(int)((ApBase[i] + Spread) * scale)];
            }
            _fb = (float)room; _damp = (float)damp;
        }

        void Tick(float input, out float outL, out float outR)
        {
            float l = 0, r = 0;
            float d1 = _damp, d2 = 1 - _damp;
            for (int c = 0; c < 4; c++)
            {
                var bl = _combL[c]; int il = _ciL[c];
                float o = bl[il]; _fsL[c] = o * d2 + _fsL[c] * d1; bl[il] = input + _fsL[c] * _fb;
                if (++il >= bl.Length) il = 0; _ciL[c] = il; l += o;

                var br = _combR[c]; int ir = _ciR[c];
                o = br[ir]; _fsR[c] = o * d2 + _fsR[c] * d1; br[ir] = input + _fsR[c] * _fb;
                if (++ir >= br.Length) ir = 0; _ciR[c] = ir; r += o;
            }
            for (int a = 0; a < 2; a++)
            {
                var bl = _apL[a]; int il = _aiL[a];
                float bo = bl[il]; float o = -l + bo; bl[il] = l + bo * 0.5f; l = o;
                if (++il >= bl.Length) il = 0; _aiL[a] = il;

                var br = _apR[a]; int ir = _aiR[a];
                bo = br[ir]; o = -r + bo; br[ir] = r + bo * 0.5f; r = o;
                if (++ir >= br.Length) ir = 0; _aiR[a] = ir;
            }
            outL = l; outR = r;
        }

        /// Adds the wet signal of `bus.Send` into bus.L/R. A looping bus is pre-rolled over
        /// its own last few seconds so the reverb at sample 0 already holds the tail of the
        /// loop's end — no seam.
        public void Process(Bus bus, double wet)
        {
            float g = (float)(wet * 0.03);
            int n = bus.N;
            if (bus.Wrap)
            {
                int pre = Math.Min(n, (int)(Dsp.SR * 3.0));
                float dl, dr;
                for (int i = n - pre; i < n; i++) Tick(bus.Send[i], out dl, out dr);
            }
            for (int i = 0; i < n; i++)
            {
                float ol, or;
                Tick(bus.Send[i], out ol, out or);
                bus.L[i] += ol * g; bus.R[i] += or * g;
            }
        }
    }

    /// Loudness and peak control shared by the music and the cues.
    ///
    /// Everything works on a RANGE [from, from+count) of planar buffers and allocates
    /// nothing but what the caller hands in: a minute of stereo at 32 kHz is 15 MB of floats,
    /// and on a phone every extra full-length array is another 7.7 MB the render thread holds.
    public static class Master
    {
        public static double Rms(float[] l, float[] r, int from, int count)
        {
            double s = 0;
            for (int i = from; i < from + count; i++)
            {
                s += l[i] * (double)l[i];
                if (r != null) s += r[i] * (double)r[i];
            }
            return Math.Sqrt(s / Math.Max(1, (r == null ? 1 : 2) * count));
        }

        /// A look-ahead-free but overshoot-free limiter: the gain curve is the running
        /// minimum of the ideal gain, smoothed backwards (so it starts dipping BEFORE a peak)
        /// and then forwards (so it recovers gently). It never exceeds the ideal gain, so the
        /// ceiling is exact. Circular when `wrap`, so a loop's seam sees the same curve.
        /// Writes the gain curve into g[0..count).
        public static void LimiterGain(float[] l, float[] r, int from, int count, double inputGain, double ceiling, bool wrap, float[] g)
        {
            int n = count;
            for (int i = 0; i < n; i++)
            {
                double p = Math.Max(Math.Abs(l[from + i]), r == null ? 0 : Math.Abs(r[from + i])) * inputGain;
                g[i] = p > ceiling ? (float)(ceiling / p) : 1f;
            }
            double att = Math.Exp(-1.0 / (0.004 * Dsp.SR));
            double rel = Math.Exp(-1.0 / (0.120 * Dsp.SR));
            int pre = wrap ? Math.Min(n, (int)(Dsp.SR * 1.0)) : 0;

            double e = 1;
            for (int k = n - 1 + pre; k >= 0; k--)
            {
                int i = k % n;
                e = 1 - (1 - e) * att;
                if (g[i] < e) e = g[i];
                if (k < n) g[i] = (float)e;
            }
            e = 1;
            for (int k = -pre; k < n; k++)
            {
                int i = ((k % n) + n) % n;
                e = 1 - (1 - e) * rel;
                if (g[i] < e) e = g[i];
                if (k >= 0) g[i] = (float)e;
            }
        }

        /// Scale the range to `targetRmsDb` with a peak ceiling. The limiter eats a little
        /// loudness, so iterate until the MEASURED rms after limiting is on target. `scratch`
        /// must hold at least `count` floats; its contents are destroyed.
        public static void Normalise(float[] l, float[] r, int from, int count, double targetRmsDb, double ceiling, bool wrap, float[] scratch, out double appliedGain)
        {
            double target = Dsp.DbToGain(targetRmsDb);
            double baseRms = Rms(l, r, from, count);
            double gain = baseRms > 0 ? target / baseRms : 1;
            for (int it = 0; it < 4; it++)
            {
                LimiterGain(l, r, from, count, gain, ceiling, wrap, scratch);
                double s = 0;
                for (int i = 0; i < count; i++)
                {
                    double a = l[from + i] * gain * scratch[i]; s += a * a;
                    if (r != null) { double b = r[from + i] * gain * scratch[i]; s += b * b; }
                }
                double rms = Math.Sqrt(s / Math.Max(1, (r == null ? 1 : 2) * count));
                if (rms <= 0) break;
                double err = target / rms;
                if (Math.Abs(Dsp.GainToDb(err)) < 0.1) break;
                gain *= err;
            }
            LimiterGain(l, r, from, count, gain, ceiling, wrap, scratch);
            for (int i = 0; i < count; i++)
            {
                float k = (float)(gain * scratch[i]);
                l[from + i] *= k; if (r != null) r[from + i] *= k;
            }
            appliedGain = gain;
        }

        /// Removes DC. Loops subtract their mean (a constant, so seamless); one-shots use a
        /// gentle high-pass that starts from rest, so the first sample stays at zero.
        public static void RemoveDc(float[] x, bool wrap)
        {
            if (wrap)
            {
                double m = 0; for (int i = 0; i < x.Length; i++) m += x[i];
                float mf = (float)(m / Math.Max(1, x.Length));
                for (int i = 0; i < x.Length; i++) x[i] -= mf;
                return;
            }
            double c = Math.Exp(-Dsp.TwoPi * 15.0 / Dsp.SR);
            double px = 0, py = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double y = x[i] - px + c * py;
                px = x[i]; py = y; x[i] = (float)y;
            }
        }

        /// The range of a one-shot between its first and last sample above `thresholdDb`,
        /// padded by a few ms so the cut never lands on sound.
        public static void TrimRange(float[] l, float[] r, int from, int count, double thresholdDb, out int start, out int end)
        {
            float th = (float)Dsp.DbToGain(thresholdDb);
            int n = from + count;
            start = from; end = n;
            for (int i = from; i < n; i++) if (Math.Abs(l[i]) > th || (r != null && Math.Abs(r[i]) > th)) { start = i; break; }
            for (int i = n - 1; i >= from; i--) if (Math.Abs(l[i]) > th || (r != null && Math.Abs(r[i]) > th)) { end = i + 1; break; }
            start = Math.Max(from, start - (int)(0.003 * Dsp.SR));
            end = Math.Min(n, end + (int)(0.010 * Dsp.SR));
            if (end <= start) { start = from; end = n; }
        }

        public static float[] Slice(float[] x, int start, int end)
        {
            var o = new float[end - start];
            Array.Copy(x, start, o, 0, o.Length);
            return o;
        }

        public static void FadeEdges(float[] x, int from, int count, double inSec, double outSec)
        {
            int fi = Math.Min(count / 2, (int)(inSec * Dsp.SR));
            int fo = Math.Min(count / 2, (int)(outSec * Dsp.SR));
            for (int i = 0; i < fi; i++) x[from + i] *= (float)Dsp.Smooth((double)i / fi);
            for (int i = 0; i < fo; i++) x[from + count - 1 - i] *= (float)Dsp.Smooth((double)i / fo);
        }
    }
}

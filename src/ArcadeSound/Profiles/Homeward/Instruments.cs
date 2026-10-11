// arcade-sound profile Homeward (Cowming Home's double-precision synth). Moved from
// homeward-godot tools/sound/unity/ (89c8466), the Unity build's Assets/Scripts/Audio (and
// Tools/music/Analysis.cs) at the tag unity-final. The arithmetic, the seeds and the
// xorshift64 Rng are the fork's, and every tune and cue renders bit-identical to it
// (docs/ENGINE.md, "Profiles"). Changed: the namespace, `internal` types made public (the
// game's tunes and cues are in the game's assembly now), and Music's renderer split out as
// Renderer (Arrangement.Number replaces Arrangement.Tune, the game's enum).
//
// The band. Every instrument is synthesised — no samples — and each is chosen because it
// is cheap enough to render a minute of music on a phone in well under a second:
//
//   * MODAL (music box, glockenspiel, marimba, woodblock, bass): a handful of sine
//     partials at the instrument's real frequency ratios, each with its own decay. The
//     oscillators are two-tap recurrences (one multiply per sample), not Math.Sin.
//   * PLUCKED (ukulele, harp, pizzicato): Karplus–Strong with an allpass fractional delay,
//     so a C6 is a C6 and not 30 cents flat, which the integer-delay textbook version is.
//   * WHISTLE: a sine lead with portamento, a breath of noise and a small, late vibrato.
//     Subtle is not soft — ±9 cents, arriving only on held notes.
//   * REED: two band-limited saws a few cents apart through a low-pass: the accordion that
//     makes it sound like a farm and not a lift.

namespace ArcadeSound.Profiles.Homeward
{
    using System;
    using System.Collections.Generic;

    /// A write head into a Bus with pan and send baked in. Handles wrap and negative starts.
    public struct Tap
    {
        readonly Bus _b;
        int _idx, _skip;
        bool _dead;
        readonly float _gl, _gr, _send;

        public Tap(Bus b, double tSec, double gain, double pan, double send)
        {
            _b = b;
            double gl, gr; Dsp.Pan(pan, out gl, out gr);
            _gl = (float)(gl * gain); _gr = (float)(gr * gain); _send = (float)(send * gain);
            long s0 = (long)Math.Round(tSec * Dsp.SR);
            _skip = 0; _dead = false;
            if (b.Wrap) _idx = b.Index(s0);
            else if (s0 < 0) { _skip = (int)Math.Min(int.MaxValue, -s0); _idx = 0; }
            else if (s0 >= b.N) { _idx = 0; _dead = true; }
            else _idx = (int)s0;
        }

        public bool Dead { get { return _dead; } }

        public void Put(double s)
        {
            if (_skip > 0) { _skip--; return; }
            if (_dead) return;
            float f = (float)s;
            _b.L[_idx] += f * _gl; _b.R[_idx] += f * _gr; _b.Send[_idx] += f * _send;
            if (++_idx >= _b.N) { if (_b.Wrap) _idx = 0; else _dead = true; }
        }
    }

    public sealed class ModalDef
    {
        public double[] Ratio, Amp, T60;
        public double Attack = 0.002;     // seconds
        public double Release = 0;        // >0: damp to this T60 at note-off (bass); 0: ring free
        public double MaxRing = 2.5;      // seconds, hard cap on a free ring
        public double PitchTrack = 0.5;   // higher notes decay faster: T60 *= (440/f)^track
        public double Click = 0;          // noise tick at the strike
        public double VelBright = 0.5;    // how much softer strikes lose upper partials
    }

    public static class Inst
    {
        const double SR = Dsp.SR;

        public static readonly ModalDef MusicBox = new ModalDef
        {
            Ratio = new[] { 1.0, 2.0, 5.4, 3.0 },
            Amp = new[] { 1.0, 0.16, 0.10, 0.05 },
            T60 = new[] { 1.5, 0.7, 0.18, 0.35 },
            Attack = 0.0015, MaxRing = 2.2, PitchTrack = 0.45, Click = 0.05,
        };

        public static readonly ModalDef Glock = new ModalDef
        {
            Ratio = new[] { 1.0, 2.76, 5.40, 8.93 },
            Amp = new[] { 1.0, 0.30, 0.14, 0.06 },
            T60 = new[] { 1.4, 0.40, 0.14, 0.07 },
            Attack = 0.001, MaxRing = 2.5, PitchTrack = 0.35, Click = 0.03,
        };

        public static readonly ModalDef Marimba = new ModalDef
        {
            Ratio = new[] { 1.0, 3.93, 9.2 },
            Amp = new[] { 1.0, 0.22, 0.05 },
            T60 = new[] { 0.75, 0.16, 0.04 },
            Attack = 0.003, MaxRing = 1.2, PitchTrack = 0.6, Click = 0.015,
        };

        public static readonly ModalDef Bass = new ModalDef
        {
            Ratio = new[] { 1.0, 2.0, 3.0 },
            Amp = new[] { 1.0, 0.45, 0.14 },
            T60 = new[] { 2.2, 1.0, 0.45 },
            Attack = 0.006, Release = 0.09, MaxRing = 3.0, PitchTrack = 0.0, VelBright = 0.3,
        };

        public static readonly ModalDef Woodblock = new ModalDef
        {
            Ratio = new[] { 1.0, 2.63, 4.1 },
            Amp = new[] { 1.0, 0.35, 0.12 },
            T60 = new[] { 0.09, 0.04, 0.02 },
            Attack = 0.0008, MaxRing = 0.2, PitchTrack = 0.0, Click = 0.25,
        };

        /// One modal strike. `amp` is linear, `durSec` matters only with a Release.
        public static void Strike(Bus bus, double t, double freq, double durSec, double amp, double pan, double send, ModalDef d, double vel, ulong seed)
        {
            int P = d.Ratio.Length;
            var c = new double[P]; var y1 = new double[P]; var y2 = new double[P];
            var env = new double[P]; var dec = new double[P]; var rel = new double[P];
            double longest = 0;
            double track = Math.Pow(440.0 / freq, d.PitchTrack);
            for (int k = 0; k < P; k++)
            {
                double f = freq * d.Ratio[k];
                if (f >= SR * 0.45) { env[k] = 0; c[k] = 0; continue; }
                double w = Dsp.TwoPi * f / SR;
                c[k] = 2 * Math.Cos(w);
                y1[k] = -Math.Sin(w); y2[k] = -Math.Sin(2 * w);
                double a = d.Amp[k];
                if (k > 0) a *= (1 - d.VelBright) + d.VelBright * Math.Min(1.2, vel);
                env[k] = a;
                double t60 = Math.Max(0.02, Math.Min(4.0, d.T60[k] * track));
                dec[k] = Dsp.DecayPerSample(t60);
                rel[k] = d.Release > 0 ? Dsp.DecayPerSample(Math.Min(d.Release, t60)) : dec[k];
                longest = Math.Max(longest, t60);
            }
            int off = d.Release > 0 ? (int)(durSec * SR) : int.MaxValue;
            double lenSec = d.Release > 0 ? Math.Min(durSec, longest) + d.Release * 1.1 : Math.Min(longest, d.MaxRing);
            int len = (int)(lenSec * SR);
            int att = Math.Max(1, (int)(d.Attack * SR));
            int fade = (int)(0.012 * SR);
            var tap = new Tap(bus, t, amp * vel, pan, send);

            Rng rng = d.Click > 0 ? new Rng(seed) : null;
            int clickLen = (int)(0.004 * SR);
            double clickHp = 0, clickPrev = 0;

            for (int n = 0; n < len; n++)
            {
                double s = 0;
                for (int k = 0; k < P; k++)
                {
                    double y = c[k] * y1[k] - y2[k];
                    y2[k] = y1[k]; y1[k] = y;
                    s += y * env[k];
                    env[k] *= n < off ? dec[k] : rel[k];
                }
                if (n < att) s *= Dsp.Smooth((double)n / att);
                if (rng != null && n < clickLen)
                {
                    double w = rng.Bi();
                    clickHp = w - clickPrev; clickPrev = w;
                    s += clickHp * d.Click * (1.0 - (double)n / clickLen);
                }
                int left = len - n;
                if (left < fade) s *= (double)left / fade;
                tap.Put(s);
                if (tap.Dead) break;
            }
        }

        /// Karplus–Strong pluck.
        ///   t60       natural ring of the fundamental
        ///   stretch   0..0.5 loop low-pass weight: more = darker, faster-dying overtones
        ///   bright    0..1 excitation low-pass: how hard the pick is
        ///   relT60    damping once the note is released
        public static void Pluck(Bus bus, double t, double freq, double durSec, double amp, double pan, double send,
                                 double t60, double stretch, double bright, double relT60, ulong seed)
        {
            double period = SR / freq;
            int N = (int)Math.Floor(period - stretch - 0.1);
            if (N < 2) N = 2;
            double d = period - stretch - N;
            double apc = (1 - d) / (1 + d);
            var buf = new double[N];
            var rng = new Rng(seed);
            double lp = 0, mean = 0;
            for (int i = 0; i < N; i++) { lp += bright * (rng.Bi() - lp); buf[i] = lp; mean += lp; }
            mean /= N;
            double ss = 0;
            for (int i = 0; i < N; i++) { buf[i] -= mean; ss += buf[i] * buf[i]; }
            double norm = ss > 0 ? 1.0 / Math.Sqrt(ss / N) : 0;
            for (int i = 0; i < N; i++) buf[i] *= norm * 0.5;

            double g = Dsp.DecayPerSample(t60);
            double gr = Dsp.DecayPerSample(relT60);
            int off = (int)(durSec * SR);
            int len = (int)Math.Min(off + relT60 * SR, t60 * SR);
            int fade = Math.Min(len / 2, (int)(0.01 * SR));
            int att = (int)(0.0015 * SR);
            var tap = new Tap(bus, t, amp, pan, send);

            int idx = 0;
            double prev = 0, apIn = 0, apOut = 0, loss = g;
            double a0 = 1 - stretch, a1 = stretch;
            for (int n = 0; n < len; n++)
            {
                if (n == off) loss = gr;
                double x = buf[idx];
                double f = (a0 * x + a1 * prev) * loss;
                prev = x;
                double ap = apc * f + apIn - apc * apOut;
                apIn = f; apOut = ap;
                buf[idx] = ap;
                if (++idx >= N) idx = 0;
                double s = x;
                if (n < att) s *= (double)n / att;
                int left = len - n;
                if (left < fade) s *= (double)left / fade;
                tap.Put(s);
                if (tap.Dead) break;
            }
        }

        /// A legato whistle line: glides between notes that touch, re-tongues each one, and
        /// only lets vibrato in once a note has been held a moment.
        public static void Whistle(Bus bus, List<Hit> hits, double amp, double pan, double send, double vibCents, ulong seed,
                                   double breath = 0.03, double attack = 0.025, double release = 0.07, double tongueDepth = 0.35)
        {
            if (hits.Count == 0) return;
            hits.Sort((a, b) => a.T.CompareTo(b.T));
            var rng = new Rng(seed);
            int i = 0;
            while (i < hits.Count)
            {
                int j = i;
                while (j + 1 < hits.Count && hits[j + 1].T - (hits[j].T + hits[j].Dur) < 0.03) j++;
                RenderPhrase(bus, hits, i, j, amp, pan, send, vibCents, rng, breath, attack, release, tongueDepth);
                i = j + 1;
            }
        }

        static void RenderPhrase(Bus bus, List<Hit> hits, int first, int last, double amp, double pan, double send, double vibCents, Rng rng,
                                 double breathAmt, double attack, double release, double tongueDepth)
        {
            double t0 = hits[first].T;
            double tEnd = hits[last].T + hits[last].Dur;
            int len = (int)((tEnd - t0 + release) * SR);
            var tap = new Tap(bus, t0, amp, pan, send);
            double freq = Dsp.MidiToHz(hits[first].Midi);
            double glide = 1 - Math.Exp(-1.0 / (0.010 * SR));
            double phase = 0, vibPhase = rng.Unit();
            var breath = new Svf(); breath.Set(2600, 1.2);
            int cur = first;
            double relStart = tEnd - t0;
            for (int n = 0; n < len; n++)
            {
                double ts = n / SR;
                while (cur < last && t0 + ts >= hits[cur + 1].T) cur++;
                var h = hits[cur];
                double tn = t0 + ts - h.T;
                double target = Dsp.MidiToHz(h.Midi);
                freq += (target - freq) * glide;

                double vibAmt = vibCents * Dsp.Smooth((tn - 0.16) / 0.25);
                double f = freq * (1 + vibAmt * 0.000578 * Dsp.Sin01(vibPhase));
                vibPhase += 5.3 / SR;
                phase += f / SR;
                if (phase > 1e6) phase -= Math.Floor(phase);

                double s = Dsp.Sin01(phase) + 0.05 * Dsp.Sin01(2 * phase) + 0.015 * Dsp.Sin01(3 * phase);
                breath.Tick(rng.Bi());
                s += breath.BandUnity * breathAmt;

                double e = ts < attack ? Dsp.Smooth(ts / attack) : 1;
                if (ts > relStart) e *= Math.Max(0, 1 - (ts - relStart) / release);
                double tongue = cur > first ? 1 - tongueDepth * Math.Max(0, 1 - tn / 0.035) : 1;
                if (cur > first && tn < 0.018) s += rng.Bi() * 0.05 * (1 - tn / 0.018);
                tap.Put(s * e * tongue * h.Vel);
                if (tap.Dead) break;
            }
        }

        /// Accordion reed. Two band-limited saws, a musette detune, a gentle low-pass.
        public static void Reed(Bus bus, double t, double freq, double durSec, double amp, double pan, double send,
                                double attack, double release, double cutoffMul, double detuneCents, double vel,
                                double holdT60 = 0, double q = 0.75)
        {
            int len = (int)((durSec + release * 2.5) * SR);
            int off = (int)(durSec * SR);
            var tap = new Tap(bus, t, amp * vel, pan, send);
            double det = detuneCents / 1200.0 * Math.Log(2);
            double f1 = freq * (1 + det), f2 = freq * (1 - det);
            double dt1 = f1 / SR, dt2 = f2 / SR;
            double p1 = 0.0, p2 = 0.37;
            var svf = new Svf(); svf.Set(Math.Min(freq * cutoffMul, 5200), q);
            double hold = holdT60 > 0 ? Dsp.DecayPerSample(holdT60) : 1.0, holdE = 1;
            double relDec = Dsp.DecayPerSample(release * 2.5);
            double relE = 1;
            int fade = (int)(0.01 * SR);
            for (int n = 0; n < len; n++)
            {
                double s1 = 2 * p1 - 1 - Dsp.PolyBlep(p1, dt1);
                double s2 = 2 * p2 - 1 - Dsp.PolyBlep(p2, dt2);
                p1 += dt1; if (p1 >= 1) p1 -= 1;
                p2 += dt2; if (p2 >= 1) p2 -= 1;
                svf.Tick((s1 + 0.8 * s2) * 0.5);
                double ts = n / SR;
                double e = ts < attack ? Dsp.Smooth(ts / attack) : 1;
                if (n < off) { holdE *= hold; } else { relE *= relDec; }
                e *= holdE * relE;
                int left = len - n;
                if (left < fade) e *= (double)left / fade;
                tap.Put(svf.Low * e);
                if (tap.Dead) break;
            }
        }

        public static void Shaker(Bus bus, double t, double amp, double pan, double send, ulong seed)
        {
            var rng = new Rng(seed);
            int len = (int)(0.11 * SR);
            var tap = new Tap(bus, t, amp, pan, send);
            var hp = new Svf(); hp.Set(5200, 0.8);
            var lp = new Svf(); lp.Set(11000, 0.7);
            double dec = Dsp.DecayPerSample(0.085);
            double e = 1;
            int att = (int)(0.007 * SR);
            for (int n = 0; n < len; n++)
            {
                hp.Tick(rng.Bi());
                lp.Tick(hp.High);
                double a = n < att ? Dsp.Smooth((double)n / att) : (e *= dec);
                int left = len - n;
                if (left < 64) a *= left / 64.0;
                tap.Put(lp.Low * a);
                if (tap.Dead) break;
            }
        }

        public static void Kick(Bus bus, double t, double amp, double pan, ulong seed)
        {
            int len = (int)(0.28 * SR);
            var tap = new Tap(bus, t, amp, pan, 0);
            double ph = 0;
            double dec = Dsp.DecayPerSample(0.30);
            double e = 1;
            for (int n = 0; n < len; n++)
            {
                double ts = n / SR;
                double f = 48 + 72 * Math.Exp(-ts / 0.035);
                ph += f / SR;
                double a = n < 48 ? n / 48.0 : (e *= dec);
                int left = len - n;
                if (left < 128) a *= left / 128.0;
                // a touch of 2nd harmonic so it reads on a phone speaker, where 50 Hz does not exist
                tap.Put((Dsp.Sin01(ph) + 0.35 * Dsp.Sin01(2 * ph)) * a);
                if (tap.Dead) break;
            }
        }
    }
}

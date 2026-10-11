// Voices from macOS `say`, made to sound like an arcade board said them.
//
// An announcer shouting "ROUND ONE… FIGHT!" on a CPS-1 is a recorded voice put through
// the OKI sampler (Oki.cs): band-limited, gritty, a little distorted from being recorded
// hot, with the room it was shouted in. So the chain is:
//
//   say (fast)  →  trim  →  pitch (resample: lower AND bigger, the formants come down too;
//   say's rate makes up the time)  →  high-pass, presence peak, low-pass  →  drive (tanh,
//   recorded hot)  →  slap echo (one or two taps)  →  a short plate  →  the OKI sampler
//   →  level, fades
//
// Every stage is a field of VoiceChain; the presets are starting points. `say` is only on
// macOS: Speech.Say throws elsewhere, and a game should cache what it said (cacheDir) so a
// render on another machine reuses the recorded words.

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ArcadeSound
{
    public sealed class VoiceChain
    {
        /// The `say` voice ("Daniel", "Fred", "Ralph", "Rocko (English (UK))", …) and its
        /// speaking rate in words per minute (`say -r`).
        public string SayVoice = "Daniel";
        public int Words = 200;
        /// Semitones (negative = lower and bigger). Done by resampling, so it also slows
        /// the line down by the same ratio: raise Words to compensate.
        public float Pitch = 0f;
        /// A glide across the line, in semitones by its end (a KO scream falls: -5).
        public float BendTo = 0f;
        public float HighPassHz = 110f, LowPassHz = 5200f;
        /// A presence peak (dB at PresenceHz): the shout's bite.
        public float PresenceDb = 4f, PresenceHz = 2200f;
        /// tanh drive (1 = gentle, 4 = shouted into a hot mic).
        public float Drive = 2.5f;
        /// A slap echo: delay and level of the first repeat (a second at twice the delay).
        public float SlapMs = 85f, SlapGain = 0.25f;
        /// A short plate: length (s) and how much of it comes back.
        public float PlateSeconds = 0.55f, PlateWet = 0.16f;
        /// The sampler (null: clean).
        public OkiSampler Crunch = OkiSampler.Cps1Voice;
        /// The rate the result is returned at.
        public int Rate = 22050;

        public VoiceChain Clone() => (VoiceChain)MemberwiseClone();

        /// A copy with changes: VoiceChain.Announcer.With(c => c.Pitch = -5).
        public VoiceChain With(Action<VoiceChain> change) { var c = Clone(); change(c); return c; }

        /// The booming arcade announcer: low, driven, a long slap and a hall-ish plate.
        public static VoiceChain Announcer => new VoiceChain
        {
            SayVoice = "Daniel", Words = 215, Pitch = -4f, Drive = 2.8f, PresenceDb = 5f,
            SlapMs = 110f, SlapGain = 0.3f, PlateSeconds = 0.8f, PlateWet = 0.2f,
            Crunch = new OkiSampler { Rate = 11025f, SourceBits = 8, PostLowPassHz = 8000f },
        };

        /// A fighter's shout: shorter room, harder drive, the CPS-1's own sample rate.
        public static VoiceChain Fighter(string sayVoice, float pitch, int words = 260) => new VoiceChain
        {
            SayVoice = sayVoice, Words = words, Pitch = pitch, Drive = 3.2f, PresenceDb = 5f,
            SlapMs = 60f, SlapGain = 0.16f, PlateSeconds = 0.35f, PlateWet = 0.1f,
            Crunch = OkiSampler.Cps1Voice,
        };
    }

    public static class Speech
    {
        /// Run `say` and return its words as mono float PCM at `rate`. With `cacheDir`, the
        /// WAV is kept there (named by a hash of voice, words-per-minute, rate and text) and
        /// reused, so a render does not depend on this machine's `say`.
        public static float[] Say(string text, string voice, int words, int rate, string cacheDir = null)
        {
            string key = Hash($"{voice}|{words}|{rate}|{text}");
            string cached = cacheDir == null ? null : Path.Combine(cacheDir, key + ".wav");
            if (cached != null && File.Exists(cached)) return Wav.Read(cached).pcm;
            string tmp = cached ?? Path.Combine(Path.GetTempPath(), "arcade-say-" + key + ".wav");
            if (cacheDir != null) Directory.CreateDirectory(cacheDir);
            var psi = new ProcessStartInfo("say") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("-v"); psi.ArgumentList.Add(voice);
            psi.ArgumentList.Add("-r"); psi.ArgumentList.Add(words.ToString());
            psi.ArgumentList.Add("-o"); psi.ArgumentList.Add(tmp);
            psi.ArgumentList.Add($"--data-format=LEI16@{rate}");
            psi.ArgumentList.Add(text);
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 || !File.Exists(tmp)) throw new InvalidOperationException($"say -v {voice} \"{text}\": {err.Trim()}");
            }
            var pcm = Wav.Read(tmp).pcm;
            if (cached == null) File.Delete(tmp);
            return pcm;
        }

        /// Say `text` and put it through the chain.
        public static float[] Render(string text, VoiceChain c, string cacheDir = null)
            => Process(Say(text, c.SayVoice, c.Words, c.Rate, cacheDir), c.Rate, c);

        /// The chain on a dry voice (mono, at `rate`; returns mono at c.Rate).
        public static float[] Process(float[] dry, int rate, VoiceChain c)
        {
            var x = Trim(dry, rate, -45f);
            if (rate != c.Rate) x = Resample(x, c.Rate / (float)rate);
            int sr = c.Rate;
            if (c.Pitch != 0f) x = Resample(x, MathF.Pow(2f, -c.Pitch / 12f));
            if (c.BendTo != 0f) x = Bend(x, 0f, c.BendTo);

            // Room for the echoes and the plate to ring.
            int pad = (int)((c.SlapMs * 2f / 1000f + c.PlateSeconds) * sr);
            var y = new float[x.Length + pad];
            var hp = Biquad.HighPass(c.HighPassHz, 0.7071f, sr);
            var pk = Biquad.Peak(c.PresenceHz, 1.1f, c.PresenceDb, sr);
            var lp = Biquad.LowPass(c.LowPassHz, 0.7071f, sr);
            for (int i = 0; i < x.Length; i++) y[i] = (float)lp.Run(pk.Run(hp.Run(x[i])));

            float peak = Analysis.Peak(y);
            if (peak > 1e-9f && c.Drive > 0f)
            {
                float norm = MathF.Tanh(c.Drive);
                for (int i = 0; i < y.Length; i++) y[i] = MathF.Tanh(y[i] / peak * c.Drive) / norm;
            }
            if (c.SlapGain > 0f)
            {
                int d = (int)(c.SlapMs / 1000f * sr);
                var z = (float[])y.Clone();
                for (int i = d; i < y.Length; i++) z[i] += y[i - d] * c.SlapGain;
                for (int i = 2 * d; i < y.Length; i++) z[i] += y[i - 2 * d] * c.SlapGain * c.SlapGain;
                y = z;
            }
            if (c.PlateWet > 0f) Plate(y, sr, c.PlateSeconds, c.PlateWet);
            if (c.Crunch != null) c.Crunch.Process(y, sr, false, 0);
            y = Trim(y, sr, -50f);
            float pk2 = Analysis.Peak(y);
            if (pk2 > 1e-9f) for (int i = 0; i < y.Length; i++) y[i] *= 0.95f / pk2;
            Master.FadeHead(y, 1, (int)(0.002f * sr));
            Master.FadeTail(y, 1, (int)(0.03f * sr));
            return y;
        }

        /// A short mono plate: Freeverb's four combs and two allpasses, the comb feedback set
        /// so the tail falls 60 dB in `seconds`.
        public static void Plate(float[] x, int sr, float seconds, float wet)
        {
            int[] combs = { 1116, 1188, 1277, 1356 }, aps = { 556, 441 };
            float sc = sr / 44100f * 0.6f;
            var cb = new float[4][]; var cp = new int[4]; var lpf = new float[4]; var fb = new float[4];
            for (int c = 0; c < 4; c++)
            {
                int n = Math.Max(8, (int)(combs[c] * sc));
                cb[c] = new float[n];
                fb[c] = MathF.Pow(0.001f, n / (seconds * sr));
            }
            var ab = new float[2][]; var ap = new int[2];
            for (int a = 0; a < 2; a++) ab[a] = new float[Math.Max(8, (int)(aps[a] * sc))];
            for (int i = 0; i < x.Length; i++)
            {
                float inp = x[i] * 0.25f, y = 0f;
                for (int c = 0; c < 4; c++)
                {
                    float o = cb[c][cp[c]];
                    lpf[c] = o * 0.7f + lpf[c] * 0.3f;
                    cb[c][cp[c]] = inp + lpf[c] * fb[c];
                    cp[c] = (cp[c] + 1) % cb[c].Length;
                    y += o;
                }
                for (int a = 0; a < 2; a++)
                {
                    float o = ab[a][ap[a]];
                    ab[a][ap[a]] = y + o * 0.5f;
                    y = o - y;
                    ap[a] = (ap[a] + 1) % ab[a].Length;
                }
                x[i] += y * wet;
            }
        }

        /// Varispeed: the pitch glides from `fromSemis` to `toSemis` across the clip (and the
        /// time stretches with it, as a slowing tape would).
        public static float[] Bend(float[] x, float fromSemis, float toSemis)
        {
            var y = new System.Collections.Generic.List<float>(x.Length * 2);
            float p = 0f;
            while (p < x.Length - 2)
            {
                float u = p / x.Length;
                int k = (int)p; float f = p - k;
                y.Add(x[k] + (x[k + 1] - x[k]) * f);
                p += MathF.Pow(2f, (fromSemis + (toSemis - fromSemis) * u) / 12f);
            }
            return y.ToArray();
        }

        /// Stretch by `factor` (2 = twice as long, an octave down), cubic interpolation.
        public static float[] Resample(float[] x, float factor)
        {
            int n = (int)(x.Length * factor);
            var y = new float[n];
            float S(int i) => i < 0 || i >= x.Length ? 0f : x[i];
            for (int i = 0; i < n; i++)
            {
                float p = i / factor;
                int k = (int)MathF.Floor(p);
                float f = p - k, a = S(k - 1), b = S(k), c = S(k + 1), d = S(k + 2);
                y[i] = b + 0.5f * f * (c - a + f * (2f * a - 5f * b + 4f * c - d + f * (3f * (b - c) + d - a)));
            }
            return y;
        }

        /// Cut silence (below `db` of the peak) from both ends, keeping 5 ms either side.
        public static float[] Trim(float[] x, int sr, float db)
        {
            float th = Analysis.Peak(x) * Dsp.Db(db);
            int a = 0, b = x.Length - 1;
            while (a < x.Length && MathF.Abs(x[a]) <= th) a++;
            while (b > a && MathF.Abs(x[b]) <= th) b--;
            int keep = sr / 200;
            a = Math.Max(0, a - keep); b = Math.Min(x.Length - 1, b + keep);
            if (b <= a) return x;
            var y = new float[b - a + 1];
            Array.Copy(x, a, y, 0, y.Length);
            return y;
        }

        private static string Hash(string s)
        {
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Substring(0, 16).ToLowerInvariant();
        }
    }
}

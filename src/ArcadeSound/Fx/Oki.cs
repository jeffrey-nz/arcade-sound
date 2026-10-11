// The OKI MSM6295 sound: why a CPS-1's voices and drums sound the way they do.
//
// Capcom's CPS-1 board (Street Fighter II, Final Fight, Strider…) played its music on a
// Yamaha YM2151 (FM, Fm.cs) and every sampled sound — the announcer, the fighters' shouts,
// most of the drums, the hits — on an OKI MSM6295: 4-bit ADPCM at about 7.6 kHz (a 1 MHz
// clock over 132), out of a 12-bit DAC with no smoothing worth the name. Three things make
// the colour, and this does all three rather than a generic "bit-crush":
//
//   1. THE RATE. Samples are taken at ~7.6 kHz (pre-filtered so the input does not alias,
//      as Capcom's samples were), so nothing much above 3.8 kHz survives…
//   2. THE CODEC. …each one coded as a 4-bit step against an adaptive step size (the
//      Dialogic/OKI ADPCM tables). Loud transients overshoot, quiet tails go granular:
//      the grit of "HADOKEN" is the codec, not the rate.
//   3. THE HOLD. The DAC holds each value until the next, so the 7.6 kHz staircase puts
//      images of the spectrum all the way up — the metallic fizz on top of the shouts —
//      tamed only by the board's output filter (PostLowPassHz).
//
// Input level is normalised into the 12-bit range first and restored after, so the crunch
// sounds the same at any bus level. `SourceBits` additionally rounds the input to 8 bits
// (most arcade samples were 8-bit before they were encoded).

using System;

namespace ArcadeSound
{
    public sealed class OkiSampler
    {
        /// The chip's sample rate: 7575 Hz (1 MHz / 132) is the CPS-1's; 6060 (1 MHz / 165)
        /// is darker; 11025 is a cleaner "late 90s" sampler.
        public float Rate = 7575f;
        /// Code through 4-bit ADPCM (false: just the rate and the hold).
        public bool Adpcm = true;
        /// Round the input to this many bits first (0 = no).
        public int SourceBits = 8;
        /// The output filter, Hz (0 = none; the raw staircase).
        public float PostLowPassHz = 9000f;
        /// How hard the input is driven into the 12-bit range (0..1 of full scale).
        public float Headroom = 0.9f;

        public static OkiSampler Cps1 => new OkiSampler();
        public static OkiSampler Cps1Voice => new OkiSampler { Rate = 7575f, PostLowPassHz = 7000f };
        public static OkiSampler Clean11k => new OkiSampler { Rate = 11025f, SourceBits = 8, PostLowPassHz = 10000f };

        private static readonly int[] Steps =
        {
            16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963,
            1060, 1166, 1282, 1411, 1552,
        };
        private static readonly int[] IndexShift = { -1, -1, -1, -1, 2, 4, 6, 8 };

        /// A one-shot through the sampler; returns a new buffer at the same rate.
        public float[] Crunch(float[] mono, int rate)
        {
            var b = (float[])mono.Clone();
            Process(b, rate, false, 0);
            return b;
        }

        /// In place, loop-aware (a loop's body is coded as heard the second time round).
        public void Process(float[] x, int srcRate, bool loop, int loopStart)
        {
            float peak = Analysis.Peak(x);
            if (peak < 1e-9f) return;
            float scale = 2047f * Headroom / peak;
            int n = x.Length;
            var y = new float[n];

            float cut = MathF.Min(Rate * 0.45f, srcRate * 0.45f);
            var pre1 = new Svf(srcRate); pre1.Set(cut, 0.54f);
            var pre2 = new Svf(srcRate); pre2.Set(cut, 1.31f);
            float step = Rate / srcRate, phase = 1f, held = 0f;
            int signal = 0, index = 0;
            float bitQ = SourceBits > 0 ? 2048f / (1 << (SourceBits - 1)) : 0f;

            Mix.Stream(n, loop, loopStart, i =>
            {
                float v = pre2.Low(pre1.Low(x[i] * scale));
                phase += step;
                if (phase >= 1f)
                {
                    phase -= 1f;
                    if (bitQ > 0f) v = MathF.Round(v / bitQ) * bitQ;
                    if (Adpcm)
                    {
                        int s = Math.Clamp((int)MathF.Round(v), -2048, 2047);
                        int st = Steps[index], diff = s - signal, nib = 0;
                        if (diff < 0) { nib = 8; diff = -diff; }
                        if (diff >= st) { nib |= 4; diff -= st; }
                        if (diff >= st >> 1) { nib |= 2; diff -= st >> 1; }
                        if (diff >= st >> 2) nib |= 1;
                        // Decode exactly as the chip does.
                        int d = st >> 3;
                        if ((nib & 1) != 0) d += st >> 2;
                        if ((nib & 2) != 0) d += st >> 1;
                        if ((nib & 4) != 0) d += st;
                        signal = Math.Clamp((nib & 8) != 0 ? signal - d : signal + d, -2048, 2047);
                        index = Math.Clamp(index + IndexShift[nib & 7], 0, Steps.Length - 1);
                        held = signal;
                    }
                    else held = v;
                }
                y[i] = held;
            });

            if (PostLowPassHz > 0f)
            {
                var p1 = new Svf(srcRate); p1.Set(PostLowPassHz, 0.7071f);
                var z = new float[n];
                Mix.Stream(n, loop, loopStart, i => z[i] = p1.Low(y[i]));
                y = z;
            }
            for (int i = 0; i < n; i++) x[i] = y[i] / scale;
        }
    }
}

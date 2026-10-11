// Oscillators and filters: the arithmetic every voice is built from.
//
// From pickle-park's Band.cs (PolyBLEP saw and pulse, the Simper state-variable filter),
// with the sample rate made a parameter instead of a constant so one engine serves a 24 kHz
// phone game and a 32 kHz arcade one. At 24 kHz every result is bit-identical to the old
// constant-rate code.

using System;

namespace ArcadeSound
{
    public static class Dsp
    {
        public const float TwoPi = 2f * MathF.PI;

        public static float Hz(int midi) => 440f * MathF.Pow(2f, (midi - 69) / 12f);
        public static float Hz(float midi) => 440f * MathF.Pow(2f, (midi - 69f) / 12f);

        /// PolyBLEP: the correction that stops a naive saw or square aliasing.
        public static float Blep(float t, float dt)
        {
            if (t < dt) { t /= dt; return t + t - t * t - 1f; }
            if (t > 1f - dt) { t = (t - 1f) / dt; return t * t + t + t + 1f; }
            return 0f;
        }

        public static float Saw(float ph, float dt) => 2f * ph - 1f - Blep(ph, dt);

        public static float Pulse(float ph, float dt, float w)
        {
            float v = ph < w ? 1f : -1f;
            return v + Blep(ph, dt) - Blep((ph + 1f - w) % 1f, dt);
        }

        public static float Tri(float ph) => 1f - 4f * MathF.Abs(ph - 0.5f);

        /// 0..1 ramp from `start` over `len` seconds (vibrato that arrives once a note is held).
        public static float Ramp(float t, float start, float len) => MathF.Min(1f, MathF.Max(0f, (t - start) / len));

        public static float Db(float db) => MathF.Pow(10f, db / 20f);
        public static float ToDb(float amp) => 20f * MathF.Log10(MathF.Max(1e-9f, amp));
    }

    /// A resonant state-variable filter (the Simper/Cytomic form): stable at any cutoff.
    public struct Svf
    {
        float ic1, ic2, a1, a2, a3;
        readonly int sr;

        public Svf(int rate) { sr = rate; ic1 = ic2 = a1 = a2 = a3 = 0f; }

        public void Set(float cutoff, float q)
        {
            float g = MathF.Tan(MathF.PI * MathF.Min(cutoff, sr * 0.45f) / sr), k = 1f / q;
            a1 = 1f / (1f + g * (g + k)); a2 = g * a1; a3 = g * a2;
        }

        public float Low(float x)
        {
            float v3 = x - ic2, v1 = a1 * ic1 + a2 * v3, v2 = ic2 + a2 * ic1 + a3 * v3;
            ic1 = 2f * v1 - ic1; ic2 = 2f * v2 - ic2;
            return v2;
        }

        public float Band(float x)
        {
            float v3 = x - ic2, v1 = a1 * ic1 + a2 * v3, v2 = ic2 + a2 * ic1 + a3 * v3;
            ic1 = 2f * v1 - ic1; ic2 = 2f * v2 - ic2;
            return v1;
        }

        public float High(float x, float q)
        {
            float v3 = x - ic2, v1 = a1 * ic1 + a2 * v3, v2 = ic2 + a2 * ic1 + a3 * v3;
            ic1 = 2f * v1 - ic1; ic2 = 2f * v2 - ic2;
            return x - v1 / q - v2;
        }
    }

    /// A direct-form-I biquad (RBJ cookbook shapes, and whatever coefficients a caller sets).
    public struct Biquad
    {
        public double B0, B1, B2, A1, A2;
        double x1, x2, y1, y2;

        public double Run(double x)
        {
            double y = B0 * x + B1 * x1 + B2 * x2 - A1 * y1 - A2 * y2;
            x2 = x1; x1 = x; y2 = y1; y1 = y;
            return y;
        }

        public static Biquad LowPass(float hz, float q, int rate) => Rbj(0, hz, q, rate, 0);
        public static Biquad HighPass(float hz, float q, int rate) => Rbj(1, hz, q, rate, 0);
        public static Biquad Peak(float hz, float q, float db, int rate) => Rbj(2, hz, q, rate, db);

        private static Biquad Rbj(int kind, float hz, float q, int rate, float db)
        {
            double w = 2 * Math.PI * Math.Min(hz, rate * 0.45) / rate, c = Math.Cos(w), s = Math.Sin(w), al = s / (2 * q);
            double b0, b1, b2, a0, a1, a2;
            if (kind == 0) { b0 = (1 - c) / 2; b1 = 1 - c; b2 = b0; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; }
            else if (kind == 1) { b0 = (1 + c) / 2; b1 = -(1 + c); b2 = b0; a0 = 1 + al; a1 = -2 * c; a2 = 1 - al; }
            else
            {
                double A = Math.Pow(10, db / 40);
                b0 = 1 + al * A; b1 = -2 * c; b2 = 1 - al * A; a0 = 1 + al / A; a1 = -2 * c; a2 = 1 - al / A;
            }
            return new Biquad { B0 = b0 / a0, B1 = b1 / a0, B2 = b2 / a0, A1 = a1 / a0, A2 = a2 / a0 };
        }
    }
}

// The band's instruments: leads, keys, pads, plucks, brass and basses.
//
// From pickle-park's Band.cs (tools/sound), moved here whole: the same voices, the same
// arithmetic, with the sample rate taken from the Mix rather than a constant (so at 24 kHz
// every sample is what pickle-park rendered) and PicklePark.Sim's Rng replaced by this
// engine's identical one. See docs/ENGINE.md, "The band".

using System;
using System.Collections.Generic;

namespace ArcadeSound
{
    public static partial class Band
    {
        private static float Hz(int midi) => Dsp.Hz(midi);
        private static float Saw(float ph, float dt) => Dsp.Saw(ph, dt);
        private static float Pulse(float ph, float dt, float w) => Dsp.Pulse(ph, dt, w);

        // ── THE VOICES ───────────────────────────────────────────────────────────────

        public static void Note(Mix m, Voice v, float at, float dur, int midi, float gain, float pan, float send)
        {
            switch (v)
            {
                case Voice.SquareLead: SquareLead(m, at, dur, midi, gain * 0.9f, pan, send); break;
                case Voice.SteelDrum: SteelDrum(m, at, midi, gain * 1.1f, pan + 0.1f, send + 0.1f); break;
                case Voice.Marimba: Marimba(m, at, midi, gain, pan, send); break;
                case Voice.Bells: Bell(m, at, midi, gain * 0.9f, pan, send + 0.15f); break;
                case Voice.EPiano: EPiano(m, at, dur, midi, gain, pan, send, false); break;
                case Voice.Banjo: Banjo(m, at, midi, gain * 1.1f, pan - 0.15f, send); break;
                case Voice.Fiddle: Fiddle(m, at, dur, midi, gain, pan + 0.1f, send + 0.05f); break;
                case Voice.Acoustic: Acoustic(m, at, midi, gain, pan, send); break;
                case Voice.Chip: Chip(m, at, dur, midi, gain * 0.8f, pan, send * 0.4f); break;
                case Voice.Muted: Muted(m, at, dur, midi, gain, pan, send + 0.05f); break;
                case Voice.Vibes: Vibes(m, at, midi, gain, pan, send + 0.1f); break;
                case Voice.Cornet: Cornet(m, at, dur, midi, gain, pan, send); break;
                case Voice.LoKeys: LoKeys(m, at, dur, midi, gain, pan, send, false); break;
                default: SynthBrass(m, at, dur, midi, gain, pan, send); break;
            }
        }

        public static void PlayChord(Mix m, Voice v, float at, float dur, int[] midis, float gain, float pan, float send, bool pad = false)
        {
            switch (v)
            {
                case Voice.Guitar: Guitar(m, at, dur, midis, gain, send); return;
                case Voice.OrchHit: OrchHit(m, at, dur, midis, gain); return;
                // Chord notes spread across the stereo field, low left to high right: a pad
                // with every note in the middle is a mono pad however it is panned.
                case Voice.Strings: for (int i = 0; i < midis.Length; i++) Strings(m, at, dur, midis[i], gain, pan + Spread(i, midis.Length), send); return;
                case Voice.Organ: for (int i = 0; i < midis.Length; i++) Organ(m, at, dur, midis[i], gain, pan + Spread(i, midis.Length), send, pad); return;
                case Voice.EPiano: for (int i = 0; i < midis.Length; i++) EPiano(m, at, dur, midis[i], gain, pan + Spread(i, midis.Length), send, pad); return;
                case Voice.LoKeys: for (int i = 0; i < midis.Length; i++) LoKeys(m, at + i * 0.012f, dur, midis[i], gain, pan + Spread(i, midis.Length), send, pad); return;
                // A strum: the strings a few milliseconds apart, low to high.
                case Voice.Acoustic: for (int i = 0; i < midis.Length; i++) Acoustic(m, at + i * 0.009f, midis[i], gain, pan - 0.3f + Spread(i, midis.Length) * 0.5f, send); return;
                case Voice.Cornet: for (int i = 0; i < midis.Length; i++) Cornet(m, at, dur, midis[i], gain * 0.8f, pan + 0.35f + Spread(i, midis.Length) * 0.4f, send); return;
                default: foreach (int x in midis) Note(m, v, at, dur, x, gain, pan, send); return;
            }
        }

        public static float Spread(int i, int n) => n <= 1 ? 0f : (i / (float)(n - 1) - 0.5f) * 0.9f;

        /// Three detuned band-limited saws through a resonant low-pass whose cutoff leaps on
        /// the attack and settles — the "blat" of synth brass — plus vibrato after 150 ms.
        public static void SynthBrass(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            const float Rel = 0.08f;
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + Rel) * m.Rate);
            float p0 = 0f, p1 = 0.33f, p2 = 0.66f;
            var f = new Svf(m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < 0.018f ? t / 0.018f : t < dur ? 0.78f + 0.22f * MathF.Exp(-(t - 0.018f) * 8f)
                          : 0.78f * MathF.Exp(-(t - dur) / Rel * 3f);
                float vib = 1f + 0.005f * MathF.Sin(2f * MathF.PI * 5.5f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.15f) / 0.12f));
                if ((i & 15) == 0)
                    f.Set(hz * (2.2f + 7f * MathF.Exp(-t * 14f) + 1.4f * MathF.Min(1f, t / 0.03f)), 1.4f);
                float d0 = hz * vib / m.Rate, d1 = d0 * 1.004f, d2 = d0 * 0.996f;
                p0 = (p0 + d0) % 1f; p1 = (p1 + d1) % 1f; p2 = (p2 + d2) % 1f;
                float x = (Saw(p0, d0) + Saw(p1, d1) + Saw(p2, d2)) / 3f;
                m.Add(start + i, f.Low(x) * env * gain, pan, send);
            }
        }

        /// A pulse wave with vibrato and a little filter: the lead a sports game shouts in.
        public static void SquareLead(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            const float Rel = 0.06f;
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + Rel) * m.Rate);
            float ph = 0f;
            var f = new Svf(m.Rate); f.Set(hz * 6f, 0.9f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < 0.01f ? t / 0.01f : t < dur ? 0.85f : 0.85f * MathF.Exp(-(t - dur) / Rel * 3f);
                float vib = 1f + 0.006f * MathF.Sin(2f * MathF.PI * 6f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.12f) / 0.1f));
                float dt = hz * vib / m.Rate;
                ph = (ph + dt) % 1f;
                float w = 0.35f + 0.1f * MathF.Sin(2f * MathF.PI * 0.8f * t);     // slow PWM
                m.Add(start + i, f.Low(Pulse(ph, dt, w)) * env * gain * 0.7f, pan, send);
            }
        }

        /// Steel drum: a few tuned partials with a pitch blip down on the strike.
        public static void SteelDrum(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(0.8f * m.Rate);
            float[] ratio = { 1f, 2f, 3.01f, 4.02f }, amp = { 1f, 0.55f, 0.28f, 0.16f }, dec = { 3.5f, 5f, 8f, 11f };
            var ph = new float[4];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float blip = 1f + 0.025f * MathF.Exp(-t * 60f);
                float s = 0f;
                for (int k = 0; k < 4; k++)
                {
                    ph[k] = (ph[k] + hz * ratio[k] * blip / m.Rate) % 1f;
                    s += MathF.Sin(2f * MathF.PI * ph[k]) * amp[k] * MathF.Exp(-t * dec[k]);
                }
                m.Add(start + i, s * MathF.Min(1f, t / 0.002f) * gain * 0.7f, pan, send);
            }
        }

        public static void Marimba(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(0.6f * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t;
                float s = MathF.Sin(w) * MathF.Exp(-t * 6.5f) + 0.35f * MathF.Sin(4f * w) * MathF.Exp(-t * 30f);
                m.Add(start + i, s * MathF.Min(1f, t / 0.002f) * gain, pan, send);
            }
        }

        public static void Bell(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(0.9f * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float s = MathF.Sin(2f * MathF.PI * hz * t) + 0.35f * MathF.Sin(2f * MathF.PI * hz * 2.76f * t) * MathF.Exp(-t * 7f);
                m.Add(start + i, s * MathF.Min(1f, t / 0.003f) * MathF.Exp(-t * 4.2f) * gain, pan, send);
            }
        }

        /// FM electric piano: a 1:1 carrier/modulator whose brightness decays, plus a faint
        /// 14:1 "tine".
        public static void EPiano(Mix m, float at, float dur, int midi, float gain, float pan, float send, bool pad)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.25f) * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t;
                float idx = 1.8f * MathF.Exp(-t * 7f) + 0.35f;
                float env = MathF.Min(1f, t / 0.003f) * MathF.Exp(-t * 1.8f) * (t < dur ? 1f : MathF.Exp(-(t - dur) * 14f));
                float s = MathF.Sin(w + idx * MathF.Sin(w)) + 0.18f * MathF.Sin(14f * w) * MathF.Exp(-t * 25f);
                m.Add(start + i, s * env * gain, pan, send, pad);
            }
        }

        public static void Organ(Mix m, float at, float dur, int midi, float gain, float pan, float send, bool pad)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.03f) * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t;
                float env = MathF.Min(1f, t / 0.006f) * (t < dur ? 1f : MathF.Exp(-(t - dur) * 60f));
                float trem = 1f + 0.08f * MathF.Sin(2f * MathF.PI * 6.2f * t);
                float s = MathF.Sin(w) + 0.6f * MathF.Sin(2f * w) + 0.35f * MathF.Sin(3f * w) + 0.28f * MathF.Sin(4f * w);
                m.Add(start + i, s * env * trem * gain, pan, send, pad);
            }
        }

        /// Five detuned saws, a slow attack, a low-pass: warm strings. Always on the pad bus.
        public static void Strings(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.3f) * m.Rate);
            var ph = new float[5];
            float[] det = { 1f, 1.0035f, 0.9965f, 1.007f, 0.993f };
            for (int k = 0; k < 5; k++) ph[k] = k * 0.19f;
            var f = new Svf(m.Rate); f.Set(2200f, 0.7f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = MathF.Min(1f, t / 0.25f) * (t < dur ? 1f : MathF.Exp(-(t - dur) * 8f));
                float s = 0f;
                for (int k = 0; k < 5; k++) { float dt = hz * det[k] / m.Rate; ph[k] = (ph[k] + dt) % 1f; s += Saw(ph[k], dt); }
                m.Add(start + i, f.Low(s / 5f) * env * gain, pan, send + 0.1f, pad: true);
            }
        }

        /// Power chords through a waveshaper and a filter: the rock guitar, double-tracked
        /// (a slightly late copy on the other side), which is what makes a guitar wide.
        public static void Guitar(Mix m, float at, float dur, int[] midis, float gain, float send)
        {
            int start = (int)(at * m.Rate), len = (int)((dur + 0.05f) * m.Rate);
            int late = (int)(0.011f * m.Rate);
            var ph = new float[midis.Length];
            var f = new Svf(m.Rate); f.Set(2800f, 0.8f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, s = 0f;
                for (int k = 0; k < midis.Length; k++)
                {
                    float dt = Hz(midis[k]) * (1f + 0.002f * k) / m.Rate;
                    ph[k] = (ph[k] + dt) % 1f;
                    s += Saw(ph[k], dt);
                }
                float env = MathF.Min(1f, t / 0.004f) * (t < dur ? 0.9f + 0.1f * MathF.Exp(-t * 6f) : MathF.Exp(-(t - dur) * 40f));
                float y = f.Low(MathF.Tanh(s * 2.6f)) * env * gain;
                m.Add(start + i, y, -0.55f, send);
                m.Add(start + i + late, y * 0.85f, 0.55f, 0f);
            }
        }

        /// The orchestra hit: a stacked, detuned chord across three octaves with a noise
        /// burst, gone in a quarter of a second.
        public static void OrchHit(Mix m, float at, float dur, int[] midis, float gain)
        {
            int start = (int)(at * m.Rate), len = (int)(MathF.Min(dur, 0.45f) * m.Rate);
            var list = new List<int>();
            foreach (int x in midis) { list.Add(x - 12); list.Add(x); list.Add(x + 12); }
            var ph = new float[list.Count];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, s = 0f;
                for (int k = 0; k < list.Count; k++)
                {
                    float dt = Hz(list[k]) * (1f + 0.003f * (k % 3 - 1)) / m.Rate;
                    ph[k] = (ph[k] + dt) % 1f;
                    s += Saw(ph[k], dt);
                }
                float env = MathF.Min(1f, t / 0.003f) * MathF.Exp(-t * 9f);
                float noise = (m.Rng.Value * 2f - 1f) * MathF.Exp(-t * 40f);
                float y = (s / list.Count * 1.6f + noise * 0.4f) * env * gain * 3f;
                m.Add(start + i, y * 0.6f, -0.6f, 0.35f);
                m.Add(start + i + (int)(0.007f * m.Rate), y * 0.6f, 0.6f, 0f);
            }
        }

        // ── THE OTHER BANDS (round six) ────────────────────────────────────────────────
        //
        // A string band, a chip, a jazz combo, a brass band and a dusty piano. Built the same
        // way as the rest: oscillators, noise and a filter, every one deterministic.

        /// A banjo: a bright pluck whose upper partials die first, a nasal middle (the drum
        /// head), and the plink of the pick.
        public static void Banjo(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(0.55f * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t, s = 0f;
                for (int k = 1; k <= 6; k++)
                {
                    float amp = (k == 2 || k == 3 ? 0.9f : 1f) / MathF.Pow(k, 0.6f);
                    if (k * hz > m.Rate * 0.45f) break;
                    s += MathF.Sin(k * w) * amp * MathF.Exp(-t * (5f + 5f * k));
                }
                float pick = (m.Rng.Value * 2f - 1f) * MathF.Exp(-t * 500f) * 0.5f;
                m.Add(start + i, (s * 0.45f + pick) * MathF.Min(1f, t / 0.0008f) * gain, pan, send);
            }
        }

        /// A steel-string guitar: a softer pluck that rings, for strums.
        public static void Acoustic(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(0.5f * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t, s = 0f;
                for (int k = 1; k <= 5; k++)
                {
                    if (k * hz > m.Rate * 0.45f) break;
                    s += MathF.Sin(k * w) / k * MathF.Exp(-t * (6f + 3f * k));
                }
                m.Add(start + i, s * MathF.Min(1f, t / 0.002f) * gain * 0.9f, pan, send);
            }
        }

        /// A fiddle: a bowed saw through the violin's body (two resonances), the bow's rasp
        /// on the attack, and vibrato that arrives once the note is held.
        public static void Fiddle(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            const float Rel = 0.07f;
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + Rel) * m.Rate);
            float ph = 0f;
            var body1 = new Svf(m.Rate); body1.Set(620f, 1.4f);
            var body2 = new Svf(m.Rate); body2.Set(2900f, 1.8f);
            var top = new Svf(m.Rate); top.Set(5200f, 0.7f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < 0.03f ? t / 0.03f : t < dur ? 0.85f + 0.15f * MathF.Exp(-(t - 0.03f) * 10f)
                          : 0.85f * MathF.Exp(-(t - dur) / Rel * 3f);
                float vib = 1f + 0.007f * MathF.Sin(2f * MathF.PI * 5.8f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.12f) / 0.1f));
                float dt = hz * vib / m.Rate;
                ph = (ph + dt) % 1f;
                float x = Saw(ph, dt) + (m.Rng.Value * 2f - 1f) * (0.12f + 0.5f * MathF.Exp(-t * 40f));
                float y = top.Low(body1.Band(x) * 1.2f + body2.Band(x) * 0.8f + x * 0.25f);
                m.Add(start + i, y * env * gain * 0.85f, pan, send);
            }
        }

        /// A chip's pulse channel: a 25% pulse, its volume in sixteen steps (4-bit), a little
        /// vibrato late in a long note. No filter: the edge is the sound.
        public static void Chip(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.02f) * m.Rate);
            float ph = 0f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < dur ? MathF.Max(0.55f, 1f - t * 1.4f) : MathF.Max(0f, 0.55f - (t - dur) * 30f);
                env = MathF.Floor(env * 15f) / 15f * MathF.Min(1f, t / 0.0015f);   // no click on the strike
                float vib = 1f + 0.008f * MathF.Sin(2f * MathF.PI * 6f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.2f) / 0.1f));
                float dt = hz * vib / m.Rate;
                ph = (ph + dt) % 1f;
                m.Add(start + i, Pulse(ph, dt, 0.25f) * env * gain * 0.55f, pan, send);
            }
        }

        /// A trumpet in a Harmon mute: a buzzing saw squeezed through a narrow band, the
        /// scoop up into the note, a late vibrato. The sound of a city at night.
        public static void Muted(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            const float Rel = 0.06f;
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + Rel) * m.Rate);
            float ph = 0f;
            var mute = new Svf(m.Rate); mute.Set(MathF.Min(hz * 3.2f, 3200f), 2.6f);
            var hi = new Svf(m.Rate); hi.Set(1700f, 0.8f);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < 0.035f ? t / 0.035f : t < dur ? 0.8f + 0.2f * MathF.Exp(-(t - 0.035f) * 9f)
                          : 0.8f * MathF.Exp(-(t - dur) / Rel * 3f);
                float scoop = 1f - 0.03f * MathF.Exp(-t * 30f);
                float vib = 1f + 0.006f * MathF.Sin(2f * MathF.PI * 5.2f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.18f) / 0.12f));
                float dt = hz * scoop * vib / m.Rate;
                ph = (ph + dt) % 1f;
                float x = Saw(ph, dt);
                float y = mute.Band(x) * 1.6f + hi.Band(x) * 0.5f;
                m.Add(start + i, y * env * gain * 0.9f, pan, send);
            }
        }

        /// A vibraphone: a struck bar's sine and its overtone, ringing long, its motor
        /// turning the volume up and down.
        public static void Vibes(Mix m, float at, int midi, float gain, float pan, float send)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)(1.3f * m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate, w = 2f * MathF.PI * hz * t;
                float motor = 1f - 0.28f * (0.5f + 0.5f * MathF.Sin(2f * MathF.PI * 5.5f * t));
                float s = MathF.Sin(w) * MathF.Exp(-t * 2.4f) + 0.3f * MathF.Sin(4f * w) * MathF.Exp(-t * 18f);
                m.Add(start + i, s * MathF.Min(1f, t / 0.002f) * motor * gain, pan, send);
            }
        }

        /// A cornet in a brass band: a warmer brass than the synth's, one saw and a breath,
        /// the filter opening with the breath rather than leaping.
        public static void Cornet(Mix m, float at, float dur, int midi, float gain, float pan, float send)
        {
            const float Rel = 0.07f;
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + Rel) * m.Rate);
            float ph = 0f, p2 = 0.5f;
            var f = new Svf(m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float env = t < 0.025f ? t / 0.025f : t < dur ? 0.82f + 0.18f * MathF.Exp(-(t - 0.025f) * 7f)
                          : 0.82f * MathF.Exp(-(t - dur) / Rel * 3f);
                if ((i & 15) == 0) f.Set(hz * (1.8f + 3.2f * MathF.Min(1f, t / 0.04f) * (0.7f + 0.3f * MathF.Exp(-t * 6f))), 1.1f);
                float vib = 1f + 0.004f * MathF.Sin(2f * MathF.PI * 5.4f * t) * MathF.Min(1f, MathF.Max(0f, (t - 0.2f) / 0.15f));
                float d0 = hz * vib / m.Rate, d1 = d0 * 1.0025f;
                ph = (ph + d0) % 1f; p2 = (p2 + d1) % 1f;
                float x = (Saw(ph, d0) + Saw(p2, d1)) * 0.5f + (m.Rng.Value * 2f - 1f) * 0.05f * MathF.Exp(-t * 20f);
                m.Add(start + i, f.Low(x) * env * gain * 1.1f, pan, send);
            }
        }

        /// The electric piano, dusty: rolled off at the top, its pitch wandering a hair as a
        /// tired tape does, and a little saturated.
        public static void LoKeys(Mix m, float at, float dur, int midi, float gain, float pan, float send, bool pad)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.35f) * m.Rate);
            float ph = 0f;
            var lp = new Svf(m.Rate); lp.Set(2000f, 0.7f);
            float wow = 1f, idx = 1.35f, decay = 1f;
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                if ((i & 31) == 0)
                {
                    float abs = at + t;
                    wow = 1f + 0.0035f * MathF.Sin(2f * MathF.PI * 0.55f * abs) + 0.0012f * MathF.Sin(2f * MathF.PI * 3.1f * abs);
                    idx = 1.1f * MathF.Exp(-t * 5f) + 0.25f;
                    decay = MathF.Exp(-t * 1.3f) * (t < dur ? 1f : MathF.Exp(-(t - dur) * 8f));
                }
                ph = (ph + hz * wow / m.Rate) % 1f;
                float w = 2f * MathF.PI * ph;
                float env = MathF.Min(1f, t / 0.006f) * decay;
                float x = lp.Low(MathF.Sin(w + idx * MathF.Sin(w))) * 1.6f;
                x = x / (1f + MathF.Abs(x) * 0.6f);                          // a tape's soft knee
                m.Add(start + i, x * env * gain, pan, send, pad);
            }
        }


        // ── BASS ─────────────────────────────────────────────────────────────────────

        /// A bass note E2..D#3: low enough to be bass, high enough that a phone speaker —
        /// which has nothing below about 80 Hz — still plays it.
        public static int BassMidi(int pc) => 40 + ((pc - 4 + 12) % 12);

        public static void BassNote(Mix m, BassVoice v, float at, float dur, int midi, float gain, bool pop = false)
        {
            float hz = Hz(midi);
            int start = (int)(at * m.Rate), len = (int)((dur + 0.04f) * m.Rate);
            float ph = 0f;
            var f = new Svf(m.Rate);
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)m.Rate;
                float gate = t < dur ? 1f : MathF.Exp(-(t - dur) * 50f);
                float s;
                float w = 2f * MathF.PI * hz * t;
                switch (v)
                {
                    case BassVoice.Synth:
                    {
                        if ((i & 15) == 0) f.Set(hz * (2.5f + 9f * MathF.Exp(-t * 18f)), 1.6f);
                        float dt = hz / m.Rate; ph = (ph + dt) % 1f;
                        s = f.Low(Saw(ph, dt)) * MathF.Min(1f, t / 0.003f) * MathF.Exp(-t / 0.6f);
                        break;
                    }
                    case BassVoice.Slap:
                        s = (MathF.Sin(w) + 0.5f * MathF.Sin(2f * w) + 0.3f * MathF.Sin(3f * w) * MathF.Exp(-t * 20f))
                            * MathF.Min(1f, t / 0.002f) * MathF.Exp(-t / 0.35f);
                        // The thumb: a bright click on the attack; the pop: an octave snap.
                        s += (m.Rng.Value * 2f - 1f) * MathF.Exp(-t * 300f) * 0.6f;
                        if (pop) s += MathF.Sin(2f * w) * MathF.Exp(-t * 18f) * 0.7f;
                        break;
                    case BassVoice.Upright:
                    {
                        // A plucked upright: the string's note settling from a hair sharp, a
                        // woody thump on the attack, a quicker decay than a bass guitar.
                        float bend = 1f + 0.012f * MathF.Exp(-t * 40f);
                        ph = (ph + hz * bend / m.Rate) % 1f;
                        float wu = 2f * MathF.PI * ph;
                        s = (MathF.Sin(wu) + 0.35f * MathF.Sin(2f * wu) + 0.12f * MathF.Sin(3f * wu) * MathF.Exp(-t * 12f))
                            * MathF.Min(1f, t / 0.003f) * MathF.Exp(-t / 0.32f);
                        s += MathF.Sin(2f * MathF.PI * 95f * t) * MathF.Exp(-t * 60f) * 0.5f;
                        break;
                    }
                    case BassVoice.Tuba:
                    {
                        // The oom: a round brass note, its edge opening as it is blown, and a
                        // breath before it.
                        if ((i & 15) == 0) f.Set(hz * (2.2f + 1.6f * MathF.Min(1f, t / 0.05f) * MathF.Exp(-t * 3f)), 0.9f);
                        float dt = hz / m.Rate; ph = (ph + dt) % 1f;
                        s = f.Low(Saw(ph, dt)) * MathF.Min(1f, t / 0.025f) * (0.75f + 0.25f * MathF.Exp(-t * 5f)) * 1.3f;
                        s += (m.Rng.Value * 2f - 1f) * MathF.Exp(-t * 80f) * 0.12f;
                        break;
                    }
                    case BassVoice.Chip:
                    {
                        // The NES's triangle: sixteen steps of it, no volume to speak of.
                        ph = (ph + hz / m.Rate) % 1f;
                        float tri = 1f - 4f * MathF.Abs(ph - 0.5f);
                        s = MathF.Round(tri * 7.5f) / 7.5f * 0.9f;
                        break;
                    }
                    default:
                        s = (MathF.Sin(w) + 0.45f * MathF.Sin(2f * w) + 0.18f * MathF.Sin(3f * w))
                            * MathF.Min(1f, t / 0.004f) * MathF.Exp(-t / 0.42f);
                        break;
                }
                m.Add(start + i, s * gate * gain, 0f, 0.02f);
            }
        }
    }
}

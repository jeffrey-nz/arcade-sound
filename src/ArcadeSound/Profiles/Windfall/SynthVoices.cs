// arcade-sound profile Windfall (Peg Drop / Windfall's four-voice xylophone bank, Moo Mash's
// older sibling). Moved from pegdrop-godot tools/sound/ (d85c617), which had it from the Unity
// game (~/pegdrop Assets/Scripts/Score at the tag unity-final). The arithmetic is the fork's,
// on the Unity shim (Profiles/Unity), and renders bit-identical to it (docs/ENGINE.md,
// "Profiles"). One change besides the namespace: the Master voicing (Timbre) is a PARAMETER
// of Render and RenderNotes, not the mutable static SynthVoices.Voicing it was, so renders in
// different voicings can run in parallel.

namespace ArcadeSound.Profiles.Windfall
{
    using ArcadeSound.Profiles.Unity;

    /// THE SYNTH BANK — four voices, written here rather than in the engine.
    ///
    /// ── WHY NOT USE SfxMusicDSP'S EXISTING GENERATORS ───────────────────────────────────
    ///
    /// It has a math-synth path with a generator per InstrumentType, and none of them is a
    /// synth. GeneratePiano, GenerateBanjo, GenerateFiddle and the rest are physical-model
    /// APPROXIMATIONS OF ACOUSTIC INSTRUMENTS — they exist so a bank with a missing sample
    /// still makes a plausible noise, and the class says so: "the math synth is a different
    /// instrument", strict mode exists to stop one bar of a phrase being played by a sampled
    /// fiddle and the next by a sine approximation of one.
    ///
    /// Swapping the piano for its own math approximation would therefore not be a synth
    /// score. It would be the same score played by a worse piano.
    ///
    /// ── AND WHY NOT ADD THEM TO THE ENGINE ──────────────────────────────────────────────
    ///
    /// Assets/ProcMusic is a vendored copy of ~/procmusic-dashboard/Editor, shared with
    /// another project; CLAUDE.md requires changes there to be ported upstream. A new
    /// InstrumentType is a change to a shared enum for one game's art direction. These voices
    /// are MooMash's, so they live in MooMash.
    ///
    /// ── ADDITIVE, NOT SUBTRACTIVE ───────────────────────────────────────────────────────
    ///
    /// The obvious way to build a saw is to ramp a phase from -1 to 1, and at 44.1 kHz that
    /// aliases badly: a naive saw at MIDI 84 (1046 Hz) folds every harmonic above 22 kHz back
    /// down into the audible range as inharmonic tones. Offline rendering has no real-time
    /// budget to respect, so each voice is summed from harmonics that STOP below Nyquist
    /// instead. Band-limited by construction, no filter needed, and the harmonic weights are
    /// where the timbre actually lives.
    ///
    /// Everything here is deterministic — no Random anywhere — because two renders of the
    /// same score must be the same bytes or a music change cannot be reviewed as a diff.
    public static class SynthVoices
    {
        /// THE RATE IS SETTABLE BECAUSE THIS BANK NOW HAS TWO CALLERS AT TWO RATES.
        ///
        /// It lived under Assets/Editor and rendered WAVs at 44.1 kHz for the offline score.
        /// The game synthesises the same voices AT RUNTIME (see MooMash.Audio.ScoreSynth) at
        /// 22,050 Hz, because a rendered piece is the largest single allocation the game
        /// makes and doubling the rate halves how many fit in the budget. Each caller sets
        /// this before rendering; the anti-alias rule below reads it, so a partial that will
        /// not fit under the chosen Nyquist is dropped rather than folded back as a whine.
        public static int SampleRate = 44100;

        //[[ PEGDROP DIVERGENCE — THE ONLY ONE IN THIS FOLDER. Keep it small and fenced.
        //
        //   The header note says these files are a VERBATIM port of MooMash's audio so a fix
        //   in either game can be carried across by diffing. This block breaks that on purpose
        //   and is written to cost as little of it as possible: one struct, one parameter,
        //   and four one-line multiplications at the points marked "timbre". Everything else
        //   is untouched, so a diff against MooMash still shows only this.
        //
        //   WHY IT IS HERE AND NOT OUTSIDE. Each Master needed its own instruments, and an
        //   instrument IS these numbers — the brightness its partials survive to, how fast
        //   they damp, how it attacks and how wide it sits. Shaping the finished audio with a
        //   filter instead would have been an EQ on one instrument, not five instruments.
        //
        //   MooMash solved the same problem later with a 13-patch bank and named Ensembles;
        //   if this ever needs that much, take THAT rather than growing this.
        public struct Timbre
        {
            public float Bright;   // x cutoff — how much of the strike survives
            public float Damp;     // x damping — how fast the upper partials let go
            public float Attack;   // x attack — struck (fast) through breathed (slow)
            public float Decay;    // x decay — dry knock through long ring
            public float Detune;   // cents of spread — 0 is one bar, more is a chorus
            public static Timbre Default => new Timbre { Bright = 1f, Damp = 1f, Attack = 1f, Decay = 1f, Detune = 0f };
        }

        // The voicing was a static here (`public static Timbre Voicing`), set per piece by
        // RuntimeScore; the offline tool had to render voice by voice around it. In arcade-sound
        // it is the `timbre` argument of Render (and ScoreSynth.RenderNotes), read at the same
        // four points with the same multiplications, so the samples are unchanged and two
        // voicings can render at once.

        /// Which staff is playing. The four map onto the transcriptions' four voices, and
        /// each is shaped for the job that staff actually does rather than being one patch at
        /// four pitches — a pad that attacks like a lead is just a loud lead.
        public enum Voice
        {
            /// The tune, as a toy keyboard — a square wave with a fast attack and no
            /// pretensions. It cuts through everything, which a melody in a busy game has to.
            Lead,
            /// The inner parts, as a marimba. This used to be a slow warm PAD, and a pad is
            /// the single least silly sound available: it sustains, it swells, it takes a
            /// fifth of a second to arrive, and all three of those read as serious. Struck
            /// wood instead — short, bouncy, and the reason the score now sounds like a toy
            /// box rather than an ambient record.
            Comp,
            /// The bass, as a rubber ball. Round, short, with a pitch blip on the attack.
            Bass,
            /// The second bass staff, as a woodblock. Inharmonic and percussive: a knock
            /// under a tune, which is comedy timing.
            Pluck,
        }

        /// ── THE PARTIALS ARE RATIOS NOW, NOT HARMONIC NUMBERS ──────────────────────────
        ///
        /// Everything before this could only place partials at 1x, 2x, 3x the fundamental,
        /// which is the definition of a HARMONIC sound: strings, pipes, voices — the serious
        /// instruments. Nothing in that family is funny.
        ///
        /// What reads as toy-like is INHARMONIC. A marimba bar's modes sit near 1 : 3.9 : 9.2,
        /// a woodblock's nowhere near any whole number at all, and that mismatch is exactly
        /// what the ear hears as "wooden", "bouncy", "cartoon". It is also why a xylophone
        /// sounds childlike and a violin does not, at the same pitch and the same volume.
        ///
        /// So a voice is a list of RATIOS with a weight each. Integers still work — the lead
        /// below is odd-numbered on purpose, which is a square wave, which is a toy keyboard —
        /// but they are no longer all that can be said.
        private struct Partial
        {
            public float Ratio, Weight;
            public Partial(float r, float w) { Ratio = r; Weight = w; }
        }

        /// ── EVERY VOICE IS A XYLOPHONE BAR ─────────────────────────────────────────────
        ///
        /// THREE MALLET INSTRUMENTS, THREE TUNINGS, AND THE TUNING IS THE INSTRUMENT.
        /// All of them are a bar hit with a stick. What separates them is where the second
        /// mode sits, and it is not an accident in any of the three — it is cut in:
        ///
        ///     glockenspiel   1 : 2.76 : 5.40    the bar is NOT undercut, so it rings at
        ///                                       the natural free-free modes of a beam.
        ///                                       No interval is musical, hence the glitter.
        ///     marimba        1 : 4    : 10      undercut deeply, second mode pulled to two
        ///                                       octaves. Nearly harmonic, hence warm.
        ///     xylophone      1 : 3    : 6       undercut less, second mode at an octave and
        ///                                       a FIFTH. That twelfth is the whole sound.
        ///
        /// A twelfth is consonant enough to belong to the note and odd enough to stay
        /// audible as a separate thing, which is why a xylophone reads as bright and cheeky
        /// rather than either shimmering or mellow.
        ///
        /// AND IT IS WOOD, SO IT IS SHORT. The glockenspiel rang for the better part of a
        /// second; rosewood dumps its energy almost immediately. That is where "lighter"
        /// comes from far more than the spectrum does — a short note leaves air around
        /// itself, and air is what makes a score feel light instead of full.
        private static readonly Partial[] LeadParts =
        {
            new Partial(1f, 1.00f), new Partial(3.00f, 0.66f), new Partial(6.00f, 0.30f),
            new Partial(9.20f, 0.11f),
        };

        /// The inner parts, softer mallet — same bar, less of the top, so it supports the
        /// tune rather than doubling its clack.
        private static readonly Partial[] CompParts =
        {
            new Partial(1f, 1.00f), new Partial(3.00f, 0.42f), new Partial(6.00f, 0.13f),
        };

        /// The bass staff, as the long bars at the bottom. Weighted toward the fundamental
        /// because low bars ring more purely than short ones — and because a xylophone's
        /// bottom end is meant to be light too, so it must not turn into a drum.
        private static readonly Partial[] BassParts =
        {
            new Partial(1f, 1.00f), new Partial(2f, 0.34f), new Partial(3.00f, 0.22f),
            new Partial(6.00f, 0.05f),
        };

        /// The second bass staff, hard mallet: the shortest and driest of the four, so the
        /// low end keeps an articulation the sustained bass cannot.
        private static readonly Partial[] PluckParts =
        {
            new Partial(1f, 1.00f), new Partial(3.00f, 0.72f), new Partial(6.00f, 0.38f),
            new Partial(9.20f, 0.16f),
        };

        /// A PHONE REPRODUCES ALMOST NOTHING BELOW 300 Hz, so a bass note at 98 Hz is audible
        /// only through its 2nd, 3rd and 4th partials, from which the ear reconstructs the
        /// missing fundamental. That is why BassParts is not simply a sine: softening this
        /// voice for warmth removes the only part of it a phone can actually play.
        private static Partial[] PartsFor(Voice v)
        {
            switch (v)
            {
                case Voice.Comp:  return CompParts;
                case Voice.Bass:  return BassParts;
                case Voice.Pluck: return PluckParts;
                default:          return LeadParts;
            }
        }

        /// Where each voice's partials start falling away, in Hz.
        ///
        /// A one-pole lowpass applied per PARTIAL rather than to the summed signal, which
        /// costs nothing in additive synthesis because every partial's frequency is already
        /// known. It is what makes a high note darker than a low one instead of merely
        /// higher — the fix that stopped this bank being shrill.
        ///
        /// THESE ARE MUCH HIGHER THAN THE WARM BANK'S, AND DELIBERATELY. That bank was
        /// sustained voices, where the upper partials are the part that fatigues. These are
        /// STRUCK voices, where the upper partials are the clack — the wooden knock a mallet
        /// makes in the first tenth of a second. Filtering that off leaves a soft sine and
        /// takes the toy out of the toy box. A square wave filtered to warmth is a sine.
        ///
        /// The brightness is held in check by the damping below instead, which removes the
        /// clack a moment AFTER it has been heard rather than before.
        private static float CutoffFor(Voice v, Timbre voicing)
        {
            float hz;
            switch (v)
            {
                case Voice.Comp:  hz = 2400f; break;
                case Voice.Bass:  hz = 1300f; break;
                case Voice.Pluck: hz = 3400f; break;
                default:          hz = 2900f; break;
            }
            return hz * voicing.Bright;   // timbre
        }

        /// How fast the upper partials fade, per unit of RATIO above the fundamental.
        ///
        /// This is most of what separates struck wood from a held note, and the mallet
        /// voices damp roughly ten times faster than the old pad did: a marimba bar's
        /// character is entirely in an attack that is gone before you have registered it,
        /// leaving a clean pitch behind. Hold those partials and it stops being a marimba
        /// and becomes an organ.
        private static float DampFor(Voice v, Timbre voicing)
        {
            switch (v)
            {
                // BETWEEN THE TWO BANKS THIS SITS BETWEEN. Metal held its upper modes for
                // the better part of a second; a woodblock lost them instantly. Rosewood is
                // in the middle and so is this — the twelfth has to last long enough to be
                // heard as part of the note (it is the whole character) and then go, so the
                // tail is a clean pitch rather than a ringing chord.
                //
                // This is also what keeps the score light without making it dull: the
                // brightness is spent in the first fifth of a second and the rest is air.
                case Voice.Comp:  return 2.2f * voicing.Damp;   // timbre
                case Voice.Bass:  return 1.1f * voicing.Damp;   // timbre
                case Voice.Pluck: return 3.0f * voicing.Damp;   // timbre
                default:          return 1.8f * voicing.Damp;   // timbre
            }
        }

        /// How far the pitch falls in the first instant of a note, in semitones.
        ///
        /// THE CARTOON BOOP. A quick downward glide at the attack is the oldest silly noise
        /// there is — it is what a bouncing ball, a dropped anvil and every 1930s woodwind
        /// gag have in common. On the bass it turns a note into a boing; on the woodblock it
        /// is the knock landing. The tune does not get one, because a melody that slid into
        /// every note would be a melody nobody could follow.
        /// ZERO EVERYWHERE NOW. The cartoon boop belonged to the rubber-ball bass it was
        /// written for; a metal bar does not bend its pitch when you hit it, and one that did
        /// would read as a tape fault rather than as a joke.
        private static float BlipFor(Voice v) => 0f;

        /// Attack, decay, sustain level, release — in seconds except sustain.
        ///
        /// ── SHORT IS WHERE "LIGHTER" ACTUALLY COMES FROM ────────────────────────────────
        ///
        /// No sustain stage, as with any struck bar: it has an attack and then a decay, and
        /// nothing holds energy into it once the mallet leaves. Giving one a sustain level is
        /// what makes synthetic mallets sound like organs.
        ///
        /// The decays are roughly a THIRD of the glockenspiel's, because rosewood is not
        /// metal — and that is the biggest single reason this reads as lighter. A ringing
        /// note fills the space it is in; a short one leaves air around itself, and with four
        /// staves at seven notes a second the difference between 0.8s and 0.25s of ring is
        /// the difference between a wash and a tune you can follow.
        private static void EnvelopeFor(Voice v, float dur, Timbre voicing,
                                        out float a, out float d, out float s, out float r)
        {
            switch (v)
            {
                case Voice.Comp:
                    a = 0.001f; d = Mathf.Clamp(dur * 0.8f, 0.12f, 0.40f); s = 0f; r = 0.07f; break;
                case Voice.Bass:
                    a = 0.003f; d = Mathf.Clamp(dur * 1.1f, 0.22f, 0.75f); s = 0f; r = 0.12f; break;
                case Voice.Pluck:
                    a = 0.0008f; d = Mathf.Clamp(dur * 0.6f, 0.07f, 0.22f); s = 0f; r = 0.05f; break;
                default:
                    a = 0.001f; d = Mathf.Clamp(dur * 0.9f, 0.16f, 0.50f); s = 0f; r = 0.08f; break;
            }
            a *= voicing.Attack; d *= voicing.Decay; r *= voicing.Decay;   // timbre
        }

        /// ZERO. Detuning made the toy keyboard sound cheap, which was the point of it. A
        /// glockenspiel is ONE bar per note — there is no second oscillator to beat against,
        /// and adding one would be an out-of-tune instrument rather than a wide one.
        private static float DetuneCents(Voice v, Timbre voicing) => voicing.Detune;   // timbre (0 = the ported default)

        /// Render one note into `buffer`, additively.
        ///
        /// `startSec` may land mid-sample and `durSec` is the WRITTEN length; the envelope's
        /// release runs past it, which is why the tail is allowed to overrun into the notes
        /// after it. That overlap is what makes a line legato instead of a row of separate
        /// events, and the ledger records the written length rather than the acoustic one.
        public static void Render(float[] buffer, float startSec, float durSec,
                                  float freq, float volume, Voice voice)
            => Render(buffer, startSec, durSec, freq, volume, voice, Timbre.Default);

        /// One note in a Master's voicing (`Timbre.Default` is the synth's own).
        public static void Render(float[] buffer, float startSec, float durSec,
                                  float freq, float volume, Voice voice, Timbre timbre)
        {
            if (buffer == null || durSec <= 0.001f || volume <= 0.0001f || freq <= 1f) return;

            EnvelopeFor(voice, durSec, timbre, out float atk, out float dec, out float sus, out float rel);
            Partial[] parts = PartsFor(voice);
            float detune = DetuneCents(voice, timbre);
            float freqB = detune > 0f ? freq * Mathf.Pow(2f, detune / 1200f) : 0f;
            float blip = BlipFor(voice);

            // Partials above Nyquist are DROPPED rather than folded — the whole anti-aliasing
            // strategy, and it costs one comparison each. It matters more now than it did
            // with harmonics: a woodblock's top partial is 8.93x the fundamental, so a note
            // at MIDI 84 puts it near 9.3 kHz and the one above that would fold.
            int partials = 0;
            for (int h = 0; h < parts.Length; h++)
                if (freq * parts[h].Ratio < SampleRate * 0.45f) partials = h + 1;
            if (partials == 0) return;

            // ── THE PITCH ROLLOFF, APPLIED ONCE PER NOTE ───────────────────────────────
            //
            // Each partial is attenuated by a one-pole lowpass at its OWN frequency, so a
            // note high in the range loses its upper harmonics automatically. This is why a
            // real instrument's top octave is round rather than piercing, and its absence is
            // what made the first version shrill exactly where the melody sits.
            // ── NORMALISE BY THE RAW WEIGHTS, NOT THE FILTERED ONES ────────────────────
            //
            // This divided by the sum of the FILTERED weights, which quietly undid the
            // filter: a note the lowpass cut hard had its gain scaled up to compensate, so
            // the rolloff changed the timbre and never the level. Measured, a C6 lead came
            // out 1.65x louder than a G2 bass purely from this — which is why the low end
            // was reported as too quiet, and why the score had only 3.4% of its energy below
            // 120 Hz with two tracks at literally zero.
            //
            // Dividing by the raw sum makes the lowpass behave like a filter: bright and
            // high notes lose level as well as harmonics, and the bass keeps its own.
            float cut = CutoffFor(voice, timbre);
            var w = new float[partials];
            float raw = 0f;
            for (int h = 0; h < partials; h++)
            {
                float fh = freq * parts[h].Ratio / cut;
                w[h] = parts[h].Weight / (1f + fh * fh);
                raw += parts[h].Weight;
            }
            if (raw <= 0f) return;
            float gain = volume / raw;
            float damp = DampFor(voice, timbre);

            int start = Mathf.Max(0, Mathf.RoundToInt(startSec * SampleRate));
            int total = Mathf.RoundToInt((durSec + rel) * SampleRate);
            if (start >= buffer.Length) return;

            // ── THE BLIP REPLACED THE VIBRATO ─────────────────────────────────────────
            //
            // The lead used to warm into a delayed vibrato, which is what a singer does and
            // is therefore the wrong idea entirely here. What the low voices do instead is
            // BOOP: the pitch starts a semitone or two high and falls into place within about
            // fifty milliseconds. That is the oldest silly noise there is — a bouncing ball,
            // a dropped anvil, every 1930s woodwind gag.
            //
            // The tune gets none of it. A melody that slid into every note would be a melody
            // nobody could follow, and the joke stops being funny the second time.
            const float BLIP_SECS = 0.055f;

            for (int i = 0; i < total; i++)
            {
                int idx = start + i;
                if (idx >= buffer.Length) break;
                float t = i / (float)SampleRate;

                float env = Envelope(t, durSec, atk, dec, sus, rel);
                if (env <= 0.00005f) { if (t > durSec) break; else continue; }

                float f = freq;
                if (blip > 0f && t < BLIP_SECS)
                {
                    float k = 1f - t / BLIP_SECS;          // 1 at the attack, 0 by the end
                    f *= Mathf.Pow(2f, (blip / 12f) * k * k);
                }

                float s = 0f;
                for (int h = 0; h < partials; h++)
                {
                    // THE TIME ROLLOFF, now measured in RATIO rather than harmonic number.
                    // A partial at 9.2x fades nine times faster than the fundamental, which
                    // is what a struck bar does: the wooden clack is the top partials, and it
                    // is gone within a tenth of a second, leaving the pitch behind.
                    float a = w[h] * Mathf.Exp(-t * damp * (parts[h].Ratio - 1f));
                    if (a < 0.0002f) continue;
                    s += a * Mathf.Sin(2f * Mathf.PI * f * parts[h].Ratio * t);
                    if (freqB > 0f)
                        s += a * Mathf.Sin(2f * Mathf.PI * freqB * parts[h].Ratio * t);
                }
                if (freqB > 0f) s *= 0.5f;   // two oscillators, same total level

                buffer[idx] += s * gain * env;
            }
        }

        /// ADSR, with the release measured from the END of the written note.
        private static float Envelope(float t, float dur, float a, float d, float s, float r)
        {
            if (t < 0f) return 0f;
            if (t < dur)
            {
                if (t < a) return a <= 0f ? 1f : t / a;
                if (t < a + d)
                {
                    float k = (t - a) / Mathf.Max(0.0001f, d);
                    return Mathf.Lerp(1f, s, k);
                }
                return s;
            }
            // Released. Start from wherever the envelope actually was, so a note shorter than
            // its own attack does not click by releasing from a level it never reached.
            float atEnd = dur < a ? (a <= 0f ? 1f : dur / a)
                        : dur < a + d ? Mathf.Lerp(1f, s, (dur - a) / Mathf.Max(0.0001f, d))
                        : s;
            float k2 = (t - dur) / Mathf.Max(0.0001f, r);
            return atEnd * Mathf.Max(0f, 1f - k2) * Mathf.Max(0f, 1f - k2);
        }
    }
}

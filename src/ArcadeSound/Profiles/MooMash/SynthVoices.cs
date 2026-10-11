// arcade-sound profile MooMash (Moo Mash's additive synth). Moved from moomash-godot
// tools/sound/ (a5b4f98), which had it from the Unity game's Assets/Scripts/MooMash/Audio at
// the tag unity-final. Nothing but the namespace changed: the arithmetic is the fork's, on the
// Unity shim (Profiles/Unity), and renders bit-identical to it (docs/ENGINE.md, "Profiles").

namespace ArcadeSound.Profiles.MooMash
{
    using ArcadeSound.Profiles.Unity;

    /// THE SYNTH BANK — a small cozy orchestra, written here rather than in the engine.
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
    /// Everything here is deterministic — no Random anywhere, and the breath noise below is a
    /// HASH of the sample index rather than a generator with state — because two renders of
    /// the same score must be the same bytes or a music change cannot be reviewed as a diff,
    /// and because ScoreSynth renders a piece in chunks whose boundaries must not be audible.
    ///
    /// ── ONE PATCH TABLE, THIRTEEN INSTRUMENTS ───────────────────────────────────────────
    ///
    /// This file used to hold FOUR voices named after the four staves — Lead, Comp, Bass,
    /// Pluck — with a switch per parameter: PartsFor, CutoffFor, DampFor, BlipFor,
    /// EnvelopeFor, DetuneCents. Six switches over the same four cases, which is a struct
    /// written out sideways, and adding a fifth voice meant editing six places and hoping.
    ///
    /// Worse, it welded the INSTRUMENT to the ROLE. "Lead" is a job in an arrangement; a
    /// flute is a thing that makes a sound. With them fused there was exactly one possible
    /// orchestration of the whole corpus, and sixty-four pieces played through it sounded
    /// like sixty-four pieces played through one instrument — which is what they were.
    ///
    /// So: an INSTRUMENT enum, one Patch record each, and ScoreSynth picks which instrument
    /// plays which staff (see ScoreSynth.Ensembles). The variety a listener actually notices
    /// is between pieces, and it cannot exist at all until those two things come apart.
    ///
    /// ── AND EVERY PATCH IS A COZY ONE ───────────────────────────────────────────────────
    ///
    /// The brief is Stardew Valley: warm, unhurried, acoustic, nothing with an edge on it.
    /// That rules out most of what a synthesiser is good at and points at a specific and
    /// quite small family — struck wood and metal with the mallet noise taken off, nylon
    /// string, harp, a breathy flute, a reed box, and pads that swell rather than arrive.
    /// Nothing here has a fast attack, nothing here is bright above about 2 kHz, and the
    /// two things that carry that are the ATTACK TIMES and the CUTOFFS, in that order.
    ///
    /// ── AND SUBTLE IS A SEPARATE PROPERTY FROM SOFT ─────────────────────────────────────
    ///
    /// The first pass at these patches got them soft and got them varied and still had every
    /// one of them ANNOUNCING ITSELF. Those are different faults with different fixes, and
    /// the second is the one you notice on the tenth minute rather than the first.
    ///
    /// What makes an instrument insistent is not its level — the bank is levelled flat and
    /// every piece is normalised — it is the size of the GESTURES that identify it. A
    /// vibraphone tremolo at 22% depth says "vibraphone" every four-tenths of a second. A
    /// flute vibrato at 17 cents is a performer being expressive at you. Nine cents of reed
    /// detune is an accordion in a small room. Each one is doing exactly what it was written
    /// to do, and doing it too clearly to sit behind a game.
    ///
    /// So every identifying gesture is roughly HALVED and every cutoff comes down 15-20%:
    /// tremolo 0.22 to 0.09, flute vibrato 17 cents to 8, reed detune 9 to 6, breath 0.11 to
    /// 0.05, and the upper partials of every voice cut by about a third. The instruments are
    /// still individually recognisable — the pairwise spectral distance between the ensembles
    /// barely moves — but none of them is the thing you are listening to.
    ///
    /// The attacks also got slower again, by three to five milliseconds each. That is far too
    /// small a change to hear as a swell and it is most of the difference between a note that
    /// is struck at you and one that appears.
    public static class SynthVoices
    {
        /// THE RATE IS SETTABLE BECAUSE THIS BANK HAS TWO CALLERS AT TWO RATES.
        ///
        /// It lived under Assets/Editor and rendered WAVs at 44.1 kHz for the offline score.
        /// The game synthesises the same voices AT RUNTIME (see MooMash.Audio.ScoreSynth) at
        /// 22,050 Hz, because a rendered piece is the largest single allocation the game
        /// makes and doubling the rate halves how many fit in the budget. Each caller sets
        /// this before rendering; the anti-alias rule below reads it, so a partial that will
        /// not fit under the chosen Nyquist is dropped rather than folded back as a whine.
        public static int SampleRate = 44100;

        /// ── THE INSTRUMENTS ─────────────────────────────────────────────────────────────
        ///
        /// Grouped by how the note STARTS, because that is the division that matters to the
        /// envelope code and to the arrangement alike: a struck note has an attack and then
        /// only decay, and a blown one can be held for as long as the writing asks.
        ///
        /// Nothing in the first two groups can sustain, and everything in the third can. That
        /// is not a detail — it is why the old bank could only ever produce one texture. Four
        /// struck patches playing four staves is a music box quartet however you weight them;
        /// a held reed under a picked ground is a different piece of music.
        public enum Instrument
        {
            // ── STRUCK: metal and wood, no sustain, character entirely in the decay ──────
            /// The soft near-harmonic bell this bank was tuned to in the last pass. Long ring,
            /// almost no attack noise: a music box, or a felted piano.
            MusicBox,
            /// Brighter and shorter than the music box — a struck bell that still twinkles.
            /// The one voice allowed any sparkle at the top, and it is a garnish, not a lead.
            Celesta,
            /// Rosewood. Modes near 1 : 4 : 9.2, damped fast, so the wooden knock is gone
            /// inside a tenth of a second and a clean warm pitch is left behind.
            Marimba,
            /// Metal bars over resonator tubes with the MOTOR ON — the slow tremolo below is
            /// the whole identity of the instrument and the reason it reads as dreamy rather
            /// than as a glockenspiel. Long decay.
            Vibraphone,

            // ── PLUCKED: string, no sustain, harmonically rich but rolled well off ───────
            /// Nylon-strung guitar. The single most Stardew sound available, and the one the
            /// arrangement leans on hardest.
            NylonGuitar,
            /// Harp. A guitar with the pick noise removed and three times the ring — what the
            /// inner parts want when the tune is being carried by something breathy.
            Harp,
            /// The bass staff, plucked. Round, short-ish, and deliberately NOT reduced to a
            /// sine — see the note on phone speakers under the partial table.
            UprightBass,

            // ── BLOWN AND BOWED: these SUSTAIN, which nothing in the old bank could ──────
            /// Wooden flute. Nearly a sine with breath on the front of it and a vibrato that
            /// arrives late, the way a player's does.
            Flute,
            /// Pan pipes. Hollow — the even harmonics are weak, which is what a stopped pipe
            /// does — and considerably breathier than the flute.
            PanFlute,
            /// The reed box: accordion, harmonium, melodeon. Two reeds a few cents apart,
            /// which is the beating that makes the family sound like itself.
            Reed,
            /// A pad that SWELLS. Three-tenths of a second to arrive, which is far too slow
            /// for a tune and exactly right underneath one.
            WarmPad,
            /// Bowed strings, small section. Slower than the flute, richer than the pad.
            Strings,
            /// The lowest thing here: a held bass, for the pieces whose second bass staff is
            /// a pedal rather than a line.
            BassPad,

            // ── THE GAME BOY ────────────────────────────────────────────────────────────
            //
            // The LR35902's sound unit is two PULSE channels, one 4-bit WAVE channel and a
            // noise channel, and what makes music written for it recognisable is far less
            // about those waveforms than about what a composer had to do to work around
            // them. Three of those workarounds are implemented here and in ScoreSynth, and
            // they are the reason this reads as a Game Boy rather than as a square wave:
            //
            //   ARPEGGIO. Two pulse channels and no chords, so a triad is faked by cycling
            //   its notes many times a second on ONE channel. It is the single most
            //   identifiable thing about the format. See ScoreSynth.Collect.
            //
            //   A STEPPED ENVELOPE. The volume register is four bits — sixteen levels,
            //   changed on a timer — so a chip fade is a staircase, not a ramp.
            //
            //   FOUR-BIT SAMPLES on the wave channel: thirty-two nibbles of wavetable, so
            //   the quantisation is part of the instrument rather than a defect in it.
            //
            // The DUTY CYCLE is what separates the two pulse voices, and it is a real
            // spectral difference rather than a preset name: a pulse of duty d has its nth
            // harmonic at |sin(n·pi·d)|/n, so 12.5% keeps nearly everything and sounds thin
            // and nasal, 50% keeps only the odd harmonics and sounds hollow like a clarinet,
            // and 25% sits between them. Built from that formula below, not tabled by hand.
            //
            // ── AND THEY ARE SOFT ONES, WHICH TOOK TWO GOES ─────────────────────────────
            //
            // A real Game Boy pulse is instantaneous, unfiltered and buzzy, and dropping one
            // into this score would undo the whole subtlety pass. These are chip voices
            // through the same rolled-off, slow-attacked treatment as everything else in the
            // bank — the techniques are authentic, the tone is not abrasive, and the reverb
            // puts them in the same room as the marimbas. That combination is what most
            // modern cozy chiptune actually sounds like; a literal APU emulation is a
            // different and much harder-edged aesthetic.
            //
            // THE FIRST CUTOFFS WERE SET IN THE ACOUSTIC BANK'S RANGE AND THAT WAS NOT
            // ENOUGH. 1450-1750 Hz is where the marimbas and guitars sit, so it looked
            // right in the table — but the rolloff here is one pole, six decibels an
            // octave, and a 12.5% pulse arrives with SIXTEEN harmonics where a music box
            // has four. Same filter, four times the material to remove. Measured over the
            // renders, the chip ensembles put 14-20% of their spectrum above 2 kHz against
            // 0.2-1.6% for every acoustic one.
            //
            // A programme shuffles these together, so that is not "brighter", it is one
            // piece in ten arriving from a different record — the exact fault the subtlety
            // pass existed to remove, reintroduced by the new voices. Dropped to 620-1000,
            // which brings them in line while leaving the duty spectrum entirely intact:
            // what separates a 12.5% pulse from a 50% one is WHICH harmonics are present,
            // and a lowpass changes how loud they are, not which ones exist.

            /// 12.5% pulse, and the one chip voice that DECAYS rather than holds.
            ///
            /// Not a compromise: a chip accompaniment is plucky far more often than it is
            /// held, because the envelope register sweeps down and composers used that for
            /// exactly this — a short, bright, repeating figure under a sustained lead. Two
            /// pulse channels both holding through a bar is the wash SynthBankTests refuses,
            /// and it refuses it here for the same reason it does over two acoustic pads.
            PulseNarrow,
            /// 25% pulse — rounder, the duty most Game Boy melodies were actually written on.
            PulseQuarter,
            /// 50% pulse. Odd harmonics only, which is a clarinet's spectrum and why this
            /// duty sounds hollow rather than bright.
            PulseSquare,
            /// The wave channel: a soft 4-bit wavetable. Warmer than either pulse, and the
            /// quantisation is audible as a faint grain rather than as distortion.
            ChipWave,
            /// ── THE BASS, AND IT IS A PULSE RATHER THAN A WAVETABLE ────────────────────
            ///
            /// It was a soft four-harmonic wavetable rolled off at 620 Hz, and the verdict on
            /// hearing it was that the low end did not sound like a Game Boy — which was
            /// right. A rounded bass with no harmonics above its third is a synthesiser bass;
            /// it could be from anything. What a handheld bass line actually is, on nearly
            /// every soundtrack the format produced, is a PULSE an octave or two down —
            /// audibly the same family as the lead, buzzing, with the four-bit grain right
            /// there in it.
            ///
            /// The mistake was treating "bass" as an instruction to remove treble. On a
            /// phone speaker a low fundamental is barely reproduced at all (see the note
            /// under the partial table), so a bass with nothing above its third harmonic is
            /// not a warm bass — it is an inaudible one with a rumble where its tone should
            /// be. The chip's buzz is doing real work down here.
            ChipBass,
        }

        /// ── THE PARTIALS ARE RATIOS, NOT HARMONIC NUMBERS ──────────────────────────────
        ///
        /// Placing partials only at 1x, 2x, 3x the fundamental is the definition of a
        /// HARMONIC sound: strings, pipes, voices. What reads as wooden or bell-like is
        /// INHARMONIC — a marimba bar's modes sit near 1 : 3.9 : 9.2, a glockenspiel's at
        /// 1 : 2.76 : 5.40, and neither of those is any whole number at all.
        ///
        /// THE TUNING IS THE INSTRUMENT. Three mallet instruments differ only in where the
        /// second mode sits, and it is cut into the bar deliberately in all three:
        ///
        ///     glockenspiel   1 : 2.76 : 5.40    not undercut — the natural modes of a beam.
        ///     marimba        1 : 4    : 9.2     undercut deeply, second mode two octaves up.
        ///     xylophone      1 : 3    : 6       an octave and a FIFTH — bright and cheeky.
        ///
        /// The xylophone is the one this bank is NOT, and it used to be. A twelfth is
        /// consonant enough to belong to the note and odd enough to stay audible as a
        /// separate thing, which is exactly why a xylophone reads as cartoon — and exactly
        /// why it is wrong for Satie and for a farm at dusk.
        private struct Partial
        {
            public float Ratio, Weight;
            public Partial(float r, float w) { Ratio = r; Weight = w; }
        }

        /// One instrument, whole. Everything that used to be a switch statement.
        private struct Patch
        {
            /// The timbre, as ratios above the fundamental with a weight each.
            public Partial[] Parts;
            /// Where the partials start falling away, in Hz. A one-pole lowpass applied per
            /// PARTIAL rather than to the summed signal, which costs nothing in additive
            /// synthesis because every partial's frequency is already known. It is what makes
            /// a high note darker than a low one instead of merely higher.
            public float Cutoff;
            /// How fast the upper partials fade, per unit of RATIO above the fundamental, per
            /// second. This is most of what separates struck wood from a held note: a bar's
            /// character is an attack that is gone before you have registered it, leaving a
            /// clean pitch behind. Hold those partials and it becomes an organ.
            public float Damp;

            /// ── THE ENVELOPE ───────────────────────────────────────────────────────────
            /// Attack, in seconds. THE SINGLE MOST IMPORTANT NUMBER IN THIS FILE for how
            /// soft the score is. A millisecond is a HIT; twelve is a note that arrives; and
            /// three hundred is a swell. Nothing else removes a percussive edge as completely.
            public float Attack;
            /// Decay is `clamp(noteLength * DecayScale, DecayMin, DecayMax)`. A struck voice
            /// scales with the written note so a long note rings and a short one does not; a
            /// SUSTAINED voice sets Scale to 0 and gets a fixed slope down to Sustain.
            public float DecayScale, DecayMin, DecayMax;
            /// Where the decay lands and stays until the note ends. ZERO for struck and
            /// plucked voices — there is nothing holding energy in a bar once the mallet has
            /// left. Non-zero is what makes a voice able to HOLD, which is the whole reason
            /// the blown and bowed group exists.
            public float Sustain;
            /// How long the note takes to let go after its written end. The tail is allowed
            /// to overrun into the notes after it — that overlap is what makes a line legato
            /// rather than a row of separate events — and ScoreSynth.ReleaseTail must be
            /// larger than the largest value here or the last note of a piece is sliced off.
            public float Release;

            /// ── THE MOVEMENT ───────────────────────────────────────────────────────────
            /// Pitch vibrato: depth in cents, rate in Hz, and how long before it starts. The
            /// delay is what makes it read as a player rather than as an LFO — nobody begins
            /// a note already wobbling.
            public float VibCents, VibRate, VibDelay;
            /// Amplitude tremolo: depth 0..1, rate in Hz. The vibraphone's motor.
            public float TremDepth, TremRate;
            /// A second oscillator this many cents sharp. On the reed it is the pair of reeds
            /// beating, which IS the accordion sound; on the pads it is width.
            public float DetuneCents;

            /// ── THE BREATH ─────────────────────────────────────────────────────────────
            /// Filtered noise mixed in at the attack (BreathHit) and held under the sustain
            /// (BreathHold), relative to the note's level. A flute without it is a sine and
            /// reads as a test tone; this is the entire difference.
            public float BreathHit, BreathHold;

            /// ── A LEVEL TRIM, AND IT IS MEASURED RATHER THAN CHOSEN ────────────────────
            ///
            /// A voice that SUSTAINS carries several times the energy of one that decays away
            /// at the same nominal volume, because it is still sounding when the other has
            /// stopped. Without a correction the flute simply deletes everything under it.
            ///
            /// THE FIRST SET OF THESE WERE GUESSES AND THEY WERE WRONG BY TEN DECIBELS, in
            /// both directions at once: the sustaining voices were over-corrected into
            /// inaudibility (strings at -27.1 dB) while the vibraphone sat at -16.4, and the
            /// nylon guitar — which several ensembles LEAD with — was 7 dB under the music box.
            /// Nothing in the game could have shown that. Every piece is normalised to the
            /// same loudness afterwards, so a mis-weighted instrument does not change how loud
            /// the music is; it changes which parts of it you can hear, which is not a thing
            /// anyone reports as a level problem.
            ///
            /// So the column is now derived: render one A4 through every patch, measure RMS
            /// over five seconds, and scale each until they match. `Tools ▸ Music Preview WAVs`
            /// prints that table ([balance]), and SynthBankTests asserts the spread stays
            /// under 6 dB. Re-measure after touching an envelope or a partial — both move it.
            ///
            /// A FLAT BANK IS THE BASE, NOT THE ARRANGEMENT. Making two instruments equally
            /// loud is what lets ScoreSynth's role weights and ensemble trims mean what they
            /// say; balance baked in here would be a mix decision hidden inside an instrument.
            ///
            /// THE PULSE VOICES CARRY MUCH LARGER NUMBERS HERE and that is arithmetic, not
            /// taste. Render normalises by the sum of the RAW partial weights, and a 12.5%
            /// pulse has sixteen of them where a music box has four — so the same nominal
            /// volume is divided far more ways, and then the lowpass removes most of what it
            /// was divided among. Measured, PulseNarrow arrived 11.6 dB under the acoustic
            /// voices. A gain near 1.6 is what flat costs for that spectrum.
            public float Gain;

            /// ── THE CHIP FIELDS. Zero on every acoustic patch, so they cost nothing. ────
            /// Amplitude quantisation, in bits. 4 is the wave channel's nibble.
            public int Bits;
            /// Volume-envelope steps. The Game Boy's register is 4 bits, so 15 — a chip fade
            /// is a staircase and hearing the steps is most of what dates the sound.
            public int EnvSteps;
            /// Modulation clock, in Hz. A tracker changes pitch and volume ON A TICK, so a
            /// chip vibrato is a stair too — held, jumped, held. A smooth LFO is the clearest
            /// tell that something is imitating a chip rather than behaving like one.
            public float TickHz;
            /// Does a chord on this instrument become an ARPEGGIO? Read by ScoreSynth, which
            /// is where a chord is turned into notes.
            public bool Arpeggiates;
            /// ── THE OUTPUT FILTER, IN Hz. THE ONE PART OF THE HARDWARE I HAD LEFT OUT ───
            ///
            /// The per-partial lowpass every voice in this bank uses runs on the partials
            /// BEFORE they are summed, which is what makes it free — each partial's frequency
            /// is already known. Quantising to four bits happens after that sum, and a
            /// staircase has harmonics at frequencies no partial was ever placed at, so the
            /// grain it adds is downstream of the only filter in the voice and completely
            /// untouched by it.
            ///
            /// Measured over the renders: the two ensembles leaning on the wave channel came
            /// out at 16.7% and 20.7% of their spectrum above 2 kHz, against 0.2-1.6% for
            /// every acoustic ensemble and 5.8% for the chip ensemble that has no wave voice
            /// in its treble. Lowering Cutoff could not fix it and did not — that filter is
            /// upstream of the thing making the noise.
            ///
            /// A REAL GAME BOY DOES NOT OUTPUT STAIR-STEPS EITHER. There is an analog
            /// lowpass on the way to the jack and the headphone amp rolls off well before
            /// 20 kHz, which is a large part of why the hardware sounds warmer than an
            /// emulator that stops at the DAC. So this is not a softening applied to the
            /// chip; it is the piece of the chip's signal path that was missing.
            public float DacHz;
        }

        /// ── THE BANK ────────────────────────────────────────────────────────────────────
        ///
        /// Indexed by Instrument, in declaration order. Read the Attack column down the table
        /// and it is the whole art direction: nothing starts in under four milliseconds, and
        /// the things that carry a tune start in fifty or more.
        private static readonly Patch[] Bank = BuildBank();

        private static Patch[] BuildBank()
        {
            var bank = new Patch[System.Enum.GetValues(typeof(Instrument)).Length];

            // ── STRUCK ──────────────────────────────────────────────────────────────────

            // Near-harmonic and weighted hard toward the fundamental, with the 6x and 9.2x
            // clack partials that made this a xylophone gone entirely. What is left is a
            // struck bell with almost no attack noise.
            //
            // AND IT RINGS. A note that dies in a quarter of a second leaves HOLES in slow
            // music: Gymnopedie No. 3 measured 2.6 seconds of silence between its closing
            // chords on the old wooden bank, which is a piece sounding broken rather than
            // airy. Ringing into each other is what a sustain pedal does and what this
            // repertoire is written for.
            bank[(int)Instrument.MusicBox] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2.00f, 0.23f),
                                new Partial(3.00f, 0.070f), new Partial(4.00f, 0.022f) },
                Cutoff = 1300f, Damp = 1.35f,
                Attack = 0.016f, DecayScale = 1.6f, DecayMin = 0.55f, DecayMax = 2.20f,
                Sustain = 0f, Release = 0.30f,
                Gain = 0.738f,
            };

            bank[(int)Instrument.Celesta] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2.00f, 0.27f),
                                new Partial(3.00f, 0.095f), new Partial(4.20f, 0.042f),
                                new Partial(5.40f, 0.018f) },
                Cutoff = 1850f, Damp = 1.95f,
                Attack = 0.011f, DecayScale = 1.2f, DecayMin = 0.40f, DecayMax = 1.40f,
                Sustain = 0f, Release = 0.26f,
                Gain = 0.850f,
            };

            // 1 : 4 : 9.2 — a deeply undercut bar. The 9.2 is the wooden knock and it is
            // damped four times faster than the fundamental by the Damp term below, which is
            // exactly what the real instrument does.
            bank[(int)Instrument.Marimba] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(4.00f, 0.140f),
                                new Partial(9.20f, 0.022f) },
                Cutoff = 1250f, Damp = 2.6f,
                Attack = 0.013f, DecayScale = 1.1f, DecayMin = 0.35f, DecayMax = 1.20f,
                Sustain = 0f, Release = 0.22f,
                Gain = 0.777f,
            };

            // THE MOTOR IS THE INSTRUMENT. A vibraphone with its fans off is a soft
            // glockenspiel; at about four cycles a second it becomes the sound every cozy
            // soundtrack reaches for. The depth is deliberately modest — a deep tremolo is a
            // helicopter.
            bank[(int)Instrument.Vibraphone] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(4.00f, 0.175f),
                                new Partial(9.60f, 0.025f) },
                Cutoff = 1650f, Damp = 0.85f,
                Attack = 0.013f, DecayScale = 1.9f, DecayMin = 0.90f, DecayMax = 3.00f,
                Sustain = 0f, Release = 0.42f,
                TremDepth = 0.09f, TremRate = 3.8f,
                Gain = 0.637f,
            };

            // ── PLUCKED ─────────────────────────────────────────────────────────────────

            // A full harmonic series rolled off at 1.9 kHz and damped fast. Nylon rather than
            // steel is the Cutoff and the Damp doing their jobs: steel keeps its top for a
            // second and a half, nylon loses it almost at once, and that is the difference
            // between a folk guitar and a bright one.
            bank[(int)Instrument.NylonGuitar] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.40f),
                                new Partial(3f, 0.195f), new Partial(4f, 0.090f),
                                new Partial(5f, 0.040f), new Partial(6f, 0.018f) },
                Cutoff = 1550f, Damp = 2.0f,
                Attack = 0.011f, DecayScale = 1.3f, DecayMin = 0.50f, DecayMax = 1.70f,
                Sustain = 0f, Release = 0.26f,
                DetuneCents = 2f,
                Gain = 1.205f,
            };

            bank[(int)Instrument.Harp] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.31f),
                                new Partial(3f, 0.135f), new Partial(4f, 0.060f),
                                new Partial(5f, 0.025f), new Partial(6f, 0.011f) },
                Cutoff = 1750f, Damp = 1.15f,
                Attack = 0.010f, DecayScale = 1.8f, DecayMin = 0.85f, DecayMax = 3.00f,
                Sustain = 0f, Release = 0.45f,
                Gain = 0.776f,
            };

            // A PHONE REPRODUCES ALMOST NOTHING BELOW 300 Hz, so a bass note at 98 Hz is
            // audible only through its 2nd, 3rd and 4th partials, from which the ear
            // reconstructs the missing fundamental. That is why this is not simply a sine:
            // softening this voice for warmth removes the only part of it a phone can play.
            bank[(int)Instrument.UprightBass] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.42f),
                                new Partial(3f, 0.185f), new Partial(4f, 0.070f) },
                Cutoff = 820f, Damp = 1.2f,
                Attack = 0.014f, DecayScale = 1.7f, DecayMin = 0.60f, DecayMax = 2.20f,
                Sustain = 0f, Release = 0.34f,
                Gain = 1.047f,
            };

            // ── BLOWN AND BOWED ─────────────────────────────────────────────────────────

            // Nearly a sine. The tone is in what is NOT here: no fourth harmonic, no fifth,
            // and a 70 ms attack that is most of what makes it sound blown rather than
            // switched on. The vibrato waits a third of a second, because a player's does.
            bank[(int)Instrument.Flute] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.095f),
                                new Partial(3f, 0.035f), new Partial(4f, 0.010f) },
                Cutoff = 2050f, Damp = 0.55f,
                Attack = 0.082f, DecayScale = 0f, DecayMin = 0.22f, DecayMax = 0.22f,
                Sustain = 0.88f, Release = 0.24f,
                VibCents = 8f, VibRate = 4.6f, VibDelay = 0.40f,
                BreathHit = 0.050f, BreathHold = 0.013f,
                Gain = 0.479f,
            };

            // A STOPPED PIPE HAS WEAK EVEN HARMONICS, which is why a pan flute sounds hollow
            // and a transverse flute does not, at the same pitch and the same breathiness.
            // Getting that backwards gives you a quiet flute rather than a different
            // instrument, and the whole point of a second wind voice is that it is different.
            bank[(int)Instrument.PanFlute] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.045f),
                                new Partial(3f, 0.145f), new Partial(5f, 0.032f) },
                Cutoff = 1800f, Damp = 0.65f,
                Attack = 0.070f, DecayScale = 0f, DecayMin = 0.20f, DecayMax = 0.20f,
                Sustain = 0.84f, Release = 0.26f,
                VibCents = 6f, VibRate = 4.3f, VibDelay = 0.48f,
                BreathHit = 0.080f, BreathHold = 0.020f,
                Gain = 0.539f,
            };

            // TWO REEDS, NINE CENTS APART. That beating at roughly one and a half cycles a
            // second is the accordion, the melodeon and the harmonium all at once, and it is
            // the only reason this reads as a box of reeds instead of as a sawtooth pad.
            bank[(int)Instrument.Reed] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.30f),
                                new Partial(3f, 0.180f), new Partial(4f, 0.085f),
                                new Partial(5f, 0.045f), new Partial(6f, 0.022f) },
                Cutoff = 1350f, Damp = 0.42f,
                Attack = 0.058f, DecayScale = 0f, DecayMin = 0.18f, DecayMax = 0.18f,
                Sustain = 0.90f, Release = 0.20f,
                TremDepth = 0.028f, TremRate = 5.0f,
                DetuneCents = 6f,
                Gain = 1.037f,
            };

            // THREE HUNDRED MILLISECONDS TO ARRIVE. That is far too slow for anything
            // carrying a tune and precisely right underneath one — it is why this can sit
            // under a melody without competing with it, and why it must never be given the
            // lead. A pad that attacks like a lead is just a loud lead.
            bank[(int)Instrument.WarmPad] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.170f),
                                new Partial(3f, 0.050f), new Partial(4f, 0.015f) },
                Cutoff = 850f, Damp = 0.45f,
                Attack = 0.300f, DecayScale = 0f, DecayMin = 0.40f, DecayMax = 0.40f,
                Sustain = 0.86f, Release = 0.85f,
                TremDepth = 0.025f, TremRate = 0.6f,
                DetuneCents = 5f,
                Gain = 0.939f,
            };

            bank[(int)Instrument.Strings] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.275f),
                                new Partial(3f, 0.145f), new Partial(4f, 0.070f),
                                new Partial(5f, 0.032f), new Partial(6f, 0.015f) },
                Cutoff = 1250f, Damp = 0.55f,
                Attack = 0.195f, DecayScale = 0f, DecayMin = 0.35f, DecayMax = 0.35f,
                Sustain = 0.82f, Release = 0.60f,
                VibCents = 5f, VibRate = 4.8f, VibDelay = 0.58f,
                DetuneCents = 4f,
                Gain = 0.986f,
            };

            bank[(int)Instrument.BassPad] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.320f),
                                new Partial(3f, 0.115f), new Partial(4f, 0.038f) },
                Cutoff = 700f, Damp = 0.50f,
                Attack = 0.160f, DecayScale = 0f, DecayMin = 0.35f, DecayMax = 0.35f,
                Sustain = 0.85f, Release = 0.70f,
                DetuneCents = 4f,
                Gain = 1.124f,
            };

            // ── THE GAME BOY ────────────────────────────────────────────────────────────

            bank[(int)Instrument.PulseNarrow] = new Patch
            {
                Parts = PulseParts(0.125f, 16),
                Cutoff = 1000f, Damp = 0.10f,
                Attack = 0.012f, DecayScale = 1.1f, DecayMin = 0.16f, DecayMax = 0.55f,
                Sustain = 0f, Release = 0.09f,
                VibCents = 14f, VibRate = 5.5f, VibDelay = 0.22f,
                DacHz = 2400f, EnvSteps = 15, TickHz = 60f, Arpeggiates = true,
                Gain = 4.168f,
            };

            bank[(int)Instrument.PulseQuarter] = new Patch
            {
                Parts = PulseParts(0.25f, 16),
                Cutoff = 950f, Damp = 0.10f,
                Attack = 0.014f, DecayScale = 0f, DecayMin = 0.16f, DecayMax = 0.16f,
                Sustain = 0.88f, Release = 0.11f,
                VibCents = 12f, VibRate = 5.2f, VibDelay = 0.26f,
                DacHz = 2200f, EnvSteps = 15, TickHz = 60f, Arpeggiates = true,
                Gain = 1.358f,
            };

            bank[(int)Instrument.PulseSquare] = new Patch
            {
                Parts = PulseParts(0.5f, 16),
                Cutoff = 900f, Damp = 0.12f,
                Attack = 0.016f, DecayScale = 0f, DecayMin = 0.18f, DecayMax = 0.18f,
                Sustain = 0.86f, Release = 0.12f,
                DacHz = 2000f, EnvSteps = 15, TickHz = 60f, Arpeggiates = true,
                Gain = 1.011f,
            };

            // The wave channel is a wavetable rather than a pulse, so it is written as
            // harmonics like the acoustic voices — a soft, slightly hollow tone — and the
            // Game Boy in it is the FOUR-BIT quantisation, not the spectrum.
            bank[(int)Instrument.ChipWave] = new Patch
            {
                Parts = new[] { new Partial(1f, 1.00f), new Partial(2f, 0.22f),
                                new Partial(3f, 0.30f), new Partial(4f, 0.09f),
                                new Partial(5f, 0.11f), new Partial(6f, 0.04f) },
                Cutoff = 1000f, Damp = 0.15f,
                Attack = 0.018f, DecayScale = 0f, DecayMin = 0.20f, DecayMax = 0.20f,
                Sustain = 0.88f, Release = 0.14f,
                Bits = 4, DacHz = 1500f, EnvSteps = 15, TickHz = 60f, Arpeggiates = true,
                Gain = 0.783f,
            };

            bank[(int)Instrument.ChipBass] = new Patch
            {
                Parts = PulseParts(0.25f, 12),
                Cutoff = 1150f, Damp = 0.14f,
                Attack = 0.010f, DecayScale = 0f, DecayMin = 0.16f, DecayMax = 0.16f,
                Sustain = 0.82f, Release = 0.10f,
                Bits = 4, DacHz = 2500f, EnvSteps = 15, TickHz = 60f,
                Gain = 1.258f,
            };

            return bank;
        }

        /// ── A PULSE WAVE, AS HARMONICS ──────────────────────────────────────────────────
        ///
        /// The nth harmonic of a pulse of duty d has amplitude |sin(n·pi·d)| / n. Building
        /// the wave from that rather than by comparing a phase against a threshold is the
        /// same decision the file's header makes about sawtooths, for the same reason: a
        /// thresholded pulse has infinite bandwidth and aliases hard, and every partial it
        /// folds back comes down as an inharmonic tone that is not in the music.
        ///
        /// It also makes duty a real spectral parameter rather than a preset. At d = 1/2
        /// every even term vanishes (sin(n·pi/2) is zero for even n) and you get the odd-only
        /// spectrum of a square, which is why that duty sounds hollow. At d = 1/8 nothing
        /// vanishes until the eighth, so the tone is thin and dense — the classic lead.
        private static Partial[] PulseParts(float duty, int count)
        {
            var parts = new System.Collections.Generic.List<Partial>(count);
            float fundamental = Mathf.Abs(Mathf.Sin(Mathf.PI * duty));
            if (fundamental < 1e-4f) fundamental = 1f;
            for (int n = 1; n <= count; n++)
            {
                float w = Mathf.Abs(Mathf.Sin(n * Mathf.PI * duty)) / n;
                // A partial the duty nulls out is DROPPED, not kept at zero: the anti-alias
                // loop takes the highest CONTIGUOUS run of partials under Nyquist, so a zero
                // sitting in the middle would still occupy a slot and cost a sine per sample
                // for silence.
                if (w / fundamental < 0.012f) continue;
                parts.Add(new Partial(n, w / fundamental));
            }
            return parts.ToArray();
        }

        /// Does a chord on this instrument become an arpeggio? ScoreSynth asks, because a
        /// chord only exists as several notes at once and that is the thing being replaced.
        public static bool Arpeggiates(Instrument i) => Bank[(int)i].Arpeggiates;

        /// Does this instrument HOLD a note, or only decay away from it? ScoreSynth needs to
        /// know: a sustaining voice given a chord of four notes is four times the energy for
        /// as long as the bar lasts, where a plucked one is four transients that are gone.
        public static bool Sustains(Instrument i) => Bank[(int)i].Sustain > 0.001f;

        /// The longest a note of this instrument can ring on past its written end.
        /// ScoreSynth.ReleaseTail must clear the largest of these — see LongestRelease.
        public static float ReleaseOf(Instrument i) => Bank[(int)i].Release;

        /// How long this instrument takes to arrive. Exposed because "nothing slow-attacking
        /// carries a tune" is the rule the ensembles are built on (see ScoreSynth.Ensembles),
        /// and a rule stated only in a comment is a rule the next ensemble breaks.
        public static float AttackOf(Instrument i) => Bank[(int)i].Attack;

        /// The worst case across the whole bank, so the buffer-sizing rule cannot go stale
        /// when a patch is edited. This used to be a hand-copied constant with a comment
        /// asking the next person to remember; asking the table is the same answer and cannot
        /// be forgotten.
        public static float LongestRelease()
        {
            float worst = 0f;
            for (int i = 0; i < Bank.Length; i++) worst = Mathf.Max(worst, Bank[i].Release);
            return worst;
        }

        /// Render one note into `buffer`, additively.
        ///
        /// `startSec` may land mid-sample and `durSec` is the WRITTEN length; the envelope's
        /// release runs past it, which is why the tail is allowed to overrun into the notes
        /// after it. That overlap is what makes a line legato instead of a row of separate
        /// events, and the ledger records the written length rather than the acoustic one.
        public static void Render(float[] buffer, float startSec, float durSec,
                                  float freq, float volume, Instrument instrument)
        {
            if (buffer == null || durSec <= 0.001f || volume <= 0.0001f || freq <= 1f) return;

            Patch p = Bank[(int)instrument];
            float dec = p.DecayScale > 0f
                ? Mathf.Clamp(durSec * p.DecayScale, p.DecayMin, p.DecayMax)
                : p.DecayMin;
            float atk = p.Attack, sus = p.Sustain, rel = p.Release;

            Partial[] parts = p.Parts;
            float freqB = p.DetuneCents > 0f ? freq * Mathf.Pow(2f, p.DetuneCents / 1200f) : 0f;

            // Partials above Nyquist are DROPPED rather than folded — the whole anti-aliasing
            // strategy, and it costs one comparison each. It matters more with ratios than it
            // did with harmonics: a marimba's top partial is 9.2x the fundamental, so a note
            // at MIDI 84 puts it near 9.6 kHz and the one above that would fold.
            int partials = 0;
            for (int h = 0; h < parts.Length; h++)
                if (freq * parts[h].Ratio < SampleRate * 0.45f) partials = h + 1;
            if (partials == 0) return;

            // ── THE PITCH ROLLOFF, APPLIED ONCE PER NOTE ───────────────────────────────
            //
            // Each partial is attenuated by a one-pole lowpass at its OWN frequency, so a
            // note high in the range loses its upper harmonics automatically. This is why a
            // real instrument's top octave is round rather than piercing.
            //
            // ── NORMALISE BY THE RAW WEIGHTS, NOT THE FILTERED ONES ────────────────────
            //
            // This divided by the sum of the FILTERED weights, which quietly undid the
            // filter: a note the lowpass cut hard had its gain scaled up to compensate, so
            // the rolloff changed the timbre and never the level. Measured, a C6 lead came
            // out 1.65x louder than a G2 bass purely from this — which is why the low end
            // was reported as too quiet, and why the score had only 3.4% of its energy below
            // 120 Hz with two tracks at literally zero.
            var w = new float[partials];
            float raw = 0f;
            for (int h = 0; h < partials; h++)
            {
                float fh = freq * parts[h].Ratio / p.Cutoff;
                w[h] = parts[h].Weight / (1f + fh * fh);
                raw += parts[h].Weight;
            }
            if (raw <= 0f) return;
            float gain = volume * p.Gain / raw;
            float damp = p.Damp;

            int start = Mathf.Max(0, Mathf.RoundToInt(startSec * SampleRate));
            int total = Mathf.RoundToInt((durSec + rel) * SampleRate);
            if (start >= buffer.Length) return;

            // The breath filter's state, carried across the note. A one-pole over hashed
            // noise: white noise is hiss, and hiss is a broken speaker rather than a player.
            // One pole at DacHz, as a fraction of the sample rate so the offline 44.1 kHz
            // render and the game's 22,050 get the same filter rather than the same number.
            float dacLp = 0f;
            float dacK = p.DacHz > 0f ? Mathf.Clamp01(p.DacHz / SampleRate * 6.283f) : 0f;

            float breathLp = 0f, breathLp2 = 0f;
            bool hasBreath = p.BreathHit > 0f || p.BreathHold > 0f;
            // ── TWO POLES AT 900 Hz, NOT ONE AT 1600 ────────────────────────────────────
            //
            // A single pole falls at 6 dB an octave, which leaves a hashed source with
            // audible energy all the way to Nyquist — and what that sounds like is HISS, not
            // breath. Measured on the first render: the two wind ensembles put 3.3% and 5.3%
            // of their spectrum above 4 kHz where every other ensemble was at 0.1%, which is
            // the whole "nothing here is bright" rule broken by the one thing in the file
            // that is not a sine.
            //
            // Cascading two poles doubles the slope to 12 dB an octave and moves the corner
            // down to where a player's air actually sits. Expressed as a fraction of the
            // sample rate so the offline 44.1 kHz render and the game's 22,050 get the same
            // filter rather than the same coefficient.
            float breathK = Mathf.Clamp01(900f / SampleRate * 6.283f);

            float vibRad = p.VibRate * 2f * Mathf.PI;
            float tremRad = p.TremRate * 2f * Mathf.PI;
            float invRate = 1f / SampleRate;

            for (int i = 0; i < total; i++)
            {
                int idx = start + i;
                if (idx >= buffer.Length) break;
                float t = i * invRate;

                float env = Envelope(t, durSec, atk, dec, sus, rel);
                // ── A CHIP FADE IS A STAIRCASE ──────────────────────────────────────────
                // The Game Boy's volume register is four bits and is stepped on a timer, so
                // a fade moves in sixteen jumps. Quantising here rather than smoothing is
                // the whole of it — hearing the steps is most of what makes a chip envelope
                // sound like one, and it is completely inaudible as "distortion" because the
                // steps are level changes, not waveform damage.
                if (p.EnvSteps > 0)
                    env = Mathf.Ceil(env * p.EnvSteps) / p.EnvSteps;
                if (env <= 0.00005f) { if (t > durSec) break; else continue; }

                // A TRACKER MOVES ON A TICK. Pitch and volume modulation are written into
                // registers once per frame, so a chip vibrato is held-jumped-held rather
                // than continuous. A smooth LFO is the clearest tell that something is
                // imitating a chip instead of behaving like one.
                float mt = p.TickHz > 0f ? Mathf.Floor(t * p.TickHz) / p.TickHz : t;

                // ── VIBRATO ARRIVES LATE ───────────────────────────────────────────────
                // Nobody starts a note already wobbling, and an LFO that does is the single
                // clearest tell that a wind part is synthesised. Ramped in over a quarter of
                // a second after the delay rather than switched on, for the same reason.
                float f = freq, fB = freqB;
                if (p.VibCents > 0f && mt > p.VibDelay)
                {
                    float ramp = Mathf.Clamp01((mt - p.VibDelay) * 4f);
                    float cents = p.VibCents * ramp * Mathf.Sin(vibRad * (mt - p.VibDelay));
                    float bend = Mathf.Pow(2f, cents / 1200f);
                    f *= bend;
                    if (fB > 0f) fB *= bend;
                }

                float amp = env;
                if (p.TremDepth > 0f)
                    amp *= 1f - p.TremDepth * 0.5f * (1f - Mathf.Cos(tremRad * mt));

                float s = 0f;
                for (int h = 0; h < partials; h++)
                {
                    // THE TIME ROLLOFF, measured in RATIO rather than harmonic number. A
                    // partial at 9.2x fades nine times faster than the fundamental, which is
                    // what a struck bar does: the wooden clack is the top partials, and it is
                    // gone within a tenth of a second, leaving the pitch behind.
                    float a = w[h] * Mathf.Exp(-t * damp * (parts[h].Ratio - 1f));
                    if (a < 0.0002f) continue;
                    s += a * Mathf.Sin(2f * Mathf.PI * f * parts[h].Ratio * t);
                    if (fB > 0f)
                        s += a * Mathf.Sin(2f * Mathf.PI * fB * parts[h].Ratio * t);
                }
                if (fB > 0f) s *= 0.5f;   // two oscillators, same total level

                if (hasBreath)
                {
                    // Hashed from the note-relative index, NOT from the buffer position, so a
                    // note renders identically wherever ScoreSynth's chunking puts it. See
                    // RuntimeScoreTests.RenderingInChunksMatchesRenderingInOneGo.
                    breathLp += breathK * (Noise(i) - breathLp);
                    breathLp2 += breathK * (breathLp - breathLp2);
                    // Loudest at the attack and settling to a whisper — a player's breath is
                    // an event at the start of a note, not a constant.
                    float hit = t < atk * 3f ? 1f - t / Mathf.Max(0.0001f, atk * 3f) : 0f;
                    // x2 because two poles cost about half the amplitude at these corners;
                    // the patch numbers are the level you want to HEAR, not the level of the
                    // noise before it was filtered twice.
                    s += breathLp2 * 2f * (p.BreathHold + p.BreathHit * hit * hit);
                }

                // ── FOUR BITS, AND IT HAS TO HAPPEN BEFORE THE ENVELOPE ────────────────
                //
                // The wave channel holds thirty-two 4-bit nibbles, so the quantisation is a
                // property of the WAVEFORM — the same sixteen levels whatever the volume is.
                // Applying it after the envelope would quantise the output instead, which
                // gets quieter and coarser together and is just noise on a fade-out. Here it
                // is a fixed, faint grain on the tone, which is what it sounds like on the
                // hardware.
                if (p.Bits > 0)
                {
                    float levels = (1 << (p.Bits - 1)) - 0.5f;
                    s = Mathf.Round(s * levels) / levels;
                }

                // The output filter, after the quantiser because that is where it sits in
                // the hardware and because the quantiser is what it is there to tame.
                if (dacK > 0f) { dacLp += dacK * (s - dacLp); s = dacLp; }

                buffer[idx] += s * gain * amp;
            }
        }

        /// Deterministic value noise from an integer. A hash rather than a generator because
        /// the same note must render the same samples every time, from any starting index —
        /// a stateful PRNG would make a note's breath depend on how many notes came before it.
        private static float Noise(int i)
        {
            uint x = (uint)i * 2654435761u;
            x ^= x >> 15; x *= 2246822519u;
            x ^= x >> 13; x *= 3266489917u;
            x ^= x >> 16;
            return (x & 0xFFFFu) * (1f / 32767.5f) - 1f;
        }

        /// ADSR, with the release measured from the END of the written note.
        ///
        /// THE ATTACK IS CURVED, NOT LINEAR. A linear ramp has a corner at the top, and a
        /// corner in an envelope is a click you hear as an edge on the note. `1-(1-x)^2`
        /// arrives flat, which is both softer and closer to what a bow or a breath does.
        private static float Envelope(float t, float dur, float a, float d, float s, float r)
        {
            if (t < 0f) return 0f;
            if (t < dur)
            {
                if (t < a)
                {
                    if (a <= 0f) return 1f;
                    float k = t / a;
                    return 1f - (1f - k) * (1f - k);
                }
                if (t < a + d)
                {
                    float k = (t - a) / Mathf.Max(0.0001f, d);
                    return Mathf.Lerp(1f, s, k);
                }
                return s;
            }
            // Released. Start from wherever the envelope actually was, so a note shorter than
            // its own attack does not click by releasing from a level it never reached.
            float atEnd = dur < a ? (a <= 0f ? 1f : 1f - (1f - dur / a) * (1f - dur / a))
                        : dur < a + d ? Mathf.Lerp(1f, s, (dur - a) / Mathf.Max(0.0001f, d))
                        : s;
            float k2 = (t - dur) / Mathf.Max(0.0001f, r);
            return atEnd * Mathf.Max(0f, 1f - k2) * Mathf.Max(0f, 1f - k2);
        }
    }
}

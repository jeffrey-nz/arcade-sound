// arcade-sound profile MooMash (Moo Mash's additive synth). Moved from moomash-godot
// tools/sound/ (a5b4f98), which had it from the Unity game's Assets/Scripts/MooMash/Audio at
// the tag unity-final. Nothing but the namespace changed: the arithmetic is the fork's, on the
// Unity shim (Profiles/Unity), and renders bit-identical to it (docs/ENGINE.md, "Profiles").
//
// Scheduling a written piece onto the synth bank. No samples, no licensing, no payload.
//
// WHAT THIS REPLACED, AND WHY. The first version of this file synthesised Karplus-Strong
// plucked strings — a reasonable choice on its own terms, and the wrong one for this project,
// because MooMash had ALREADY solved the instrument question and I had not looked. Commit
// c9734c5 works out that a mallet bar's character is entirely in where its second mode sits
// (glockenspiel 1:2.76, marimba 1:4, xylophone 1:3 — "the tuning is the instrument"), and
// SynthVoices carries that result with the measurements that produced it. Writing a second
// synthesiser beside it would have been a worse instrument AND a divergence.
//
// So the voices are SynthVoices' and this file is only the scheduler: it walks the note data,
// decides WHICH INSTRUMENT plays which staff and how loud, and hands each note over.
//
// WHY NOT THE SAMPLE BANK. MooMash's Kontakt bank is rendered from Session Guitarist Picked
// Acoustic, Strummed Acoustic 2 and Albion strings — licensed libraries. Shipping a rendered
// PERFORMANCE is what those licences are for; shipping the per-note bank inside a WebGL build,
// where the WAVs are extractable from WebGL.data.unityweb, is not.

namespace ArcadeSound.Profiles.MooMash
{
    using ArcadeSound.Profiles.Unity;

    public static class ScoreSynth
    {
        /// 22,050 Hz mono. A marimba's top partial is 9.2x the fundamental, so this is not
        /// free — above about MIDI 84 the highest bar modes fall past the anti-alias limit and
        /// are dropped, which costs a little sparkle at the very top of the range. It buys
        /// double the music resident in the same memory, and a rendered piece is the largest
        /// single allocation the game makes. Dropped partials are silent; folded ones would
        /// whine, and SynthVoices drops.
        public const int SampleRate = 22050;

        /// ── THE WHOLE SCORE PLAYS SLOWER THAN IT IS WRITTEN ─────────────────────────────
        ///
        /// Asked for directly: slow the music down. This is the one dial that does it, and it
        /// is applied in exactly two places — Collect, which converts beats to seconds, and
        /// SampleLength, which sizes the buffer from the same arithmetic. Both must use it or
        /// a piece renders longer than the buffer it was given and the end is simply cut off.
        ///
        /// 0.85 is a real change and not a subtle one: a minuet marked 120 plays at 102, and
        /// Satie's 60 becomes 51. It is short of the point where a piece stops holding
        /// together — below about 0.75 the phrases stop connecting to each other and slow
        /// music becomes separate notes near each other, which is a different and worse thing
        /// than restful.
        ///
        /// WHAT IT DOES NOT TOUCH is the SELECTION rule. RuntimeScore.IsCalm reads `bpm` and
        /// `NotesPerSecond`, which are properties of the WRITING, and comparing them against a
        /// threshold meant for sounding music would now be wrong by exactly this factor — so
        /// IsCalm scales them itself rather than having the thresholds quietly drift.
        public const float TempoScale = 0.85f;

        /// How many notes a second a chip arpeggio cycles at. See Collect — the hardware
        /// runs this at 50-60 and fuses the chord into a buzz; sixteen keeps the ripple
        /// audible, which suits a soft score and still reads as nothing but a chip.
        public const float ArpHz = 16f;

        /// How long a note may ring past its written length, in seconds.
        ///
        /// It is the buffer headroom that keeps the last note of a piece from being clipped
        /// mid-decay — and, since the master chain gained a room, the headroom the reverb tail
        /// needs as well. Both are asked for rather than remembered: SynthVoices.LongestRelease
        /// reads the patch table, so editing an envelope cannot leave this stale, which is
        /// what a hand-copied constant with a comment saying "keep this in sync" always
        /// eventually does.
        public static float ReleaseTail => SynthVoices.LongestRelease() + Bloom.TailSeconds;

        /// Keyboard transcriptions occasionally carry a ledger-line note three or four octaves
        /// out that is a notation artefact rather than an intention. ScoreImporter folds to
        /// 28-96 for exactly this and the same bound is right here.
        private const int LowestMidi = 28;
        private const int HighestMidi = 96;

        /// The four staves of a transcription, as JOBS rather than as sounds.
        ///
        /// This distinction is the whole point of the file. `Lead` is a role in an
        /// arrangement; a flute is a thing that makes a noise. SynthVoices used to fuse them
        /// — its enum was literally Lead/Comp/Bass/Pluck — which meant the corpus had exactly
        /// one possible orchestration, and sixty-four pieces played through it sounded like
        /// sixty-four pieces played through one instrument, because they were.
        public enum Role { Lead, Comp, Bass, Bass2 }

        /// THE BASS SITS WELL FORWARD OF THE WRITTEN BALANCE, and this number was measured
        /// rather than chosen — see ScoreImporter, where the same correction is derived. The
        /// ear does not hear low frequencies as loudly as mid ones at the level a game plays
        /// at, so a balance that is right on paper comes out bass-light through a phone.
        ///
        /// The inner part sits BACK: an inner line as loud as the tune stops being an inner
        /// line. All four weights are ScoreImporter's, so a piece performs the same whether
        /// it is rendered offline or in the game.
        private const float MelodyWeight = 1.00f;
        private const float Melody2Weight = 0.62f;
        private const float BassWeight = 1.35f;
        private const float Bass2Weight = 1.00f;

        public static float RoleWeight(Role role)
        {
            switch (role)
            {
                case Role.Comp:  return Melody2Weight;
                case Role.Bass:  return BassWeight;
                case Role.Bass2: return Bass2Weight;
                default:         return MelodyWeight;
            }
        }

        /// ── AN ENSEMBLE IS FOUR INSTRUMENTS AND FOUR TRIMS ──────────────────────────────
        ///
        /// The trims are not decoration. A flute holds its note for the whole bar and a
        /// plucked harp is gone in a second, so at the same nominal level the flute carries
        /// several times the energy — SynthVoices.Gain corrects most of that per instrument,
        /// and what is left is the balance of THIS combination, which is a different question.
        /// A reed lead over a guitar wants less lead than a music box over a pad does.
        public struct Ensemble
        {
            public string Name;
            public SynthVoices.Instrument Lead, Comp, Bass, Bass2;
            public float LeadTrim, CompTrim, BassTrim, Bass2Trim;

            public SynthVoices.Instrument For(Role role)
            {
                switch (role)
                {
                    case Role.Comp:  return Comp;
                    case Role.Bass:  return Bass;
                    case Role.Bass2: return Bass2;
                    default:         return Lead;
                }
            }

            public float Trim(Role role)
            {
                switch (role)
                {
                    case Role.Comp:  return CompTrim;
                    case Role.Bass:  return BassTrim;
                    case Role.Bass2: return Bass2Trim;
                    default:         return LeadTrim;
                }
            }
        }

        /// ── SEVEN WAYS TO ORCHESTRATE THE SAME CORPUS ───────────────────────────────────
        ///
        /// Every one of these is a cozy-soundtrack combination rather than a general-purpose
        /// quartet: something plucked or struck carrying the tune or answering it, something
        /// warm underneath, and an upright bass at the bottom of most of them because that is
        /// what holds a small acoustic group together.
        ///
        /// TWO RULES THEY ALL FOLLOW, and both are audible the moment one is broken:
        ///
        ///   * NOTHING SLOW-ATTACKING GETS THE LEAD. WarmPad takes three-tenths of a second
        ///     to arrive; a melody played on it is a melody with no rhythm in it at all. The
        ///     pads only ever appear on Comp and Bass2.
        ///   * AT MOST ONE SUSTAINING VOICE IN THE TREBLE. Two things holding through the
        ///     same bar is a wash — it is the exact texture the "struck wood is what makes
        ///     the score light" note in SynthVoices was protecting, and it is still right,
        ///     even though the conclusion it drew (make everything struck) was not.
        ///
        /// The Bass2 staff takes the pads and the pedals because that is what it usually is:
        /// on 35 of the 55 pieces with inner parts it is a held line rather than a walking
        /// one, which is what a pad is for.
        public static readonly Ensemble[] Ensembles =
        {
            // The music box over a harp — nearest to what the score sounded like before this
            // pass, kept because it suits the Gymnopedies better than anything else here.
            new Ensemble { Name = "cottage",
                Lead = SynthVoices.Instrument.MusicBox,   Comp = SynthVoices.Instrument.Harp,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.WarmPad,
                LeadTrim = 1.00f, CompTrim = 0.90f, BassTrim = 1.00f, Bass2Trim = 0.85f },

            // A breathy tune over picked nylon, which is the most Stardew thing in the file.
            new Ensemble { Name = "meadow",
                Lead = SynthVoices.Instrument.Flute,      Comp = SynthVoices.Instrument.NylonGuitar,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.Strings,
                LeadTrim = 1.05f, CompTrim = 1.00f, BassTrim = 1.00f, Bass2Trim = 0.75f },

            // Everything acoustic and everything short: the one ensemble with no sustaining
            // voice anywhere in it, so the busier pieces have somewhere to go that does not
            // turn into soup.
            new Ensemble { Name = "orchard",
                Lead = SynthVoices.Instrument.NylonGuitar, Comp = SynthVoices.Instrument.Marimba,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.Harp,
                LeadTrim = 1.05f, CompTrim = 0.92f, BassTrim = 1.00f, Bass2Trim = 0.88f },

            // The reed box. Beating reeds over a picked ground is a village-hall sound and it
            // is the warmest thing available; the lead is trimmed back hard because a held
            // reed will eat a plucked accompaniment alive if it is not.
            new Ensemble { Name = "hearth",
                Lead = SynthVoices.Instrument.Reed,       Comp = SynthVoices.Instrument.NylonGuitar,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.BassPad,
                LeadTrim = 0.92f, CompTrim = 1.05f, BassTrim = 1.00f, Bass2Trim = 0.80f },

            // Vibraphone with the motor on, over a pad. The dreamiest of the seven and the
            // one that suits a slow 3/4 best.
            new Ensemble { Name = "brook",
                Lead = SynthVoices.Instrument.Vibraphone, Comp = SynthVoices.Instrument.WarmPad,
                Bass = SynthVoices.Instrument.Harp,       Bass2 = SynthVoices.Instrument.UprightBass,
                LeadTrim = 1.00f, CompTrim = 0.80f, BassTrim = 1.00f, Bass2Trim = 0.95f },

            // Pan pipes over harp — hollow and open, for the hymns and the chorales.
            new Ensemble { Name = "lantern",
                Lead = SynthVoices.Instrument.PanFlute,   Comp = SynthVoices.Instrument.Harp,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.Strings,
                LeadTrim = 1.05f, CompTrim = 0.95f, BassTrim = 1.00f, Bass2Trim = 0.72f },

            // The bright one, and the only place the celesta appears. Deliberately last: it
            // is a garnish, and a whole session of it would be a jewellery box.
            new Ensemble { Name = "toybox",
                Lead = SynthVoices.Instrument.Celesta,    Comp = SynthVoices.Instrument.Marimba,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.NylonGuitar,
                LeadTrim = 0.95f, CompTrim = 0.92f, BassTrim = 1.00f, Bass2Trim = 0.88f },

            // ── THREE MORE ACOUSTIC ENSEMBLES, WHERE THE GAME BOY ONES WERE ─────────────
            //
            // These three were chip ensembles until 2026-10-02 (handheld: pulse lead over a
            // narrow-pulse arpeggio; cartridge: square lead over nylon; pocket: marimba over a
            // 4-bit wave arpeggio) — all three over CHIP BASS, a 25% pulse at four bits. On a
            // phone, the first thing the Godot port was played on, it was heard as "a chainsaw",
            // and the reason is the speaker rather than the patch: a phone cannot reproduce a
            // bass fundamental, so what is left of a pulse bass is its upper harmonics, buzzing,
            // under a sixteen-a-second arpeggio ripple. Measured alone (tools/sound.sh probe)
            // the chip voices were the only ones in the bank with energy above four times their
            // pitch; every acoustic voice measured zero there. The pocket ensemble alone carried
            // twelve of the jar's pieces, so a player met it constantly.
            //
            // KEPT IN THESE SLOTS, NOT REMOVED: a piece's ensemble is a hash over this array's
            // length (EnsembleFor), so deleting three entries would have re-orchestrated every
            // piece in the score to fix three. The chip VOICES are still in SynthVoices and
            // still tested; nothing plays them.

            // A flute over marimba — the meadow's breath with a wooden bounce under it.
            new Ensemble { Name = "skylark",
                Lead = SynthVoices.Instrument.Flute,      Comp = SynthVoices.Instrument.Marimba,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.Harp,
                LeadTrim = 1.05f, CompTrim = 0.92f, BassTrim = 1.00f, Bass2Trim = 0.88f },

            // Nylon guitar over harp, a pad underneath — where Sor's guitar lesson belongs.
            new Ensemble { Name = "porch",
                Lead = SynthVoices.Instrument.NylonGuitar, Comp = SynthVoices.Instrument.Harp,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.WarmPad,
                LeadTrim = 1.05f, CompTrim = 0.90f, BassTrim = 1.00f, Bass2Trim = 0.80f },

            // Marimba over picked nylon — the orchard turned round, and the brightest of the
            // everyday ensembles.
            new Ensemble { Name = "picnic",
                Lead = SynthVoices.Instrument.Marimba,     Comp = SynthVoices.Instrument.NylonGuitar,
                Bass = SynthVoices.Instrument.UprightBass, Bass2 = SynthVoices.Instrument.Harp,
                LeadTrim = 1.00f, CompTrim = 0.95f, BassTrim = 1.00f, Bass2Trim = 0.85f },
        };

        /// The ensemble a piece is orchestrated for — the same one every time it is rendered.
        ///
        /// DERIVED FROM THE ID, NOT DRAWN AT RANDOM, and the reason is not taste. A session
        /// hears a shuffled subset of the corpus, so a random ensemble would make the same
        /// piece a different arrangement on every launch — which sounds like the game is
        /// unsure what it is, and makes the level report, the silence check and any listening
        /// pass measure something that no longer exists by the time it is read. A hash of the
        /// id gives spread across the corpus AND reproducibility, which are the two things
        /// wanted, and randomness only ever gives the first.
        /// Can this ensemble's lead be handed a chord without turning to mush?
        ///
        /// ── WHAT A SUSTAINED LEAD DOES TO A CHORD, AND WHY IT IS NOT A TUNING ───────────
        ///
        /// Reported as Au Clair de la Lune sounding "staticy". A spectrogram shows every
        /// partial broken into a dotted line, the beading getting finer the higher the
        /// harmonic — and rendering the SAME piece on two ensembles isolates it completely:
        /// on `cottage`, whose lead is a struck music box, the partials are solid; on
        /// `hearth`, whose lead is a sustained reed, they are beaded. Same notes, same
        /// tempo, same master chain.
        ///
        /// The mechanism is EQUAL TEMPERAMENT and it is not a defect anywhere else. A chord
        /// is built of octaves, fifths and thirds, so its notes share partials — one note's
        /// second harmonic lands on another's fundamental. Tempered, those coincidences are
        /// a few cents apart rather than exact (a tempered major third is 14 cents wide), so
        /// each one beats, and the beat rate multiplies with harmonic number.
        ///
        /// A STRUCK VOICE NEVER LETS IT ESTABLISH. Its partials are damped hard — the music
        /// box loses them in a fraction of a second — so the beat has nothing left to
        /// modulate. A sustained voice with low damping and a full harmonic series holds
        /// every one of those partials at strength for the whole bar, which is precisely the
        /// condition for the beating to become the loudest thing in the sound.
        ///
        /// So it is not a bug in the reed and there is nothing to fix in the bank. It is a
        /// combination that must not be dealt: a piece whose top staff carries chords cannot
        /// go to an ensemble that sustains the lead. That is the third orchestration rule,
        /// alongside "nothing slow-attacking gets the lead" and "at most one sustaining
        /// voice in the treble", and like both of those it is asserted in SynthBankTests.
        public static bool CanLeadChords(Ensemble band) => !SynthVoices.Sustains(band.Lead);

        public static Ensemble EnsembleFor(SongPiece piece)
        {
            var band = HashedEnsemble(piece?.id);
            if (piece == null || !piece.HasChordalMelody || CanLeadChords(band)) return band;

            // Walk on from the hashed choice rather than jumping to a fixed fallback, so the
            // spread across ensembles survives: two chordal pieces that hash differently
            // still land differently, they just skip the ones that cannot hold a chord.
            int start = IndexOf(band);
            for (int i = 1; i <= Ensembles.Length; i++)
            {
                var next = Ensembles[(start + i) % Ensembles.Length];
                if (CanLeadChords(next)) return next;
            }
            return band;   // no struck-lead ensemble exists at all; the tests forbid this
        }

        private static int IndexOf(Ensemble band)
        {
            for (int i = 0; i < Ensembles.Length; i++)
                if (Ensembles[i].Name == band.Name) return i;
            return 0;
        }

        /// By id, so the editor's offline renderer — which has its own Piece type and never
        /// sees a SongPiece — orchestrates a file exactly as the game orchestrates the same
        /// piece out of the bundle. Two renderers that disagree about the arrangement is the
        /// divergence this whole bank was moved into the runtime assembly to avoid.
        ///
        /// ── AND IT HAS TO LOOK THE PIECE UP, NOT JUST HASH THE NAME ─────────────────────
        ///
        /// The chordal rule above needs the NOTES, which an id does not carry. When this
        /// simply hashed the string it stopped agreeing with the SongPiece overload the
        /// moment that rule was added — the offline render would have played a chordal piece
        /// on a sustained lead while the game played it on a struck one, which is the exact
        /// divergence this pair of methods exists to prevent.
        ///
        /// APieceIsAlwaysOrchestratedTheSameWay caught it within one run of adding the rule,
        /// which is the whole argument for having written that test: the two paths look
        /// obviously equivalent and are not.
        public static Ensemble EnsembleFor(string id)
        {
            if (string.IsNullOrEmpty(id)) return Ensembles[0];
            foreach (var p in SongLibrary.Pieces)
                if (p.id == id) return EnsembleFor(p);
            // Not in the bundle — a loose file in the editor's Scores~ folder. The hash is
            // all there is, and a piece the game cannot play cannot disagree with it.
            return HashedEnsemble(id);
        }

        /// The raw draw, before any rule is applied to it.
        private static Ensemble HashedEnsemble(string id)
        {
            if (string.IsNullOrEmpty(id)) return Ensembles[0];
            // FNV-1a. Not for its distribution — anything would do over seven buckets — but
            // because it is stable across platforms and runs, which string.GetHashCode is
            // explicitly not: .NET randomises it per process, so using it here would have
            // reintroduced exactly the per-launch instability this method exists to avoid.
            uint h = 2166136261u;
            foreach (char c in id) { h ^= c; h *= 16777619u; }
            return Ensembles[h % (uint)Ensembles.Length];
        }

        public static float MidiToFreq(int midi) => 440f * Mathf.Pow(2f, (midi - 69) / 12f);

        /// One scheduled strike.
        public struct ScheduledNote
        {
            public float StartSeconds;
            public float Seconds;
            public int[] Midis;
            public SynthVoices.Instrument Instrument;
            public float Volume;
        }

        /// Flatten a piece into strikes, in time order across both staves.
        ///
        /// WHY A SCHEDULE RATHER THAN A SAMPLE WINDOW. The obvious way to spread a render
        /// across frames is to render samples [a,b) each frame, and it is wrong: a struck note
        /// writes its whole ring in one go, so any note overlapping two windows is STRUCK
        /// TWICE and the piece comes out doubled wherever the chunk boundaries fell. Chunking
        /// by NOTE makes each strike happen exactly once however the work is divided.
        public static ScheduledNote[] Schedule(SongPiece piece) => Schedule(piece, null, TempoScale);

        /// With the ensemble and the tempo stated, for the beds that do not want the
        /// defaults — see RuntimeScore, where the menu asks for both.
        public static ScheduledNote[] Schedule(SongPiece piece, Ensemble? ensemble, float tempo)
        {
            if (piece == null) return System.Array.Empty<ScheduledNote>();

            var band = ensemble ?? EnsembleFor(piece);
            var notes = new System.Collections.Generic.List<ScheduledNote>();
            // FOUR STAVES, FOUR INSTRUMENTS. A different envelope separates two lines far
            // better than level alone can: four staves through one patch is four copies of one
            // instrument at different pitches, and the arrangement then has to be carried
            // entirely by volume.
            Collect(notes, piece.MelodyEvents, piece.bpm, band, Role.Lead, tempo);
            Collect(notes, piece.Melody2Events, piece.bpm, band, Role.Comp, tempo);
            Collect(notes, piece.BassEvents, piece.bpm, band, Role.Bass, tempo);
            Collect(notes, piece.Bass2Events, piece.bpm, band, Role.Bass2, tempo);
            notes.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));
            return notes.ToArray();
        }

        /// Seconds per written beat, AT PLAYING TEMPO. Every conversion from beats to time
        /// goes through here so the slowdown cannot be applied in one place and forgotten in
        /// another — which would size a buffer for one tempo and fill it at a different one.
        public static float SecondsPerBeat(float bpm, float tempo = TempoScale)
            => 60f / (Mathf.Max(1f, bpm) * Mathf.Max(0.05f, tempo));

        /// ── THE TITLE SCREEN HAS ITS OWN TEMPO, AND IT IS THE SLOWEST IN THE GAME ───────
        ///
        /// This was 1.0 — the menu playing at written tempo — on the reasoning that the jar's
        /// slowdown exists so a game about dropping a cow is not hurried, and a title screen
        /// is the opposite situation. That reasoning is sound and it produced a menu nobody
        /// wanted: a march at 140 over a bright bank, met before you have pressed anything.
        ///
        /// 0.80, so the menu is slower than the jar rather than faster. The value of having
        /// this number at all is unchanged — it is the only reason the two beds can be scored
        /// differently — and what it is set to is a taste decision that has now gone both
        /// ways. Kept as its own constant precisely so it can.
        public const float MenuTempoScale = 0.80f;

        /// INTERNAL-BY-CONVENTION, PUBLIC BY NECESSITY: the arpeggio decision is made here
        /// and nowhere else, and a test that could only see the finished buffer would be
        /// asserting about a rendered pulse wave rather than about the technique.
        public static void Collect(System.Collections.Generic.List<ScheduledNote> into,
                                    NoteEvent[] events, float bpm, Ensemble band, Role role,
                                    float tempo = TempoScale)
        {
            if (events == null) return;
            var instrument = band.For(role);
            float weight = RoleWeight(role) * band.Trim(role);
            // A SUSTAINING VOICE SHARES A CHORD DIFFERENTLY FROM A PLUCKED ONE. Three struck
            // notes are three transients that decay past each other, so dividing by the root
            // is about right; three HELD notes are three times the energy for the whole bar,
            // and the same rule leaves a pad chord roughly 70% too loud. Measured on the
            // chorales, where the pads carry four-note chords for whole bars at a time.
            float spread = SynthVoices.Sustains(instrument) ? 0.80f : 0.50f;
            bool arpeggiates = SynthVoices.Arpeggiates(instrument);
            float secondsPerBeat = SecondsPerBeat(bpm, tempo);
            float beat = 0f;

            for (int e = 0; e < events.Length; e++)
            {
                var ev = events[e];
                float start = beat * secondsPerBeat;
                beat += ev.Beats;
                if (ev.IsRest) continue;

                float seconds = ev.Beats * secondsPerBeat;

                // ── A CHIP CANNOT PLAY A CHORD, SO IT PLAYS ALL OF IT VERY FAST ─────────
                //
                // The Game Boy has two pulse channels. A triad needs three, and a piece of
                // four-part keyboard writing needs rather more than that, so composers did
                // the thing the format is now known for: cycle a chord's notes on ONE
                // channel, many times a second, until the ear stops hearing an alternation
                // and starts hearing a chord with a shimmer on it.
                //
                // THIS IS THE TECHNIQUE, AND IT IS NOT A WAVEFORM. A square wave on its own
                // is a synthesiser sound and has been since long before this hardware; the
                // arpeggio is the thing you cannot mistake for anything else, because no
                // instrument that can hold a chord would ever produce it. Which is why it
                // lives here, in the scheduler, rather than in SynthVoices — a chord only
                // exists as several notes at once, and this is the file where an event
                // becomes notes.
                //
                // SIXTEEN A SECOND, WHERE THE HARDWARE RUNS AT FIFTY OR SIXTY. That fast the
                // three notes fuse into one buzzing timbre, which is authentic and is a hard
                // edge on a score that was just deliberately softened. At sixteen you hear
                // the individual notes ripple — nearer to a harp than to a buzz — and it
                // still reads instantly as a chip arpeggio because nothing else moves like
                // that. It also lands close to a demisemiquaver at these tempos, so it sits
                // inside the beat rather than across it.
                //
                // NOT DIVIDED DOWN FOR CHORD SIZE, unlike a stacked chord: only ever one
                // note sounds at a time, which is the entire point.
                if (arpeggiates && ev.Midis.Length > 1)
                {
                    float step = 1f / ArpHz;
                    int steps = Mathf.Max(1, Mathf.FloorToInt(seconds / step));
                    for (int k = 0; k < steps; k++)
                    {
                        into.Add(new ScheduledNote
                        {
                            StartSeconds = start + k * step,
                            // A HAIR LONGER THAN THE STEP, so consecutive notes overlap by a
                            // few milliseconds instead of butting end to end. Butted, every
                            // step is an envelope reaching zero and restarting — sixteen
                            // clicks a second, which is a rattle rather than an arpeggio.
                            Seconds = step * 1.08f,
                            Midis = new[] { ev.Midis[k % ev.Midis.Length] },
                            Instrument = instrument,
                            Volume = weight * ev.Level,
                        });
                    }
                    continue;
                }

                float volume = weight * ev.Level;
                if (ev.Midis.Length > 1) volume /= Mathf.Pow(ev.Midis.Length, spread);

                into.Add(new ScheduledNote
                {
                    StartSeconds = start,
                    Seconds = seconds,
                    Midis = ev.Midis,
                    Instrument = instrument,
                    Volume = volume,
                });
            }
        }

        /// Strike `count` notes from `from`. Returns the index reached.
        public static int RenderNotes(ScheduledNote[] schedule, float[] buffer, int from, int count)
        {
            if (schedule == null || buffer == null) return 0;
            SynthVoices.SampleRate = SampleRate;

            int end = Mathf.Min(from + count, schedule.Length);
            for (int i = from; i < end; i++)
            {
                var n = schedule[i];
                for (int m = 0; m < n.Midis.Length; m++)
                {
                    int midi = n.Midis[m];
                    while (midi > HighestMidi) midi -= 12;
                    while (midi < LowestMidi) midi += 12;
                    SynthVoices.Render(buffer, n.StartSeconds, n.Seconds,
                                       MidiToFreq(midi), n.Volume, n.Instrument);
                }
            }
            return end;
        }

        /// Total samples a piece needs, including the tail of its last note and its room.
        public static int SampleLength(SongPiece piece) => SampleLength(piece, TempoScale);

        public static int SampleLength(SongPiece piece, float tempo)
        {
            if (piece == null) return 0;
            // EVERY staff, via Voices — an inner part can outlast the outer ones, and sizing
            // the buffer from two of four would clip the end of the piece.
            float beats = 0f;
            foreach (var voice in piece.Voices) beats = Mathf.Max(beats, SongLibrary.TotalBeats(voice));
            float seconds = beats * SecondsPerBeat(piece.bpm, tempo) + ReleaseTail;
            return Mathf.CeilToInt(seconds * SampleRate);
        }

        /// ── THE ROOM ────────────────────────────────────────────────────────────────────
        ///
        /// A Schroeder reverb: four parallel comb filters into two series allpasses, which is
        /// the 1962 design and still the cheapest thing that sounds like a place rather than
        /// like an echo.
        ///
        /// WHY A SCORE THAT IS ALREADY SOFT NEEDS ONE. Every note in this bank is synthesised
        /// dry and lands in absolute silence, and absolute silence is the one acoustic
        /// property no room has. What that sounds like is not "clean" — it sounds SMALL, like
        /// each note is a separate event with nothing around it, which is precisely the
        /// quality the brief was asking to get rid of. A short warm room is most of the
        /// distance between a synthesiser and an instrument in a house.
        ///
        /// It also does something the note data cannot: it JOINS the voices. Four staves
        /// through four different instruments is a risk as much as an improvement — they can
        /// read as four things happening near each other rather than as an ensemble — and
        /// sharing one tail is what makes them sound like they are in the same place.
        ///
        /// DAMPED, which is the whole difference between warm and metallic. The one-pole in
        /// each comb's feedback path takes the top off every pass, so the tail gets darker as
        /// it fades — a real room, where soft furnishings absorb the high end first. Without
        /// it the tail keeps its brightness and rings like a stairwell.
        ///
        /// STATEFUL AND CHUNKABLE, for the same reason the note render is: WebGL has no
        /// threads, so a single pass over a five-million-sample buffer is a visible freeze on
        /// the one platform this whole exercise exists to serve. RuntimeScore drives it a
        /// slice per frame.
        public sealed class Bloom
        {
            /// How long the tail needs to fade out, in seconds — the headroom ReleaseTail
            /// must allow for, or a piece's reverb is cut off square at the end of the buffer,
            /// which is a click on every hand-over.
            public const float TailSeconds = 1.8f;

            /// How much of the wet signal is mixed in. Above about a third it stops sounding
            /// like a room and starts sounding like a cathedral, which is a different and
            /// much less cozy idea; below about a tenth it does nothing you can hear.
            ///
            /// Raised from 0.24 when the send was high-passed (below). MEASURED over the
            /// preview renders, the filtered send carries 0.41-0.57x the amplitude the whole
            /// signal did — this score is mostly under 300 Hz — so 0.24 would have been a
            /// quieter room rather than a cleaner one. 0.40 x ~0.47 lands the room about 2 dB
            /// under where it was, which is deliberate: less of it, and none of it in the mud.
            private const float Wet = 0.40f;

            /// ── THE ROOM IS FED THE TOP OF THE SIGNAL, NOT ALL OF IT ────────────────────
            ///
            /// MEASURED: this score puts 70-85% of its energy between 120 and 500 Hz. A
            /// reverb fed the whole of that returns it, smeared over a second and a half, into
            /// the gaps between the notes — so the bed never actually rests, and a continuous
            /// low-mid wash is most of what makes background music tiring to sit under. It is
            /// also precisely what buries the merge moos, which live in the same band.
            ///
            /// High-passing the SEND rather than the output keeps the dry balance exactly as
            /// the bank was measured for — the bass still sits x1.35 forward, the patch gains
            /// are untouched — and takes the smear out of the part of the room that was doing
            /// the damage. It is what a mix engineer does to a reverb bus and what a small
            /// furnished room does anyway: bass frequencies are absorbed and diffused far less
            /// cleanly than the top, so the audible tail of a living room IS mostly its treble.
            ///
            /// 300 Hz, i.e. below the body of the score and above almost nothing that carries
            /// tune. Lower and the mud comes back; much higher and the room stops sounding
            /// like it is around the instruments and starts sounding like a separate effect.
            ///
            /// TWO POLES, AND ONE WAS NOT ENOUGH — measured, not assumed. The combs are
            /// DAMPED (see Damping), so the room's own tail is already far longer at the
            /// bottom than at the top: a 160 Hz tone left 2.38x the tail a 1.6 kHz one did.
            /// A single pole at 300 Hz took that to 1.12x — six decibels of filter against a
            /// tail that outlives the treble by more than that, so the low end still won.
            /// Cascading two takes it to 0.54x, which is the room actually being fed the top
            /// of the signal rather than merely being fed slightly less of the bottom.
            public const float SendHz = 300f;
            /// The tail's length. 1.5s is a warm sitting room. Longer smears the tune.
            private const float Rt60 = 1.5f;
            /// The one-pole in the feedback path: higher is darker. This is the "soft
            /// furnishings" number.
            private const float Damping = 0.42f;

            /// MUTUALLY PRIME-ISH DELAYS, IN MILLISECONDS. Comb delays that share a factor
            /// reinforce each other at the frequencies they have in common, and what that
            /// sounds like is a pitch — a reverb with a note in it. These are the Freeverb
            /// lengths scaled to this project's rate.
            private static readonly float[] CombMs = { 29.7f, 34.1f, 37.9f, 41.3f };
            private static readonly float[] AllpassMs = { 5.0f, 1.7f };

            private readonly float[][] _comb;
            private readonly int[] _combAt;
            private readonly float[] _combFb, _combLp;
            private readonly float[][] _ap;
            private readonly int[] _apAt;
            /// The two one-poles whose outputs are SUBTRACTED in turn from the dry signal to
            /// make the send. Zero when the send is unfiltered — see the constructor.
            private readonly float _sendA;
            private float _sendLp1, _sendLp2;

            /// `sendHz` is a parameter ONLY so a test can build the same room without the
            /// send filter and compare the two. Nothing in the game passes it: what the
            /// filter is worth cannot be read off an absolute measurement of the filtered
            /// room, because the combs' damping already favours the bottom end by more than
            /// the filter removes. The comparison is the measurement.
            public Bloom(int sampleRate, float sendHz = SendHz)
            {
                _comb = new float[CombMs.Length][];
                _combAt = new int[CombMs.Length];
                _combFb = new float[CombMs.Length];
                _combLp = new float[CombMs.Length];
                for (int c = 0; c < CombMs.Length; c++)
                {
                    int n = Mathf.Max(1, Mathf.RoundToInt(CombMs[c] * 0.001f * sampleRate));
                    _comb[c] = new float[n];
                    // The feedback that gives this comb an RT60 of Rt60 seconds: -60 dB after
                    // Rt60/delay round trips. Derived rather than typed in, so changing the
                    // delays or the rate cannot silently change the tail length with them.
                    _combFb[c] = Mathf.Pow(10f, -3f * (n / (float)sampleRate) / Rt60);
                }
                // 1 - e^(-2*pi*f/sr): the one-pole that is -3 dB at sendHz, derived from the
                // rate rather than typed in, so the room does not change character if the
                // sample rate ever does. Zero means no filter at all: the lowpass then never
                // moves off zero and the send is the dry signal unaltered.
                _sendA = sendHz <= 0f
                       ? 0f
                       : 1f - Mathf.Exp(-2f * Mathf.PI * sendHz / sampleRate);
                _ap = new float[AllpassMs.Length][];
                _apAt = new int[AllpassMs.Length];
                for (int a = 0; a < AllpassMs.Length; a++)
                    _ap[a] = new float[Mathf.Max(1, Mathf.RoundToInt(AllpassMs[a] * 0.001f * sampleRate))];
            }

            /// Process `count` samples from `from`, in place. Returns the index reached.
            public int Process(float[] buffer, int from, int count)
            {
                if (buffer == null) return 0;
                int end = Mathf.Min(from + count, buffer.Length);
                float scale = 1f / _comb.Length;

                for (int i = from; i < end; i++)
                {
                    float dry = buffer[i];
                    float wet = 0f;

                    // What the room is fed: the dry signal minus its own low end, twice over.
                    // See SendHz for why one pass is not enough.
                    _sendLp1 += (dry - _sendLp1) * _sendA;
                    float stage = dry - _sendLp1;
                    _sendLp2 += (stage - _sendLp2) * _sendA;
                    float send = stage - _sendLp2;

                    for (int c = 0; c < _comb.Length; c++)
                    {
                        var line = _comb[c];
                        int at = _combAt[c];
                        float y = line[at];
                        wet += y;
                        _combLp[c] = y * (1f - Damping) + _combLp[c] * Damping;
                        line[at] = send + _combLp[c] * _combFb[c];
                        _combAt[c] = at + 1 >= line.Length ? 0 : at + 1;
                    }
                    wet *= scale;

                    // Allpass: flat in magnitude, so it thickens the echo density without
                    // colouring the tone. Two is enough at this tail length; more starts to
                    // smear the attacks, which is the one thing a soft score cannot spare.
                    for (int a = 0; a < _ap.Length; a++)
                    {
                        var line = _ap[a];
                        int at = _apAt[a];
                        float held = line[at];
                        line[at] = wet + held * 0.5f;
                        wet = held - wet;
                        _apAt[a] = at + 1 >= line.Length ? 0 : at + 1;
                    }

                    buffer[i] = dry + wet * Wet;
                }
                return end;
            }
        }

        /// The whole master chain in one call: the room, the trim, then the level. Used
        /// wherever the render does NOT need to be spread across frames (the editor tools,
        /// the tests). RuntimeScore drives the same stages itself, in slices — see its Render.
        public static float[] Master(float[] buffer)
        {
            if (buffer == null || buffer.Length == 0) return buffer;
            var bloom = new Bloom(SampleRate);
            bloom.Process(buffer, 0, buffer.Length);
            buffer = Trim(buffer);
            Normalise(buffer);
            return buffer;
        }

        /// ── DEAD AIR IS CUT OFF BOTH ENDS ───────────────────────────────────────────────
        ///
        /// THE BUG THIS EXISTS FOR: SILENCE BETWEEN TRACKS. Every clip is sized as
        /// `music + ReleaseTail`, and ReleaseTail is a WORST CASE — the longest release in
        /// the bank plus the reverb's longest tail, about 2.6 seconds. Almost no piece uses
        /// all of it: a harp chord is inaudible long before a warm pad's release would have
        /// finished. What is left over is real, literal silence, sitting at the end of the
        /// buffer, and the hand-over does not begin until the buffer ENDS.
        ///
        /// So the player heard the music stop, then a second or two of nothing, then the next
        /// piece. Nothing in the project could see it: the clip was the right length, it was
        /// playing, and the gap is INSIDE one track rather than between two, so even the
        /// silence-in-the-middle check (which stops at the last audible sample, deliberately)
        /// looks straight past it.
        ///
        /// Trimming is the honest fix rather than shortening ReleaseTail. The headroom has to
        /// stay generous or a long-decaying final chord is clipped mid-ring — the two demands
        /// are opposite, and a single constant cannot serve both. Sizing the buffer for the
        /// worst case and then cutting what this particular piece did not use serves both.
        ///
        /// The leading edge goes too. ScoreImporter has always trimmed a leading rest (see
        /// its LeadingRest); the runtime path never did, so a transcription that opens with a
        /// bar of rests began with a bar of nothing.
        ///
        /// RELATIVE TO THE PEAK, not an absolute level, because this runs BEFORE the
        /// normaliser — an absolute threshold would trim a quiet piece hard and a loud one
        /// not at all, which is the same class of mistake as levelling on peak.
        public static float[] Trim(float[] buffer)
        {
            if (buffer == null || buffer.Length == 0) return buffer;

            float peak = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                float a = buffer[i] < 0f ? -buffer[i] : buffer[i];
                if (a > peak) peak = a;
            }
            if (peak <= 1e-5f) return buffer;          // silent buffer is a BUG, not dead air

            // -54 dB relative to the loudest moment. Low enough that no decay a listener can
            // still hear is cut, high enough to catch the reverb's last inaudible breath.
            float floor = peak * 0.002f;

            int first = 0;
            while (first < buffer.Length && Mathf.Abs(buffer[first]) < floor) first++;
            int last = buffer.Length - 1;
            while (last > first && Mathf.Abs(buffer[last]) < floor) last--;
            if (first == 0 && last == buffer.Length - 1) return buffer;

            // A few milliseconds either side, so the trim lands on silence rather than on the
            // first sample of a waveform — cutting into a rising edge is a click.
            int pad = Mathf.RoundToInt(0.005f * SampleRate);
            first = Mathf.Max(0, first - pad);
            last = Mathf.Min(buffer.Length - 1, last + pad);

            var trimmed = new float[last - first + 1];
            System.Array.Copy(buffer, first, trimmed, 0, trimmed.Length);
            return trimmed;
        }

        /// ── THE BED IS LEVELLED TO A LOUDNESS, NOT TO A PEAK ────────────────────────────
        ///
        /// This used to be NormalisePeak: bring the peak down to 0.89 if it clipped, and
        /// otherwise leave the buffer exactly as rendered. Its comment argued that
        /// normalising every piece to the same level "would flatten the score's dynamics
        /// between pieces". That is true, and it is the wrong trade, for two reasons that
        /// only showed up once someone tried to listen to the game.
        ///
        /// PEAK IS NOT LOUDNESS FOR A STRUCK INSTRUMENT. A mallet note spends nearly all of
        /// its length decaying, so a sparse piece (horetzky-polish-hymn, 65 notes) and a
        /// dense one (handel-sonatina-a-minor, 2190) peak at very nearly the same place and
        /// differ by many decibels in how loud they SOUND. Levelling on peak therefore levels
        /// nothing a listener can hear, and the corpus arrived at the mixer with a spread
        /// wide enough that some pieces simply vanished under the sound effects. Measured
        /// with Tools ▸ Music Level Report, which exists because nothing here could put a
        /// number on it before.
        ///
        /// AND "DYNAMICS BETWEEN PIECES" IS NOT SOMETHING THIS GAME CAN EXPRESS. The bed
        /// plays one piece at a time, shuffled, crossfaded over 0.35s, in a session that
        /// hears a different subset every launch. Nobody experiences Burgmüller being louder
        /// than Horetzky as a musical relationship; they experience the music getting quieter
        /// and wonder if it broke. The dynamics that ARE audible — the p/mf/ff markings the
        /// exporter carries, which shape a piece from the inside — are untouched by this: one
        /// gain over a whole buffer cannot change the relationship between two notes in it.
        ///
        /// So: one gain per piece, chosen to land its RMS on TargetRms, bounded so a nearly
        /// silent buffer is not amplified into its own noise floor, and finished with a soft
        /// limiter rather than a hard clamp.
        ///
        /// THE LIMITER IS WHY THE TARGET IS REACHABLE AT ALL. Clamping the gain to whatever
        /// keeps the peak under a ceiling gives the loudest transient in the piece a veto
        /// over the level of the whole thing, and for this repertoire that is a single
        /// four-note chord somewhere. The knee leaves everything below it bit-for-bit alone
        /// and bends only what would have clipped, which for a decaying mallet is a very
        /// small proportion of the samples.
        public const float TargetRms = 0.18f;
        /// Nothing may reach full scale: a generated buffer that clips is a buzz, not a soft
        /// degradation.
        private const float Ceiling = 0.97f;
        /// Below this, samples pass through untouched.
        private const float Knee = 0.60f;
        /// A piece rendered near-silence is a BUG (see RuntimeScoreTests), and multiplying it
        /// by forty would hide that bug behind a wall of amplified nothing.
        private const float MaxBoost = 8f;
        /// Something has to be able to come down as well as up, or the loud pieces stay loud
        /// and only the quiet ones move.
        private const float MinGain = 0.2f;

        /// ── WHAT THE LEVELLER ACTUALLY DID TO A PIECE ───────────────────────────────────
        ///
        /// Normalise picks one gain and then bends anything that would have clipped. Both
        /// halves of that are invisible afterwards: the output is levelled either way, and a
        /// piece that was multiplied by eight and then had a third of its samples folded
        /// through the limiter measures the same RMS as one that needed no help at all. The
        /// second sounds clean and the first sounds like distortion.
        ///
        /// So the two numbers are reported rather than inferred. The formula is not
        /// duplicated — this runs the real one and watches it.
        public struct LevelWork
        {
            public float Gain;      // what the whole buffer was multiplied by
            public float Limited;   // fraction of samples the soft knee actually bent
            public float RawPeak;   // the loudest sample BEFORE any of it
        }

        public static LevelWork MeasureNormalise(float[] buffer, float target = TargetRms)
        {
            var w = new LevelWork();
            if (buffer == null || buffer.Length == 0) return w;

            double squares = 0;
            for (int i = 0; i < buffer.Length; i++)
            {
                squares += (double)buffer[i] * buffer[i];
                float a = buffer[i] < 0f ? -buffer[i] : buffer[i];
                if (a > w.RawPeak) w.RawPeak = a;
            }
            float rms = Mathf.Sqrt((float)(squares / buffer.Length));
            if (rms <= 0.0001f) return w;

            w.Gain = Mathf.Clamp(target / rms, MinGain, MaxBoost);
            int bent = 0;
            for (int i = 0; i < buffer.Length; i++)
                if (Mathf.Abs(buffer[i] * w.Gain) > Knee) bent++;
            w.Limited = bent / (float)buffer.Length;
            return w;
        }

        public static void Normalise(float[] buffer, float target = TargetRms)
        {
            if (buffer == null || buffer.Length == 0) return;

            double squares = 0;
            for (int i = 0; i < buffer.Length; i++) squares += (double)buffer[i] * buffer[i];
            float rms = Mathf.Sqrt((float)(squares / buffer.Length));
            if (rms <= 0.0001f) return;

            float gain = Mathf.Clamp(target / rms, MinGain, MaxBoost);
            for (int i = 0; i < buffer.Length; i++) buffer[i] = SoftLimit(buffer[i] * gain);
        }

        /// Linear below the knee, asymptotic to the ceiling above it. tanh rather than a
        /// clamp because a clamp squares off the top of a waveform, and a squared-off mallet
        /// transient is exactly the buzz this is here to avoid.
        private static float SoftLimit(float x)
        {
            float a = x < 0f ? -x : x;
            if (a <= Knee) return x;
            float headroom = Ceiling - Knee;
            float folded = Knee + headroom * (float)System.Math.Tanh((a - Knee) / headroom);
            return x < 0f ? -folded : folded;
        }
    }
}

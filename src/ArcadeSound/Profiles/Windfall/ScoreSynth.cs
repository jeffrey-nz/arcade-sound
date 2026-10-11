// arcade-sound profile Windfall (Peg Drop / Windfall's four-voice xylophone bank, Moo Mash's
// older sibling). Moved from pegdrop-godot tools/sound/ (d85c617), which had it from the Unity
// game (~/pegdrop Assets/Scripts/Score at the tag unity-final). The arithmetic is the fork's,
// on the Unity shim (Profiles/Unity), and renders bit-identical to it (docs/ENGINE.md,
// "Profiles"). One change besides the namespace: the Master voicing (Timbre) is a PARAMETER
// of Render and RenderNotes, not the mutable static SynthVoices.Voicing it was, so renders in
// different voicings can run in parallel.
//
// Scheduling a written piece onto the xylophone bank. No samples, no licensing, no payload.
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
// decides which staff plays which patch and how loud, and hands each note over.
//
// WHY NOT THE SAMPLE BANK. MooMash's Kontakt bank is rendered from Session Guitarist Picked
// Acoustic, Strummed Acoustic 2 and Albion strings — licensed libraries. Shipping a rendered
// PERFORMANCE is what those licences are for; shipping the per-note bank inside a WebGL build,
// where the WAVs are extractable from WebGL.data.unityweb, is not.

namespace ArcadeSound.Profiles.Windfall
{
    using ArcadeSound.Profiles.Unity;

    public static class ScoreSynth
    {
        /// 22,050 Hz mono. A xylophone's top partial is 9.2x the fundamental, so this is not
        /// free — above about MIDI 84 the highest bar modes fall past the anti-alias limit and
        /// are dropped, which costs a little sparkle at the very top of the range. It buys
        /// double the music resident in the same memory, and a rendered piece is the largest
        /// single allocation the game makes. Dropped partials are silent; folded ones would
        /// whine, and SynthVoices drops.
        public const int SampleRate = 22050;

        /// How long a note may ring past its written length. SynthVoices releases from the end
        /// of the written note, and its longest decay-plus-release is about 0.9s on the bass,
        /// so this is the buffer headroom that keeps a final note from being clipped mid-decay.
        public const float ReleaseTail = 1.2f;

        /// Keyboard transcriptions occasionally carry a ledger-line note three or four octaves
        /// out that is a notation artefact rather than an intention. ScoreImporter folds to
        /// 28-96 for exactly this and the same bound is right here.
        private const int LowestMidi = 28;
        private const int HighestMidi = 96;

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

        public static float MidiToFreq(int midi) => 440f * Mathf.Pow(2f, (midi - 69) / 12f);

        /// One scheduled strike.
        public struct ScheduledNote
        {
            public float StartSeconds;
            public float Seconds;
            public int[] Midis;
            public SynthVoices.Voice Voice;
            public float Volume;
        }

        /// Flatten a piece into strikes, in time order across both staves.
        ///
        /// WHY A SCHEDULE RATHER THAN A SAMPLE WINDOW. The obvious way to spread a render
        /// across frames is to render samples [a,b) each frame, and it is wrong: a struck note
        /// writes its whole ring in one go, so any note overlapping two windows is STRUCK
        /// TWICE and the piece comes out doubled wherever the chunk boundaries fell. Chunking
        /// by NOTE makes each strike happen exactly once however the work is divided.
        public static ScheduledNote[] Schedule(SongPiece piece)
        {
            if (piece == null) return System.Array.Empty<ScheduledNote>();

            var notes = new System.Collections.Generic.List<ScheduledNote>();
            // FOUR STAVES, FOUR PATCHES. A different envelope separates two lines far better
            // than level alone can: four staves through one patch is four copies of one
            // instrument at different pitches, and the arrangement then has to be carried
            // entirely by volume. The mapping is ScoreImporter's.
            Collect(notes, piece.MelodyEvents, piece.bpm, SynthVoices.Voice.Lead, MelodyWeight);
            Collect(notes, piece.Melody2Events, piece.bpm, SynthVoices.Voice.Comp, Melody2Weight);
            Collect(notes, piece.BassEvents, piece.bpm, SynthVoices.Voice.Bass, BassWeight);
            Collect(notes, piece.Bass2Events, piece.bpm, SynthVoices.Voice.Pluck, Bass2Weight);
            notes.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));
            return notes.ToArray();
        }

        private static void Collect(System.Collections.Generic.List<ScheduledNote> into,
                                    NoteEvent[] events, float bpm,
                                    SynthVoices.Voice voice, float weight)
        {
            if (events == null) return;
            float secondsPerBeat = 60f / Mathf.Max(1f, bpm);
            float beat = 0f;

            for (int e = 0; e < events.Length; e++)
            {
                var ev = events[e];
                float start = beat * secondsPerBeat;
                beat += ev.Beats;
                if (ev.IsRest) continue;

                // A chord shares the mallet's energy rather than being three times as loud.
                float volume = weight * ev.Level;
                if (ev.Midis.Length > 1) volume /= Mathf.Sqrt(ev.Midis.Length);

                into.Add(new ScheduledNote
                {
                    StartSeconds = start,
                    Seconds = ev.Beats * secondsPerBeat,
                    Midis = ev.Midis,
                    Voice = voice,
                    Volume = volume,
                });
            }
        }

        /// Strike `count` notes from `from`. Returns the index reached.
        public static int RenderNotes(ScheduledNote[] schedule, float[] buffer, int from, int count)
            => RenderNotes(schedule, buffer, from, count, SynthVoices.Timbre.Default);

        /// The same, in a Master's voicing (Windfall's NOVA, BLAZE, QUAKE, CLOVER, LUNA).
        public static int RenderNotes(ScheduledNote[] schedule, float[] buffer, int from, int count,
                                      SynthVoices.Timbre timbre)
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
                                       MidiToFreq(midi), n.Volume, n.Voice, timbre);
                }
            }
            return end;
        }

        /// Total samples a piece needs, including the tail of its last note.
        public static int SampleLength(SongPiece piece)
        {
            if (piece == null) return 0;
            // EVERY staff, via Voices — an inner part can outlast the outer ones, and sizing
            // the buffer from two of four would clip the end of the piece.
            float beats = 0f;
            foreach (var voice in piece.Voices) beats = Mathf.Max(beats, SongLibrary.TotalBeats(voice));
            float seconds = beats * (60f / Mathf.Max(1f, piece.bpm)) + ReleaseTail;
            return Mathf.CeilToInt(seconds * SampleRate);
        }

        /// Bring the peak to `target` without touching anything below it.
        ///
        /// Struck bars stack — a dense Burgmüller passage puts four ringing notes on top of
        /// each other — and clipping in a generated buffer is a buzz, not a subtle
        /// degradation. But normalising every piece to the same peak would flatten the score's
        /// dynamics between pieces, so this only pulls DOWN, and only when something clips.
        public static void NormalisePeak(float[] buffer, float target = 0.89f)
        {
            if (buffer == null || buffer.Length == 0) return;
            float peak = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                float a = buffer[i] < 0f ? -buffer[i] : buffer[i];
                if (a > peak) peak = a;
            }
            if (peak <= target || peak <= 0.0001f) return;
            float gain = target / peak;
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= gain;
        }
    }
}

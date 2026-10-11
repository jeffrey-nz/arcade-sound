// arcade-sound profile MooMash (Moo Mash's additive synth). Moved from moomash-godot
// tools/sound/ (a5b4f98), which had it from the Unity game's Assets/Scripts/MooMash/Audio at
// the tag unity-final. Nothing but the namespace changed: the arithmetic is the fork's, on the
// Unity shim (Profiles/Unity), and renders bit-identical to it (docs/ENGINE.md, "Profiles").
//
// The score, as notes rather than as audio.
//
// MooMash used to ship its music as fifteen rendered MP3s — 27.5 MB, which was 43% of the
// WebGL build for thirty minutes of playback. The same music as note data is 193 KB for
// SIXTY-ONE minutes, because a note is two numbers and a second of stereo audio is 176,400.
//
// The bundle is produced by reader-scripts' `scripts/sheetmusic/export-game-songs.mjs` from
// the sheet-music corpus (public-domain pieces, already engraved and verified against their
// sources by that pipeline). Repeats are already played out by the exporter — see its header
// for why bar arithmetic does not happen here.

namespace ArcadeSound.Profiles.MooMash
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using ArcadeSound.Profiles.Unity;

    /// One sounding event: the pitches struck together, how long until the next event, and
    /// how loud. A rest is `Midis.Length == 0` — it still occupies its beats.
    public struct NoteEvent
    {
        public int[] Midis;
        public float Beats;
        /// The dynamic in force at this note, 0.30 (ppp) to 1.22 (fff), 1 where the piece
        /// carries no markings. The exporter resolves a marking into a level per note, the
        /// same way ScoreImporter does for the offline render.
        public float Level;
        public bool IsRest => Midis == null || Midis.Length == 0;
    }

    /// The JSON shape. Every field is a string, int or float ON PURPOSE: Unity's JsonUtility
    /// cannot deserialise nested arrays of mixed null/number/array, which is the natural JSON
    /// encoding of a note list, and the alternative is hand-writing a JSON parser in C# to
    /// read a file we generate ourselves. So the voices arrive as strings and are parsed by
    /// ParseVoice below, which is fifteen lines and cannot be surprised by a schema change it
    /// does not know about — it fails on the note, not on the file.
    [Serializable]
    public class SongPiece
    {
        public string id;
        public string title;
        public string origin;
        public float bpm = 100f;
        public string timeSig;
        public string keyName;
        public string instrument;
        public float seconds;
        /// FOUR STAVES, not two. `melody2`/`bass2` are the inner parts, and 35 of the 55
        /// pieces have them. The bundle carried only the outer two until 2026-08-06, which
        /// did not shorten anything — every voice's length still balanced — it just left
        /// HOLES where an inner voice had been carrying the piece alone. The worst was 5.8
        /// seconds of total silence in handel-preludio-d-minor, whose `bass2` holds 216 of
        /// its notes against `bass`'s 26.
        public string melody;
        public string melody2;
        public string bass;
        public string bass2;

        [NonSerialized] public NoteEvent[] MelodyEvents;
        [NonSerialized] public NoteEvent[] Melody2Events;
        [NonSerialized] public NoteEvent[] BassEvents;
        [NonSerialized] public NoteEvent[] Bass2Events;

        /// EVERY STAFF, so no caller has to remember there are four.
        ///
        /// The missing inner parts were not a bug in any one place — they were four call
        /// sites that each said `melody` and `bass` and were each individually plausible.
        /// Iterating the piece removes the opportunity.
        public IEnumerable<NoteEvent[]> Voices
        {
            get
            {
                yield return MelodyEvents;
                yield return Melody2Events;
                yield return BassEvents;
                yield return Bass2Events;
            }
        }

        public bool HasNotes
        {
            get
            {
                foreach (var v in Voices) if (v != null && v.Length > 0) return true;
                return false;
            }
        }

        /// HOW BUSY THE PIECE IS: sounding notes per second, across all four staves.
        ///
        /// Tempo alone does not say this and the corpus proves it. Burgmüller's La Chasse
        /// is 200bpm in 6/8 and Consolation is 152 in 4/4, and only one of them is a hunt;
        /// Bach's Prelude in F is 85bpm and has 568 notes in 68 seconds, which is more
        /// activity per second than either. A quarter-note marking describes the pulse, not
        /// how much happens against it, and what a listener calls "busy" is the second thing.
        ///
        /// Counted once, on first ask, from the parsed events — the parse has already
        /// happened by the time anything selects a bed.
        /// ── IS THE "MELODY" STAFF ACTUALLY A MELODY? ────────────────────────────────
        ///
        /// Mostly yes — Bach's Musette and Schumann's Humming Song average exactly 1.00
        /// notes per event on that staff, a single line as written. But the corpus also
        /// holds GUITAR transcriptions, where the top staff carries the chords: Au Clair de
        /// la Lune averages 2.02 and reaches four.
        ///
        /// That distinction is invisible to everything else here. Both parse, both render,
        /// both level to the same loudness, and both look like a piece with a melody in the
        /// bundle. It matters because the bank's LEADS are single-line instruments, and what
        /// happens when a sustained one is handed a chord is audible and was reported — see
        /// ScoreSynth.EnsembleFor.
        ///
        /// 1.3 sits in the empty space between the two groups: the true melodies measure
        /// 1.00 to 1.03 and the chordal ones 1.9 and up, so this is a gap in the data rather
        /// than a threshold anyone has to defend.
        public bool HasChordalMelody
        {
            get
            {
                var events = MelodyEvents;
                if (events == null || events.Length == 0) return false;
                int notes = 0, sounding = 0;
                foreach (var e in events)
                {
                    if (e.IsRest || e.Midis == null || e.Midis.Length == 0) continue;
                    notes += e.Midis.Length;
                    sounding++;
                }
                return sounding > 0 && notes / (float)sounding > 1.3f;
            }
        }

        public float NotesPerSecond
        {
            get
            {
                if (_notesPerSecond >= 0f) return _notesPerSecond;
                int notes = 0;
                foreach (var voice in Voices)
                {
                    if (voice == null) continue;
                    foreach (var note in voice) if (!note.IsRest) notes++;
                }
                _notesPerSecond = seconds > 0.01f ? notes / seconds : 0f;
                return _notesPerSecond;
            }
        }

        [NonSerialized] private float _notesPerSecond = -1f;
    }

    [Serializable]
    public class SongBundle
    {
        public int format;
        public string source;
        public SongPiece[] pieces;
    }

    public static class SongLibrary
    {
        /// Bumped by the exporter when the shape changes. Refusing an unknown format is
        /// better than sequencing it wrong and leaving someone to work out by ear why the
        /// music is subtly incorrect.
        /// 2 since the bundle gained the two inner staves.
        public const int SupportedFormat = 2;

        public const string ResourcePath = "Music/songs";

        private static SongPiece[] _pieces;

        /// Every piece in the bundle, parsed. Empty (never null) when the bundle is missing
        /// or unreadable — a game with no music should still boot.
        public static SongPiece[] Pieces
        {
            get
            {
                if (_pieces != null) return _pieces;
                _pieces = Load();
                return _pieces;
            }
        }

        private static SongPiece[] Load()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null)
            {
                Debug.LogWarning($"[Score] no note bundle at Resources/{ResourcePath}.json — the game will be silent. " +
                                 "Regenerate it with reader-scripts: node scripts/sheetmusic/export-game-songs.mjs --all");
                return Array.Empty<SongPiece>();
            }

            SongBundle bundle;
            try { bundle = JsonUtility.FromJson<SongBundle>(asset.text); }
            catch (Exception e)
            {
                Debug.LogError($"[Score] note bundle did not parse: {e.Message}");
                return Array.Empty<SongPiece>();
            }

            if (bundle?.pieces == null || bundle.pieces.Length == 0)
            {
                Debug.LogError("[Score] note bundle has no pieces.");
                return Array.Empty<SongPiece>();
            }
            if (bundle.format != SupportedFormat)
            {
                Debug.LogError($"[Score] note bundle is format {bundle.format}, this build understands {SupportedFormat}.");
                return Array.Empty<SongPiece>();
            }

            var ok = new List<SongPiece>(bundle.pieces.Length);
            foreach (var p in bundle.pieces)
            {
                p.MelodyEvents = ParseVoice(p.melody, p.id);
                p.Melody2Events = ParseVoice(p.melody2, p.id);
                p.BassEvents = ParseVoice(p.bass, p.id);
                p.Bass2Events = ParseVoice(p.bass2, p.id);
                // Free the source strings; they are a few KB each and nothing reads them again.
                p.melody = null;
                p.melody2 = null;
                p.bass = null;
                p.bass2 = null;
                if (p.HasNotes) ok.Add(p);
            }
            return ok.ToArray();
        }

        /// "82:1 79:0.5 r:0.5 55+62+67:2" → events. A malformed event is skipped with a
        /// warning rather than taking the whole piece down: one bad note is a blemish, a
        /// thrown exception mid-parse is silence.
        public static NoteEvent[] ParseVoice(string encoded, string pieceId = null)
        {
            if (string.IsNullOrEmpty(encoded)) return Array.Empty<NoteEvent>();

            var tokens = encoded.Split(' ');
            var events = new List<NoteEvent>(tokens.Length);
            // A dynamic governs every note after it, so the level persists across tokens and
            // only the CHANGES are written — which is how a marking behaves on paper, and why
            // a piece with no markings costs nothing to carry.
            float level = 1f;
            foreach (var rawToken in tokens)
            {
                var token = rawToken;
                if (token.Length == 0) continue;

                int star = token.IndexOf('*');
                if (star > 0)
                {
                    if (float.TryParse(token.Substring(star + 1), NumberStyles.Float,
                                       CultureInfo.InvariantCulture, out float marked) && marked > 0f)
                    {
                        level = marked;
                    }
                    token = token.Substring(0, star);
                }

                int colon = token.LastIndexOf(':');
                if (colon <= 0 || colon == token.Length - 1)
                {
                    Debug.LogWarning($"[Score] {pieceId}: skipping malformed event \"{token}\"");
                    continue;
                }

                if (!float.TryParse(token.Substring(colon + 1), NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out float beats) || beats <= 0f)
                {
                    Debug.LogWarning($"[Score] {pieceId}: skipping event with no usable duration \"{token}\"");
                    continue;
                }

                string pitchPart = token.Substring(0, colon);
                if (pitchPart == "r") { events.Add(new NoteEvent { Midis = Array.Empty<int>(), Beats = beats, Level = level }); continue; }

                var pitchTokens = pitchPart.Split('+');
                var midis = new List<int>(pitchTokens.Length);
                foreach (var pt in pitchTokens)
                {
                    if (int.TryParse(pt, NumberStyles.Integer, CultureInfo.InvariantCulture, out int midi)
                        && midi >= 0 && midi <= 127)
                    {
                        midis.Add(midi);
                    }
                }
                // Every pitch unreadable — treat as a rest so the bar keeps its length. Losing
                // the time as well as the note would drag everything after it early.
                events.Add(new NoteEvent { Midis = midis.ToArray(), Beats = beats, Level = level });
            }
            return events.ToArray();
        }

        public static float TotalBeats(NoteEvent[] events)
        {
            float t = 0f;
            if (events != null) foreach (var e in events) t += e.Beats;
            return t;
        }
    }
}

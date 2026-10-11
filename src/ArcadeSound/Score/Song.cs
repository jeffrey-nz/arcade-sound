// Songs as written: chord symbols and a melody, in eighths, played by Band's styles.
//
// From pickle-park's Score.cs: the Song type, its notation and its parser. The songs
// themselves stay in each game (they are the game's data, not the engine's).
//
// NOTATION. Chords: one per bar, or two ("Dm7 G7") for a half each. Melody: bars split by
// '|', notes as NAME+ACCIDENTAL+OCTAVE:EIGHTHS ("C#5:2", "Bb4:1"), rests "r:4". Every bar
// must add up to eight eighths; Melody() throws, naming the bar, when one does not.
//
// For anything this cannot say (16th-note bass lines, written-out parts per instrument,
// sections, other metres) use a Track (Track.cs) instead.

using System;
using System.Collections.Generic;

namespace ArcadeSound
{
        /// The band's instruments (Band.cs). APPEND ONLY.
    public enum Voice { None, SynthBrass, SquareLead, SteelDrum, Marimba, EPiano, Organ, Strings, Guitar, Bells, OrchHit,
                        // Round six's band (Band.cs, "THE OTHER BANDS"): bluegrass, chip, jazz,
                        // a brass band, a dusty piano.
                        Banjo, Fiddle, Acoustic, Chip, Muted, Vibes, Cornet, LoKeys }
    public enum BassVoice { Finger, Slap, Synth, Upright, Tuba, Chip }
    public enum BassStyle { Walk, Rock, Pulse, Half, Drive, BoomChick }
    public enum DrumStyle { Swing, Rock, Battle, Anthem, Light, Fanfare, None, Train, March, Chip, LoFi, Jazz }
    public enum CompStyle { Stabs, Power, Pad, Battle, Hits, None, Chop, Charleston }

        public sealed class Song
    {
        public string Name;
        public float Bpm;
        /// 0 straight eighths .. 1 full triplet swing.
        public float Swing;
        public string Chords;
        public string Melody;
        /// Pitch classes the melody may use besides its bar's chord tones.
        public int[] Scale;
        /// The tune's voice on the first pass, and on the second.
        public Voice Lead = Voice.SynthBrass, Lead2 = Voice.None;
        /// A countermelody (chord-tone arpeggios) on the second pass.
        public Voice Counter = Voice.None;
        /// Chords: which instrument, and how it plays them.
        public Voice Comp = Voice.Organ;
        public CompStyle CompStyle = CompStyle.Stabs;
        /// A sustained pad under everything, ducked by the kick.
        public Voice Pad = Voice.None;
        public BassVoice BassVoice = BassVoice.Finger;
        public BassStyle Bass;
        public DrumStyle Drums;
        /// How many times the form plays before the loop repeats (the second is varied).
        public int Passes = 1;
        /// Bars of intro played once, before the loop (a match's "ready...").
        public int IntroBars = 0;
        /// On the second pass of a 16-bar form, bars 9-12 thin out and build back up.
        public bool Breakdown;
        /// Bars per phrase: the drums crash at the start of one and fill at the end.
        public int Phrase = 4;
        /// The loudest the rendered theme is normalised to.
        public float Level = 0.8f;
        public bool Loop = true;
    }

        public struct Note { public int Midi; public int At; public int Len; }   // At, Len in eighths

    // 32 BYTES, NOT 24, SO EVERY CHORD IN AN ARRAY IS 16-BYTE ALIGNED. IL2CPP copies this
    // struct with one 128-bit load (ldr q0). At 24 bytes every other element of a Chord[] is
    // only 8-byte aligned, which ARM64 hardware accepts but the Android emulator's ARM
    // translation does not: the music thread died in Band.Bass (SIGSEGV, SI_KERNEL) about
    // ten seconds after launch, every launch. Padded, the game runs there, so it can be
    // tested on an emulator. It costs 8 bytes a chord. (2026-09-29, unity-test-harness
    // Tools/android.sh.)
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 32)]
    public struct Chord
    {
        public int Root;          // pitch class
        public int[] Tones;       // intervals from the root
        public int At, Len;       // in eighths
    }

    /// Pitch-class sets for Song.Scale (what Notation.Fits accepts besides chord tones).
    public static class Scales
    {
        public static readonly int[] CMajor = { 0, 2, 4, 5, 7, 9, 11 };
        // D with both sevenths: C natural in the mixolydian A section, C# leading into the
        // A chord in the B section.
        public static readonly int[] DMixo = { 2, 4, 6, 7, 9, 11, 0, 1 };
        public static readonly int[] AMinorH = { 9, 11, 0, 2, 4, 5, 7, 8 };          // natural + G#
        public static readonly int[] CAnthem = { 0, 2, 3, 4, 5, 7, 8, 9, 10, 11 };   // C major + bVI, bVII, b3
        public static readonly int[] CMinorBlues = { 0, 2, 3, 5, 6, 7, 8, 10, 11 };
        public static readonly int[] FMajor = { 5, 7, 9, 10, 0, 2, 4 };
        public static readonly int[] AMajor = { 9, 11, 1, 2, 4, 6, 8 };
        public static readonly int[] GMajor = { 7, 9, 11, 0, 2, 4, 6 };
        public static readonly int[] EMinorH = { 4, 6, 7, 9, 11, 0, 2, 3 };        // natural + D#
        public static readonly int[] DMajor = { 2, 4, 6, 7, 9, 11, 1 };
        public static readonly int[] ADorian = { 9, 11, 0, 2, 4, 6, 7 };
        public static readonly int[] BbMajor = { 10, 0, 2, 3, 5, 7, 9 };
        public static readonly int[] DDorian = { 2, 4, 5, 7, 9, 11, 0 };
        public static readonly int[] EDorian = { 4, 6, 7, 9, 11, 1, 2 };
        public static readonly int[] GMixo = { 7, 9, 11, 0, 2, 4, 5 };
        public static readonly int[] EMajor = { 4, 6, 8, 9, 11, 1, 3 };
        public static readonly int[] CDorian = { 0, 2, 3, 5, 7, 9, 10 };
        public static readonly int[] EbMajor = { 3, 5, 7, 8, 10, 0, 2 };
        public static readonly int[] BMinorH = { 11, 1, 2, 4, 6, 7, 9, 10 };          // natural + A#
        public static readonly int[] FLydian = { 5, 7, 9, 11, 0, 2, 4 };
        public static readonly int[] CJazz = { 0, 2, 4, 5, 7, 9, 11, 1 };                // C major + C# (the A7)
        public static readonly int[] BbBand = { 10, 0, 2, 3, 5, 7, 9, 4, 8 };            // Bb major + E (C7) and Ab (Bb7)
    }

    public static class Notation
    {
        public static List<Chord> Chords(Song s)
        {
            var bars = s.Chords.Split('|');
            var list = new List<Chord>();
            for (int b = 0; b < bars.Length; b++)
            {
                var names = bars[b].Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int each = 8 / names.Length;
                for (int i = 0; i < names.Length; i++)
                {
                    ParseChord(names[i], out int root, out int[] tones);
                    list.Add(new Chord { Root = root, Tones = tones, At = b * 8 + i * each, Len = each });
                }
            }
            return list;
        }

        public static int BarCount(Song s) => s.Chords.Split('|').Length;

        /// The melody as notes. Throws, naming the bar, if a bar does not add to 4/4.
        public static List<Note> Melody(Song s)
        {
            var bars = s.Melody.Split('|');
            var notes = new List<Note>();
            for (int b = 0; b < bars.Length; b++)
            {
                int at = 0;
                foreach (var tok in bars[b].Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = tok.Split(':');
                    int len = int.Parse(parts[1]);
                    if (parts[0] != "r") notes.Add(new Note { Midi = Midi(parts[0]), At = b * 8 + at, Len = len });
                    at += len;
                }
                if (at != 8) throw new FormatException($"{s.Name}: bar {b + 1} has {at} eighths, not 8");
            }
            if (bars.Length != BarCount(s))
                throw new FormatException($"{s.Name}: {bars.Length} bars of melody over {BarCount(s)} bars of chords");
            return notes;
        }

        public static readonly Dictionary<char, int> Letter = new Dictionary<char, int>
        { ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11 };

        public static int Midi(string name)
        {
            int pc = Letter[name[0]], i = 1;
            if (i < name.Length && name[i] == '#') { pc++; i++; }
            else if (i < name.Length && name[i] == 'b') { pc--; i++; }
            int octave = int.Parse(name.Substring(i));
            return (octave + 1) * 12 + pc;
        }

        public static void ParseChord(string name, out int root, out int[] tones)
        {
            root = Letter[name[0]];
            int i = 1;
            if (i < name.Length && name[i] == '#') { root++; i++; }
            else if (i < name.Length && name[i] == 'b') { root--; i++; }
            root = (root + 12) % 12;
            string q = name.Substring(i);
            tones = q switch
            {
                "" => new[] { 0, 4, 7 },
                "m" => new[] { 0, 3, 7 },
                "7" => new[] { 0, 4, 7, 10 },
                "m7" => new[] { 0, 3, 7, 10 },
                "maj7" => new[] { 0, 4, 7, 11 },
                "dim" => new[] { 0, 3, 6 },
                "sus" => new[] { 0, 5, 7 },
                // Beyond pickle-park's set (the superset; nothing above changes meaning):
                "sus4" => new[] { 0, 5, 7 },
                "sus2" => new[] { 0, 2, 7 },
                "5" => new[] { 0, 7 },
                "aug" => new[] { 0, 4, 8 },
                "6" => new[] { 0, 4, 7, 9 },
                "m6" => new[] { 0, 3, 7, 9 },
                "add9" => new[] { 0, 4, 7, 14 },
                "madd9" => new[] { 0, 3, 7, 14 },
                "9" => new[] { 0, 4, 7, 10, 14 },
                "m9" => new[] { 0, 3, 7, 10, 14 },
                "dim7" => new[] { 0, 3, 6, 9 },
                "m7b5" => new[] { 0, 3, 6, 10 },
                "7sus4" => new[] { 0, 5, 7, 10 },
                _ => throw new FormatException($"unknown chord quality '{q}' in {name}"),
            };
        }

        /// Is `midi` a tone of the chord sounding at eighth `at`, or in the song's scale?
        public static bool Fits(Song s, List<Chord> chords, int midi, int at)
        {
            int pc = ((midi % 12) + 12) % 12;
            foreach (var c in chords)
                if (at >= c.At && at < c.At + c.Len)
                    foreach (int t in c.Tones) if ((c.Root + t) % 12 == pc) return true;
            foreach (int p in s.Scale) if (p == pc) return true;
            return false;
        }
    }
}

// arcade-sound profile Homeward (Cowming Home's double-precision synth). Moved from
// homeward-godot tools/sound/unity/ (89c8466), the Unity build's Assets/Scripts/Audio (and
// Tools/music/Analysis.cs) at the tag unity-final. The arithmetic, the seeds and the
// xorshift64 Rng are the fork's, and every tune and cue renders bit-identical to it
// (docs/ENGINE.md, "Profiles"). Changed: the namespace, `internal` types made public (the
// game's tunes and cues are in the game's assembly now), and Music's renderer split out as
// Renderer (Arrangement.Number replaces Arrangement.Tune, the game's enum).
//
// The note language the tunes are written in, and the pattern generators that turn a
// chord chart into ukulele strums, bass lines, harp arpeggios and drum grooves.
//
// ── MELODY SYNTAX ─────────────────────────────────────────────────────────────────────
//
//   E5:0.5 G5 C6:1 B5:0.5 A5 G5:1 |
//
//   * A pitch is a letter A–G, an optional # or b, and an octave (C4 = middle C).
//   * `:dur` is the length in BEATS and is sticky: `G5` above is also half a beat.
//   * `r` is a rest, `-` ties the previous note on by the current duration.
//   * `C4+E4+G4:2` sounds several pitches at once.
//   * A trailing `^` accents a note, a trailing `,` softens it.
//   * `|` is a bar line and it is CHECKED: a bar that does not add up to the metre throws,
//     naming the bar. Most wrong notes in hand-written music are really wrong rhythms, and
//     this is the one mistake a machine can catch without ears.
//
// ── CHORD SYNTAX ──────────────────────────────────────────────────────────────────────
//
//   C | F | G7 | C Am | D7:3 G7:1 |
//
//   Symbols: root, then "" m 7 maj7 m7 6 sus4 add9 dim, then optional /bass. Chords in a
//   bar share it evenly unless given `:dur` beats.

namespace ArcadeSound.Profiles.Homeward
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    public struct Ev
    {
        public double Beat, Beats;
        public int Midi;
        public float Vel;
    }

    public struct Chord
    {
        public double Beat, Beats;
        public int Root;      // pitch class 0..11
        public int[] Iv;      // semitones above the root
        public int Bass;      // pitch class of the bass note
    }

    /// One sounding event, in seconds, ready for an instrument.
    public struct Hit
    {
        public double T, Dur;
        public double Beat;   // score position in beats
        public int Midi;
        public float Vel;
        public int Tag;
    }

    /// Tempo, metre and feel. Converts beats to seconds, applying swing to off-beat 8ths.
    public sealed class Song
    {
        public readonly double Bpm;
        public readonly int BeatsPerBar;
        public readonly int Bars;
        public readonly double Swing; // 0.5 = straight, 0.58 = a gentle lilt

        public Song(double bpm, int beatsPerBar, int bars, double swing)
        {
            Bpm = bpm; BeatsPerBar = beatsPerBar; Bars = bars; Swing = swing;
        }

        /// A written-out ritardando: from `RitFrom` (beats) to the end, each beat grows longer
        /// linearly until the last one lasts `RitFactor` times as long. 0 = none.
        public double RitFrom, RitFactor = 1;

        public double SecPerBeat { get { return 60.0 / Bpm; } }
        public double TotalBeats { get { return Bars * BeatsPerBar; } }
        public double Seconds { get { return Sec(TotalBeats); } }

        public double Sec(double beat)
        {
            double whole = Math.Floor(beat + 1e-9);
            double f = beat - whole;
            if (f < 0) f = 0;
            double sw = f < 0.5 ? f / 0.5 * Swing : Swing + (f - 0.5) / 0.5 * (1 - Swing);
            double b = whole + sw;
            if (RitFactor > 1 && b > RitFrom)
            {
                double span = Math.Max(1e-6, TotalBeats - RitFrom), x = b - RitFrom;
                b += (RitFactor - 1) * x * x / (2 * span);
            }
            return b * SecPerBeat;
        }
    }

    public static class Score
    {
        static readonly int[] LetterPc = { 9, 11, 0, 2, 4, 5, 7 }; // A B C D E F G

        public static int ParsePitch(string p)
        {
            if (p.Length < 2) throw new FormatException("bad pitch '" + p + "'");
            char c = char.ToUpperInvariant(p[0]);
            if (c < 'A' || c > 'G') throw new FormatException("bad pitch '" + p + "'");
            int pc = LetterPc[c - 'A'];
            int i = 1;
            if (p[i] == '#') { pc++; i++; }
            else if (p[i] == 'b') { pc--; i++; }
            int oct;
            if (!int.TryParse(p.Substring(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out oct))
                throw new FormatException("bad octave in '" + p + "'");
            return 12 * (oct + 1) + pc;
        }

        static double ParseDur(string s)
        {
            int slash = s.IndexOf('/');
            if (slash >= 0)
                return double.Parse(s.Substring(0, slash), CultureInfo.InvariantCulture) /
                       double.Parse(s.Substring(slash + 1), CultureInfo.InvariantCulture);
            return double.Parse(s, CultureInfo.InvariantCulture);
        }

        static readonly char[] Ws = { ' ', '\t', '\n', '\r' };

        /// Parse a melody. `name` appears in error messages.
        public static List<Ev> Notes(string src, int beatsPerBar, string name, int transpose = 0, double startBeat = 0)
        {
            var list = new List<Ev>();
            double beat = 0, dur = 1, barStart = 0;
            int bar = 1, lastStart = -1;
            foreach (var raw in src.Split(Ws, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "|")
                {
                    if (Math.Abs(beat - barStart - beatsPerBar) > 1e-6)
                        throw new FormatException(string.Format(CultureInfo.InvariantCulture,
                            "{0}: bar {1} has {2} beats, expected {3}", name, bar, beat - barStart, beatsPerBar));
                    barStart = beat; bar++;
                    continue;
                }
                string tok = raw;
                float vel = 1f;
                while (tok.Length > 0 && (tok[tok.Length - 1] == '^' || tok[tok.Length - 1] == ','))
                {
                    vel *= tok[tok.Length - 1] == '^' ? 1.25f : 0.7f;
                    tok = tok.Substring(0, tok.Length - 1);
                }
                int colon = tok.IndexOf(':');
                if (colon >= 0) { dur = ParseDur(tok.Substring(colon + 1)); tok = tok.Substring(0, colon); }

                if (tok == "r") { beat += dur; continue; }
                if (tok == "-")
                {
                    if (lastStart < 0) throw new FormatException(name + ": tie with nothing to tie");
                    for (int i = lastStart; i < list.Count; i++) { var e = list[i]; e.Beats += dur; list[i] = e; }
                    beat += dur;
                    continue;
                }
                lastStart = list.Count;
                foreach (var p in tok.Split('+'))
                    list.Add(new Ev { Beat = beat + startBeat, Beats = dur, Midi = ParsePitch(p) + transpose, Vel = vel });
                beat += dur;
            }
            if (beat - barStart > 1e-6 && Math.Abs(beat - barStart - beatsPerBar) > 1e-6)
                throw new FormatException(name + ": last bar is incomplete");
            return list;
        }

        public static double LengthBeats(string src, int beatsPerBar)
        {
            double beat = 0, dur = 1;
            foreach (var raw in src.Split(Ws, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "|") continue;
                string tok = raw.TrimEnd('^', ',');
                int colon = tok.IndexOf(':');
                if (colon >= 0) dur = ParseDur(tok.Substring(colon + 1));
                beat += dur;
            }
            return beat;
        }

        public static List<Chord> Chords(string src, int beatsPerBar, string name, int transpose = 0)
        {
            var list = new List<Chord>();
            var bars = src.Split('|');
            double beat = 0;
            int barNo = 0;
            foreach (var barSrc in bars)
            {
                var toks = barSrc.Split(Ws, StringSplitOptions.RemoveEmptyEntries);
                if (toks.Length == 0) continue;
                barNo++;
                double fixedBeats = 0; int free = 0;
                var durs = new double[toks.Length];
                var syms = new string[toks.Length];
                for (int i = 0; i < toks.Length; i++)
                {
                    int colon = toks[i].IndexOf(':');
                    if (colon >= 0) { durs[i] = ParseDur(toks[i].Substring(colon + 1)); syms[i] = toks[i].Substring(0, colon); fixedBeats += durs[i]; }
                    else { durs[i] = -1; syms[i] = toks[i]; free++; }
                }
                double each = free > 0 ? (beatsPerBar - fixedBeats) / free : 0;
                double sum = 0;
                for (int i = 0; i < toks.Length; i++)
                {
                    double d = durs[i] < 0 ? each : durs[i];
                    sum += d;
                    var c = ParseChord(syms[i], name);
                    c.Beat = beat; c.Beats = d;
                    c.Root = ((c.Root + transpose) % 12 + 12) % 12;
                    c.Bass = ((c.Bass + transpose) % 12 + 12) % 12;
                    list.Add(c);
                    beat += d;
                }
                if (Math.Abs(sum - beatsPerBar) > 1e-6)
                    throw new FormatException(string.Format(CultureInfo.InvariantCulture, "{0}: chord bar {1} has {2} beats", name, barNo, sum));
            }
            return list;
        }

        static Chord ParseChord(string s, string name)
        {
            string bassPart = null;
            int slash = s.IndexOf('/');
            if (slash >= 0) { bassPart = s.Substring(slash + 1); s = s.Substring(0, slash); }
            int i = 1;
            char c = char.ToUpperInvariant(s[0]);
            if (c < 'A' || c > 'G') throw new FormatException(name + ": bad chord '" + s + "'");
            int root = LetterPc[c - 'A'];
            if (s.Length > 1 && s[1] == '#') { root++; i++; }
            else if (s.Length > 1 && s[1] == 'b') { root--; i++; }
            string q = s.Substring(i);
            int[] iv;
            switch (q)
            {
                case "": iv = new[] { 0, 4, 7 }; break;
                case "m": iv = new[] { 0, 3, 7 }; break;
                case "7": iv = new[] { 0, 4, 7, 10 }; break;
                case "maj7": iv = new[] { 0, 4, 7, 11 }; break;
                case "m7": iv = new[] { 0, 3, 7, 10 }; break;
                case "6": iv = new[] { 0, 4, 7, 9 }; break;
                case "sus4": iv = new[] { 0, 5, 7 }; break;
                case "add9": iv = new[] { 0, 4, 7, 14 }; break;
                case "dim": iv = new[] { 0, 3, 6 }; break;
                default: throw new FormatException(name + ": unknown chord quality '" + q + "'");
            }
            root = (root + 12) % 12;
            int bass = root;
            if (bassPart != null) bass = ParsePitch(bassPart + "0") % 12;
            return new Chord { Root = root, Iv = iv, Bass = bass };
        }

        public static Chord At(List<Chord> chords, double beat)
        {
            for (int i = chords.Count - 1; i >= 0; i--)
                if (chords[i].Beat <= beat + 1e-9) return chords[i];
            return chords[0];
        }

        /// Place pitch class `pc` in [low, low+12).
        public static int Place(int pc, int low)
        {
            int m = low + (((pc - low) % 12) + 12) % 12;
            return m;
        }

        // ── generators ────────────────────────────────────────────────────────────────

        public static List<Hit> ToHits(Song s, List<Ev> evs)
        {
            var hits = new List<Hit>(evs.Count);
            foreach (var e in evs)
            {
                double t0 = s.Sec(e.Beat), t1 = s.Sec(e.Beat + e.Beats);
                hits.Add(new Hit { T = t0, Dur = t1 - t0, Midi = e.Midi, Vel = e.Vel, Beat = e.Beat });
            }
            return hits;
        }

        /// Ukulele-style close voicing: up to four chord tones inside [low, low+12], root doubled.
        public static List<int> Voicing(Chord c, int low, int maxNotes)
        {
            var v = new List<int>();
            foreach (var iv in c.Iv)
            {
                int m = Place(c.Root + iv, low);
                if (!v.Contains(m)) v.Add(m);
                if (v.Count >= maxNotes) break;
            }
            v.Sort();
            if (v.Count < maxNotes)
            {
                int top = Place(c.Root, low) + 12;
                if (top <= low + 16 && !v.Contains(top)) v.Add(top);
            }
            v.Sort();
            return v;
        }

        /// Strums, one pattern character per step of the bar:
        ///   D = down, d = soft down, U = up, u = soft up, x = short chop, . = nothing.
        public static List<Hit> Strum(Song s, List<Chord> chords, Func<int, string> pattern, int low, double spread, float vel)
        {
            var hits = new List<Hit>();
            for (int bar = 0; bar < s.Bars; bar++)
            {
                string p = pattern(bar);
                if (string.IsNullOrEmpty(p)) continue;
                double step = (double)s.BeatsPerBar / p.Length;
                for (int k = 0; k < p.Length; k++)
                {
                    char ch = p[k];
                    if (ch == '.') continue;
                    double beat = bar * s.BeatsPerBar + k * step;
                    int next = k + 1; while (next < p.Length && p[next] == '.') next++;
                    double lenBeats = (next - k) * step;
                    var chord = At(chords, beat + 1e-6);
                    var notes = Voicing(chord, low, 4);
                    bool up = ch == 'U' || ch == 'u';
                    float v = vel * (ch == 'D' ? 1f : ch == 'U' ? 0.8f : ch == 'x' ? 0.75f : 0.6f);
                    double t = s.Sec(beat);
                    double dur = s.Sec(beat + lenBeats) - t;
                    if (ch == 'x') dur = Math.Min(dur, 0.09);
                    for (int i = 0; i < notes.Count; i++)
                    {
                        int idx = up ? notes.Count - 1 - i : i;
                        double off = i * spread * (up ? 0.7 : 1.0);
                        hits.Add(new Hit { T = t + off, Dur = Math.Max(0.05, dur - off), Midi = notes[idx], Vel = v * (up ? 1f - 0.08f * i : 0.9f + 0.05f * i), Beat = beat });
                    }
                }
            }
            return hits;
        }

        static int NextRoot(List<Chord> chords, double beat)
        {
            foreach (var c in chords) if (c.Beat > beat + 1e-6) return c.Root;
            return chords[0].Root; // wraps to the top of the loop
        }

        /// Bass lines. Styles: "two" (root + fifth, country two-beat, walking into phrase
        /// ends), "walk" (quarter-note walk with chromatic approach), "half", "waltz", "jig".
        public static List<Hit> Bass(Song s, List<Chord> chords, string style, int low, Func<int, bool> walkBar, float vel)
        {
            var evs = new List<Ev>();
            foreach (var c in chords)
            {
                int bar = (int)Math.Floor(c.Beat / s.BeatsPerBar + 1e-9);
                int root = Place(c.Bass, low);
                int fifth = root + 7 <= low + 14 ? root + 7 : root - 5;
                int third = root + c.Iv[1];
                int nextRoot = Place(NextRoot(chords, c.Beat), low);
                if (Math.Abs(nextRoot + 12 - root) < Math.Abs(nextRoot - root)) nextRoot += 12;
                else if (Math.Abs(nextRoot - 12 - root) < Math.Abs(nextRoot - root) && nextRoot - 12 >= low - 3) nextRoot -= 12;
                int approach = nextRoot > root ? nextRoot - 1 : nextRoot + 1;
                bool walk = walkBar != null && walkBar(bar);
                switch (style)
                {
                    case "two":
                        if (c.Beats >= 4 && walk)
                        {
                            Add(evs, c.Beat, 0.9, root, 1f); Add(evs, c.Beat + 1, 0.9, third, 0.8f);
                            Add(evs, c.Beat + 2, 0.9, fifth, 0.9f); Add(evs, c.Beat + 3, 0.9, approach, 0.85f);
                        }
                        else if (c.Beats >= 4)
                        {
                            Add(evs, c.Beat, 1.6, root, 1f); Add(evs, c.Beat + 2, 1.6, fifth, 0.85f);
                        }
                        else if (walk && c.Beats >= 2)
                        {
                            Add(evs, c.Beat, 0.9, root, 1f); Add(evs, c.Beat + 1, 0.9, approach, 0.85f);
                        }
                        else Add(evs, c.Beat, c.Beats * 0.85, root, 1f);
                        break;
                    case "walk":
                        if (c.Beats >= 4)
                        {
                            Add(evs, c.Beat, 0.8, root, 1f); Add(evs, c.Beat + 1, 0.8, fifth, 0.8f);
                            Add(evs, c.Beat + 2, 0.8, root + 12 <= low + 16 ? root + 12 : third, 0.85f);
                            Add(evs, c.Beat + 3, 0.8, walk ? approach : fifth, 0.8f);
                        }
                        else
                        {
                            Add(evs, c.Beat, 0.8, root, 1f);
                            if (c.Beats >= 2) Add(evs, c.Beat + 1, 0.8, walk ? approach : fifth, 0.8f);
                        }
                        break;
                    case "half":
                        if (c.Beats >= 4) { Add(evs, c.Beat, 1.9, root, 1f); Add(evs, c.Beat + 2, 1.9, fifth, 0.8f); }
                        else Add(evs, c.Beat, c.Beats * 0.95, root, 1f);
                        break;
                    case "waltz":
                        Add(evs, c.Beat, c.Beats * 0.95, root, 1f);
                        break;
                    case "jig":
                        for (double b = 0; b < c.Beats - 1e-6; b += 3)
                            Add(evs, c.Beat + b, 2.4, (b / 3) % 2 == 0 ? root : fifth, (b / 3) % 2 == 0 ? 1f : 0.8f);
                        break;
                    default: throw new ArgumentException("bass style " + style);
                }
            }
            for (int i = 0; i < evs.Count; i++) { var e = evs[i]; e.Vel *= vel; evs[i] = e; }
            return ToHits(s, evs);
        }

        static void Add(List<Ev> evs, double beat, double beats, int midi, float vel)
        {
            evs.Add(new Ev { Beat = beat, Beats = beats, Midi = midi, Vel = vel });
        }

        /// Arpeggios over a chord ladder: pattern entries index the chord tones ascending from
        /// the root placed at `low` (0 = root, 1 = next chord tone, …). -1 is a rest.
        public static List<Hit> Arp(Song s, List<Chord> chords, int[] pattern, double stepBeats, int low, double ringBeats, float vel, float[] accents = null)
        {
            var hits = new List<Hit>();
            int steps = (int)Math.Round(s.TotalBeats / stepBeats);
            for (int k = 0; k < steps; k++)
            {
                double beat = k * stepBeats;
                var c = At(chords, beat + 1e-6);
                double posInChord = beat - c.Beat;
                int idx = (int)Math.Round(posInChord / stepBeats) % pattern.Length;
                int deg = pattern[idx];
                if (deg < 0) continue;
                int midi = Ladder(c, low, deg);
                float v = vel * (accents != null ? accents[idx % accents.Length] : 1f);
                double t = s.Sec(beat);
                hits.Add(new Hit { T = t, Dur = s.Sec(beat + ringBeats) - t, Midi = midi, Vel = v, Beat = beat });
            }
            return hits;
        }

        public static int Ladder(Chord c, int low, int deg)
        {
            int root = Place(c.Root, low);
            var tones = new List<int>();
            foreach (var iv in c.Iv) { int x = iv % 12; if (!tones.Contains(x)) tones.Add(x); }
            tones.Sort();
            int n = tones.Count;
            int oct = deg / n, i = deg % n;
            return root + tones[i] + 12 * oct;
        }

        /// Held chords for a pad.
        public static List<Hit> Pad(Song s, List<Chord> chords, int low, float vel, Func<int, bool> barOn)
        {
            var hits = new List<Hit>();
            foreach (var c in chords)
            {
                int bar = (int)Math.Floor(c.Beat / s.BeatsPerBar + 1e-9);
                if (barOn != null && !barOn(bar)) continue;
                foreach (var m in Voicing(c, low, 3))
                {
                    double t = s.Sec(c.Beat);
                    hits.Add(new Hit { T = t, Dur = s.Sec(c.Beat + c.Beats) - t, Midi = m, Vel = vel, Beat = c.Beat });
                }
            }
            return hits;
        }

        /// Percussion grid, one char per step: X accent, x normal, o ghost, h/l high/low
        /// (Tag 1/0, for two-tone woodblocks), . nothing.
        public static List<Hit> Grid(Song s, Func<int, string> pattern, float vel)
        {
            var hits = new List<Hit>();
            for (int bar = 0; bar < s.Bars; bar++)
            {
                string p = pattern(bar);
                if (string.IsNullOrEmpty(p)) continue;
                double step = (double)s.BeatsPerBar / p.Length;
                for (int k = 0; k < p.Length; k++)
                {
                    char ch = p[k];
                    if (ch == '.') continue;
                    float v = ch == 'X' ? 1f : ch == 'x' ? 0.65f : ch == 'o' ? 0.35f : 0.8f;
                    double beat = bar * s.BeatsPerBar + k * step;
                    double t = s.Sec(beat);
                    hits.Add(new Hit { T = t, Dur = s.Sec(beat + step) - t, Midi = 0, Vel = v * vel, Tag = ch == 'h' ? 1 : 0, Beat = beat });
                }
            }
            return hits;
        }

        /// A few milliseconds of timing and a few percent of velocity, deterministic. A grid
        /// that is exactly on the grid sounds like a ringtone.
        public static List<Hit> Humanise(List<Hit> hits, ulong seed, double ms, double velJitter)
        {
            var rng = new Rng(seed);
            for (int i = 0; i < hits.Count; i++)
            {
                var h = hits[i];
                double j = rng.Bi() * ms * 0.001;
                h.T += j; h.Dur = Math.Max(0.02, h.Dur - j * 0.5);
                h.Vel *= (float)(1 + rng.Bi() * velJitter);
                hits[i] = h;
            }
            return hits;
        }
    }
}

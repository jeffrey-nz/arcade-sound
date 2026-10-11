// A Track: a song written out per part, the way a 1990s arcade driver held it.
//
// Where a Song (Song.cs) is a tune over chords that Band arranges in a style, a Track says
// what every part plays: a 16th-note bass ostinato, brass stabs answering the lead, a fill
// into each section. It is still data — patterns as strings, sections as lists — so a song
// can be read and changed without reading the renderer.
//
// ── THE SHAPE ────────────────────────────────────────────────────────────────────────
//
//   Parts     name → Part: which instrument, its octave, level, pan, sends
//   Patterns  name → a line of notes (below)
//   Beats     name → a drum grid (below)
//   Sections  each: a name, a length in bars, its chords, and what each part plays
//   Intro     the sections played once ("intro")
//   Body      the sections that loop ("A B A C")
//
// ── A PATTERN ────────────────────────────────────────────────────────────────────────
//
// Tokens separated by spaces, one per step (a 16th unless StepsPerBar says otherwise);
// '|' is ignored, for the eye.
//
//   C5  Bb4  F#3     a note
//   @0  @7  @-5      semitones from the chord's root (its slash bass if it has one), in
//                    the part's octave: a bass line written once follows every chord
//   ^0 ^1 ^2 ^3      the chord's tones by index (root, 3rd, 5th, 7th; ^3 on a triad is
//                    the root an octave up): arpeggios
//   *                the whole chord, voiced in the part's octave: pads and stabs
//   C5+E5+G5         notes struck together
//   .                a rest           _   hold the previous note (or rest) one more step
//   :n               after a token: it lasts n steps ("D5:4" = "D5 _ _ _")
//   !  '  ,          after a token: accent (1.0), ghost (0.5), soft (0.65); default 0.8
//
// In a section, a part's line is pattern names in order, looped to fill the section:
// "melA melB", "bass*7 bassfill", "melA>5" (transposed up 5), "~" or "~*2" (bars of rest).
//
// ── A BEAT ───────────────────────────────────────────────────────────────────────────
//
// One line per drum lane (DrumKit), a lane name then one character per step:
//
//   k  x . . . x . . . x . . . x . . .
//   s  . . . . X . . . . . . . X . . g
//
// x hit · X accent · g ghost · . nothing (spaces and '|' are ignored).
//
// ── LOOPS ────────────────────────────────────────────────────────────────────────────
//
// A looping Track renders to ONE buffer: the intro, then the body exactly once, with
// everything that rings past the end wrapped onto the body's start (Mix.LoopStart). Play
// it with loop on and the loop offset at the end of the intro; RenderResult.LoopStart says
// where that is, in frames and seconds.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ArcadeSound
{
    public sealed class Part
    {
        /// "fm:Brass" (FmPatches.All), "band:SynthBrass" (a Band Voice), "bass:Slap" (a
        /// Band BassVoice), "pluck" (Karplus–Strong), "whistle", or "drums".
        public string Instrument;
        /// An FM patch to play instead of looking `Instrument` up (a game's own patch).
        public FmPatch Patch;
        public int Octave = 4;
        public float Gain = 1f, Pan = 0f, Send = 0.15f, Echo = 0f;
        /// The share of each note's length it sounds (legato 1, staccato 0.5).
        public float Gate = 0.92f;
        /// Play another part's notes, moved this many steps along the Track's scale
        /// (-2 = a diatonic third below): a brass section from one written line.
        public string Doubles;
        public int Degrees;
        public int Transpose;
        public Bus Bus = Bus.Main;
        /// The kit a "drums" part plays (null: the Track's).
        public DrumKit Kit;

        public Part() { }
        public Part(string instrument, int octave = 4, float gain = 1f, float pan = 0f, float send = 0.15f, float echo = 0f)
        { Instrument = instrument; Octave = octave; Gain = gain; Pan = pan; Send = send; Echo = echo; }
    }

    public sealed class Section
    {
        public string Name;
        public int Bars;
        /// Chord per bar by default; "Dm*2" two bars, "C*0.5 G*0.5" half each. "N.C." none.
        public string Chords = "";
        public int Transpose;
        public readonly Dictionary<string, string> Play = new Dictionary<string, string>();

        public Section(string name, int bars, string chords = "") { Name = name; Bars = bars; Chords = chords; }
        public string this[string part] { get => Play.TryGetValue(part, out var v) ? v : null; set => Play[part] = value; }
    }

    public sealed class Track
    {
        public string Name = "track";
        public float Bpm = 150f;
        public int StepsPerBar = 16;
        /// 0 straight .. 1 heavy swing on the off-beat sixteenths.
        public float Swing = 0f;
        /// Pitch classes for Part.Doubles harmony (and the "fits" check).
        public int[] Scale = Scales.CMajor;
        public bool Loop = true;
        /// Seconds rendered after a one-shot's last bar, for its tails.
        public float Tail = 2f;
        /// Echo time in steps (3 = a dotted eighth).
        public float EchoSteps = 3f;
        public DrumKit Kit;
        public MasterOptions Master = new MasterOptions();
        public int Seed = 1;

        public readonly Dictionary<string, Part> Parts = new Dictionary<string, Part>();
        public readonly Dictionary<string, string> Patterns = new Dictionary<string, string>();
        public readonly Dictionary<string, string> Beats = new Dictionary<string, string>();
        public readonly List<Section> Sections = new List<Section>();
        public string Intro = "";
        public string Body = "";

        public Section Find(string name) => Sections.FirstOrDefault(s => s.Name == name)
                                            ?? throw new FormatException($"{Name}: no section '{name}'");
    }

    public sealed class RenderResult
    {
        /// Interleaved stereo.
        public float[] Stereo;
        public int Rate, Frames, LoopStart;
        public bool Loop;
        public float Seconds => Frames / (float)Rate;
        public float LoopStartSeconds => LoopStart / (float)Rate;
        public List<string> Warnings = new List<string>();
    }

    /// One parsed note event: when, how long, what (unresolved), how hard.
    public struct NoteEvent
    {
        public int Step, Len;
        public string[] Atoms;
        public float Vel;
    }

    public static class Tracker
    {
        public static int StepsOf(Track t, string sections) =>
            ExpandSections(t, sections).Sum(s => s.Bars * t.StepsPerBar);

        public static List<Section> ExpandSections(Track t, string list)
        {
            var o = new List<Section>();
            foreach (var tok in Tokens(list))
            {
                SplitRepeat(tok, out string name, out int n);
                var s = t.Find(name);
                for (int i = 0; i < n; i++) o.Add(s);
            }
            return o;
        }

        /// Render a Track. `only` renders just the named parts (a stem, to balance a mix by
        /// measurement); `raw` skips the master stage's levelling (the stem's true level).
        public static RenderResult Render(Track t, int rate, ICollection<string> only = null, bool raw = false)
        {
            var intro = ExpandSections(t, t.Intro);
            var body = ExpandSections(t, t.Body);
            if (body.Count == 0) throw new FormatException($"{t.Name}: no Body");
            // A step is a 16th in 4/4 (16 steps a bar). In a 12-step bar (6/8, 12/8) the beat is
            // a dotted quarter and a step is a third of it.
            float stepSec = t.StepsPerBar == 12 ? 60f / t.Bpm / 3f : 60f / t.Bpm / (t.StepsPerBar / 4f);
            int introSteps = intro.Sum(s => s.Bars * t.StepsPerBar), bodySteps = body.Sum(s => s.Bars * t.StepsPerBar);
            int introFrames = (int)MathF.Round(introSteps * stepSec * rate);
            int totalFrames = (int)MathF.Round((introSteps + bodySteps) * stepSec * rate);
            if (!t.Loop) totalFrames += (int)(t.Tail * rate);
            var m = new Mix(totalFrames, t.Loop, stepSec * 4f, t.Swing, t.Seed * 7919 + 17, rate, t.Loop ? introFrames : 0);
            var res = new RenderResult { Rate = rate, Frames = totalFrames, LoopStart = t.Loop ? introFrames : 0, Loop = t.Loop };
            var whistles = new Dictionary<string, List<Hit>>();

            int g0 = 0;
            foreach (var sec in intro.Concat(body))
            {
                RenderSection(t, sec, g0, m, stepSec, whistles, res.Warnings, only);
                g0 += sec.Bars * t.StepsPerBar;
            }
            foreach (var kv in whistles)
            {
                var p = t.Parts[kv.Key];
                Physical.Whistle(m, kv.Value, p.Gain, p.Pan, p.Send, 30f, t.Seed, bus: p.Bus, echo: p.Echo);
            }
            var o = t.Master;
            o.EchoSeconds = t.EchoSteps * stepSec;
            if (raw)
            {
                o = new MasterOptions
                {
                    ReverbWet = o.ReverbWet, ReverbFeedback = o.ReverbFeedback, ReverbDamp = o.ReverbDamp, DuckDepth = o.DuckDepth,
                    EchoSeconds = o.EchoSeconds, EchoFeedback = o.EchoFeedback, EchoWet = o.EchoWet, Crunch = o.Crunch,
                    Drive = 0f, TargetLufs = float.NaN, TargetRmsDb = float.NaN, PeakLevel = float.NaN, Ceiling = 1e9f, TailFade = o.TailFade,
                };
            }
            res.Stereo = Master.Finish(m, o);
            return res;
        }

        private struct ChordAt { public int Start, End, Root, Bass; public int[] Tones; }

        private static List<ChordAt> ChordLine(Track t, Section sec)
        {
            var list = new List<ChordAt>();
            int total = sec.Bars * t.StepsPerBar, at = 0;
            var toks = Tokens(sec.Chords);
            if (toks.Count == 0) return list;
            int k = 0;
            while (at < total)
            {
                string tok = toks[k % toks.Count]; k++;
                float bars = 1f;
                int star = tok.IndexOf('*');
                if (star > 0) { bars = float.Parse(tok.Substring(star + 1), CultureInfo.InvariantCulture); tok = tok.Substring(0, star); }
                int len = Math.Max(1, (int)MathF.Round(bars * t.StepsPerBar));
                if (tok != "N.C." && tok != "-")
                {
                    string main = tok, bass = null;
                    int slash = tok.IndexOf('/');
                    if (slash > 0) { main = tok.Substring(0, slash); bass = tok.Substring(slash + 1); }
                    Notation.ParseChord(main, out int root, out int[] tones);
                    int bpc = root;
                    if (bass != null) Notation.ParseChord(bass, out bpc, out _);
                    root = Mod12(root + sec.Transpose); bpc = Mod12(bpc + sec.Transpose);
                    list.Add(new ChordAt { Start = at, End = at + len, Root = root, Bass = bpc, Tones = tones });
                }
                at += len;
            }
            return list;
        }

        private static void RenderSection(Track t, Section sec, int g0, Mix m, float stepSec,
                                          Dictionary<string, List<Hit>> whistles, List<string> warn, ICollection<string> only)
        {
            int total = sec.Bars * t.StepsPerBar;
            var chords = ChordLine(t, sec);
            ChordAt? Chord(int step)
            {
                foreach (var c in chords) if (step >= c.Start && step < c.End) return c;
                return null;
            }

            // Every melodic part's events first (a doubling part needs its source's).
            var resolved = new Dictionary<string, List<(int step, int len, int[] midis, float vel)>>();
            foreach (var kv in sec.Play)
            {
                if (!t.Parts.TryGetValue(kv.Key, out var part)) throw new FormatException($"{t.Name}/{sec.Name}: no part '{kv.Key}'");
                if (part.Instrument == "drums") continue;
                var list = new List<(int, int, int[], float)>();
                foreach (var (pat, offset, tr) in Sequence(t, kv.Value, total, false, $"{t.Name}/{sec.Name}/{kv.Key}", warn))
                {
                    foreach (var e in ParsePattern(pat, $"{t.Name}: pattern"))
                    {
                        int step = offset + e.Step;
                        if (step >= total) break;
                        var ch = Chord(step);
                        var midis = new List<int>();
                        foreach (var a in e.Atoms) midis.AddRange(Resolve(a, part, ch, tr + sec.Transpose + part.Transpose));
                        if (midis.Count > 0) list.Add((step, Math.Min(e.Len, total - step + 64), midis.ToArray(), e.Vel));
                    }
                }
                resolved[kv.Key] = list;
            }
            foreach (var kv in t.Parts)
            {
                var part = kv.Value;
                if (part.Doubles == null || !resolved.TryGetValue(part.Doubles, out var src) || sec.Play.ContainsKey(kv.Key)) continue;
                var scale = t.Scale.Select(pc => Mod12(pc + sec.Transpose)).ToArray();
                resolved[kv.Key] = src.Select(e => (e.step, e.len, e.midis.Select(x => Diatonic(x, part.Degrees, scale) + part.Transpose).ToArray(), e.vel)).ToList();
            }

            foreach (var kv in resolved)
            {
                if (only != null && !only.Contains(kv.Key)) continue;
                var part = t.Parts[kv.Key];
                foreach (var (step, len, midis, vel) in kv.Value)
                {
                    float at = m.Step(g0 + step);
                    float dur = (m.Step(g0 + step + len) - at) * part.Gate;
                    Play(m, t, part, kv.Key, at, dur, midis, vel, whistles);
                }
            }

            // Drums.
            foreach (var kv in sec.Play)
            {
                var part = t.Parts[kv.Key];
                if (part.Instrument != "drums" || (only != null && !only.Contains(kv.Key))) continue;
                var kit = part.Kit ?? t.Kit ?? DrumKit.Cps;
                foreach (var (beat, offset, _) in Sequence(t, kv.Value, total, true, $"{t.Name}/{sec.Name}/{kv.Key}", warn))
                    foreach (var (lane, step, vel) in ParseBeat(beat, $"{t.Name}: beat"))
                    {
                        int s = offset + step;
                        if (s >= total) continue;
                        if (!kit.Lanes.TryGetValue(lane, out var play)) throw new FormatException($"{t.Name}: kit '{kit.Name}' has no lane '{lane}'");
                        var ch = Chord(s);
                        var ctx = new DrumContext
                        {
                            Gain = part.Gain, Pan = part.Pan, Send = part.Send / 0.15f, StepSeconds = stepSec, Bus = part.Bus,
                            RootMidi = ch.HasValue ? 48 + ch.Value.Root : 48,
                            Chord = ch.HasValue ? Voice(ch.Value, 60) : null,
                        };
                        play(m, m.Step(g0 + s), vel, ctx);
                    }
            }
        }

        private static void Play(Mix m, Track t, Part p, string name, float at, float dur, int[] midis, float vel,
                                 Dictionary<string, List<Hit>> whistles)
        {
            float g = p.Gain * vel;
            string inst = p.Instrument ?? "";
            if (p.Patch != null || inst.StartsWith("fm:"))
            {
                var patch = p.Patch ?? (FmPatches.All.TryGetValue(inst.Substring(3), out var x) ? x : throw new FormatException($"{t.Name}: no FM patch '{inst}'"));
                float cg = midis.Length > 1 ? 1f / MathF.Pow(midis.Length, 0.5f) : 1f;
                foreach (int midi in midis) Fm.Note(m, patch, at, dur, midi, vel, p.Gain * cg, p.Pan, p.Send, p.Bus, p.Echo);
            }
            else if (inst.StartsWith("band:"))
            {
                var v = (Voice)Enum.Parse(typeof(Voice), inst.Substring(5));
                if (midis.Length > 1) Band.PlayChord(m, v, at, dur, midis, g * 0.2f, p.Pan, p.Send, p.Bus == Bus.Pad);
                else Band.Note(m, v, at, dur, midis[0], g * 0.2f, p.Pan, p.Send);
            }
            else if (inst.StartsWith("bass:"))
            {
                var v = (BassVoice)Enum.Parse(typeof(BassVoice), inst.Substring(5));
                foreach (int midi in midis) Band.BassNote(m, v, at, dur, midi, g * 0.25f, vel > 0.9f);
            }
            else if (inst == "pluck")
            {
                foreach (int midi in midis)
                    Physical.Pluck(m, at, midi, dur, g * 0.5f, p.Pan, p.Send, seed: midi * 31 + (int)(at * 100), bus: p.Bus, echo: p.Echo);
            }
            else if (inst == "whistle")
            {
                if (!whistles.TryGetValue(name, out var list)) whistles[name] = list = new List<Hit>();
                foreach (int midi in midis) list.Add(new Hit(at, dur, midi, vel));
            }
            else throw new FormatException($"{t.Name}: unknown instrument '{inst}'");
        }

        // ── RESOLVING ─────────────────────────────────────────────────────────────────

        private static IEnumerable<int> Resolve(string atom, Part p, ChordAt? ch, int transpose)
        {
            if (atom.StartsWith("@") || atom.StartsWith("^") || atom == "*")
            {
                if (!ch.HasValue) yield break;
                var c = ch.Value;
                int baseC = (p.Octave + 1) * 12;
                if (atom == "*")
                {
                    foreach (int x in Voice(c, baseC)) yield return x;
                    yield break;
                }
                int n = int.Parse(atom.Substring(1), CultureInfo.InvariantCulture);
                if (atom[0] == '@') { yield return baseC + c.Bass + n; yield break; }
                int k = c.Tones.Length;
                int oct = (int)MathF.Floor(n / (float)k), idx = ((n % k) + k) % k;
                yield return baseC + c.Root + c.Tones[idx] + 12 * oct;
                yield break;
            }
            yield return Notation.Midi(atom) + transpose;
        }

        /// A chord's tones folded into the octave from `floor` up: close voicing that moves
        /// little from chord to chord.
        private static int[] Voice(ChordAt c, int floor)
        {
            var v = new List<int>();
            foreach (int tone in c.Tones) v.Add(floor + Mod12(c.Root + tone));
            v.Sort();
            return v.ToArray();
        }

        private static int Diatonic(int midi, int degrees, int[] scale)
        {
            var pcs = scale.Distinct().OrderBy(x => x).ToArray();
            int oct = (int)MathF.Floor(midi / 12f), pc = Mod12(midi);
            int idx = 0;
            for (int i = 0; i < pcs.Length; i++) if (pcs[i] <= pc) idx = i;
            int off = pc - pcs[idx];
            int j = idx + degrees;
            int o2 = (int)MathF.Floor(j / (float)pcs.Length);
            j = ((j % pcs.Length) + pcs.Length) % pcs.Length;
            return (oct + o2) * 12 + pcs[j] + off;
        }

        private static int Mod12(int x) => ((x % 12) + 12) % 12;

        // ── PARSING ───────────────────────────────────────────────────────────────────

        private static List<string> Tokens(string s) =>
            (s ?? "").Split(new[] { ' ', '\t', '\n', '\r', '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();

        private static void SplitRepeat(string tok, out string name, out int n)
        {
            n = 1; name = tok;
            int star = tok.LastIndexOf('*');
            if (star > 0 && int.TryParse(tok.Substring(star + 1), out int r)) { n = r; name = tok.Substring(0, star); }
        }

        /// A part's line in a section: (pattern text, start step, transpose) looped to fill
        /// `total` steps.
        private static IEnumerable<(string, int, int)> Sequence(Track t, string line, int total, bool beats, string where, List<string> warn)
        {
            var seq = new List<(string text, int len, int tr)>();
            foreach (var tok in Tokens(line))
            {
                SplitRepeat(tok, out string name, out int n);
                int tr = 0;
                int gt = name.IndexOf('>');
                if (gt > 0) { tr = int.Parse(name.Substring(gt + 1), CultureInfo.InvariantCulture); name = name.Substring(0, gt); }
                string text; int len;
                if (name == "~" || name == "-") { text = beats ? "" : ""; len = t.StepsPerBar; }
                else if (beats)
                {
                    if (!t.Beats.TryGetValue(name, out text)) throw new FormatException($"{where}: no beat '{name}'");
                    len = BeatLength(text);
                }
                else
                {
                    if (!t.Patterns.TryGetValue(name, out text)) throw new FormatException($"{where}: no pattern '{name}'");
                    len = PatternLength(text);
                }
                if (len % t.StepsPerBar != 0)
                    warn.Add($"{where}: '{name}' is {len} steps, not a whole number of {t.StepsPerBar}-step bars");
                for (int i = 0; i < n; i++) seq.Add((text, len, tr));
            }
            if (seq.Count == 0) yield break;
            int sum = seq.Sum(x => x.len);
            if (sum == 0) yield break;
            if (sum != total && (sum > total || total % sum != 0))
                warn.Add($"{where}: the line is {sum} steps against a {total}-step section");
            int at = 0, k = 0;
            while (at < total)
            {
                var s = seq[k % seq.Count]; k++;
                if (s.text.Length > 0) yield return (s.text, at, s.tr);
                at += s.len;
            }
        }

        public static int PatternLength(string text) => ParseTokens(text, out _);

        public static List<NoteEvent> ParsePattern(string text, string where = "pattern")
        {
            ParseTokens(text, out var events);
            return events;
        }

        private static int ParseTokens(string text, out List<NoteEvent> events)
        {
            events = new List<NoteEvent>();
            int step = 0;
            bool lastWasNote = false;
            foreach (var raw in Tokens(text))
            {
                string tok = raw;
                float vel = 0.8f;
                while (tok.Length > 1 && (tok.EndsWith("!") || tok.EndsWith("'") || tok.EndsWith(",")))
                {
                    char c = tok[tok.Length - 1];
                    vel = c == '!' ? 1f : c == '\'' ? 0.5f : 0.65f;
                    tok = tok.Substring(0, tok.Length - 1);
                }
                int len = 1;
                int colon = tok.IndexOf(':');
                if (colon > 0) { len = int.Parse(tok.Substring(colon + 1), CultureInfo.InvariantCulture); tok = tok.Substring(0, colon); }
                if (tok == "_")
                {
                    if (lastWasNote && events.Count > 0) { var e = events[events.Count - 1]; e.Len += len; events[events.Count - 1] = e; }
                    step += len;
                    continue;
                }
                if (tok == ".") { step += len; lastWasNote = false; continue; }
                events.Add(new NoteEvent { Step = step, Len = len, Atoms = tok.Split('+'), Vel = vel });
                lastWasNote = true;
                step += len;
            }
            return step;
        }

        public static int BeatLength(string text)
        {
            int max = 0;
            foreach (var line in (text ?? "").Split(new[] { '\n', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                max = Math.Max(max, Cells(parts[1]).Count);
            }
            return max;
        }

        public static List<(string lane, int step, float vel)> ParseBeat(string text, string where = "beat")
        {
            var o = new List<(string, int, float)>();
            foreach (var line in (text ?? "").Split(new[] { '\n', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                var cells = Cells(parts[1]);
                for (int i = 0; i < cells.Count; i++)
                {
                    char c = cells[i];
                    if (c == '.') continue;
                    float vel = c == 'X' ? 1f : c == 'g' ? 0.45f : c == 'x' ? 0.8f : throw new FormatException($"{where}: '{c}' in lane {parts[0]}");
                    o.Add((parts[0], i, vel));
                }
            }
            return o;
        }

        private static List<char> Cells(string s) => s.Where(c => c != ' ' && c != '|' && c != '\t').ToList();
    }
}

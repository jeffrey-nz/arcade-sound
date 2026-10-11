// arcade-sound profile Homeward (Cowming Home's double-precision synth): the band and the
// mix, split out of the Unity build's Music.cs (Assets/Scripts/Audio at the tag unity-final,
// via homeward-godot tools/sound/unity/, 89c8466). What a tune IS stays in the game (its Tune
// enum, Music.Arrange and every tune body); what turns an Arrangement into samples is here,
// line for line as it was: the parts in order, each seeded 1000 + Number × 7919 + 104729 per
// part with an LCG per hit, the Freeverb room, DC removal, then -18 dBFS RMS under a 0.89
// limiter (a loop's limiter wraps) or, for a one-shot, trims at -52/-48/-40 dB and edge fades.
// Changed: the namespace, `internal` made public, Arrangement.Number for Arrangement.Tune.

namespace ArcadeSound.Profiles.Homeward
{
    using System;
    using System.Collections.Generic;

    public enum Kind
    {
        MusicBox, Glock, Marimba, MarimbaRoll, Uke, Harp, Pizz, Bass, PizzBass, Whistle, Flute,
        Reed, ReedPad, ReedChop, Bassoon, Horn, Drone, PadLong, Shaker, Woodblock, Kick,
    }

    public sealed class Part
    {
        public string Name;
        public Kind Kind;
        public List<Hit> Hits;
        public double Gain = 1, Pan, Send = 0.2;
        public bool Melody;
    }

    public sealed class Arrangement
    {
        /// The piece's number, which seeds every part: 1000 + Number × 7919, then +104729 per
        /// part (Homeward: its Tune enum value). Was `Tune Tune`, the game's enum.
        public int Number;
        public bool Loops;
        public double Seconds;        // loop length, or the nominal length of a one-shot
        public double Bar;            // seconds per bar (before any ritardando)
        public string Key = "";       // e.g. "D major" — the gate refuses two herding loops alike
        public double Tempo;          // felt beats per minute (a 6/8 jig counts dotted quarters)
        public double Room = 0.80, Damp = 0.35, Wet = 1.0;
        public readonly List<Part> Parts = new List<Part>();
        public Song Song;
        public List<Chord> Chords;    // the harmony the melody is checked against

        public Part Add(string name, Kind kind, List<Hit> hits, double gain, double pan, double send, bool melody = false)
        {
            var p = new Part { Name = name, Kind = kind, Hits = hits, Gain = gain, Pan = pan, Send = send, Melody = melody };
            Parts.Add(p);
            return p;
        }
    }

    /// A rendered tune as two planar channels. The audible audio is [Start, Start+Frames);
    /// keeping it planar and un-sliced is what lets AudioDirector upload a minute of music
    /// without ever holding a second, interleaved copy of it.
    public sealed class RenderedTune
    {
        public int Number;            // Arrangement.Number (was Tune Tune)
        public float[] Left, Right;
        public int Start, Frames;
        public bool Loops;
    }

    public static class Renderer
    {
        public const int SampleRate = 32000;

        /// Every tune (loops and one-shots) is normalised to this RMS, then peak-limited.
        public const double TargetRmsDb = -18.0;
        public const double PeakCeiling = 0.89;

        public static RenderedTune Render(Arrangement a, string solo, bool wet, double fixedGain, out double appliedGain)
        {
            int n = a.Loops ? (int)Math.Round(a.Seconds * SampleRate) : (int)((a.Seconds + 4.0) * SampleRate);
            var bus = new Bus(n, a.Loops);
            ulong seed = 1000 + (ulong)a.Number * 7919;
            foreach (var p in a.Parts)
            {
                seed += 104729;
                if (solo != null && p.Name != solo) continue;
                RenderPart(bus, p, seed);
            }
            if (wet) new Reverb(a.Room, a.Damp).Process(bus, a.Wet);
            // The send has been read; its array becomes the limiter's scratch instead of a
            // fourth full-length allocation.
            float[] scratch = bus.Send;
            bus.Send = null;
            Master.RemoveDc(bus.L, a.Loops);
            Master.RemoveDc(bus.R, a.Loops);
            var r = new RenderedTune { Number = a.Number, Left = bus.L, Right = bus.R, Loops = a.Loops, Start = 0, Frames = n };

            if (fixedGain > 0)
            {
                float k = (float)fixedGain;
                for (int i = 0; i < n; i++) { bus.L[i] *= k; bus.R[i] *= k; }
                appliedGain = fixedGain;
                return r;
            }

            int from = 0, count = n;
            if (!a.Loops)
            {
                // Measure loudness on the trimmed one-shot, so the ring-out room is not counted.
                int s0, s1;
                Master.TrimRange(bus.L, bus.R, 0, n, -52, out s0, out s1);
                from = s0; count = s1 - s0;
            }
            Master.Normalise(bus.L, bus.R, from, count, TargetRmsDb, PeakCeiling, a.Loops, scratch, out appliedGain);
            if (!a.Loops)
            {
                // The tail is cut where its PEAK falls to -40 dBFS — 22 dB under the music — and
                // faded over 120 ms. Cutting at a lower peak leaves a long near-silent reverb
                // hiss that the ear files as "dead air" before the next thing plays.
                int s0, s1, e0, e1;
                Master.TrimRange(bus.L, bus.R, from, count, -48, out s0, out s1);
                Master.TrimRange(bus.L, bus.R, from, count, -40, out e0, out e1);
                from = s0; count = Math.Max(e1, s0 + 1) - s0;
                Master.FadeEdges(bus.L, from, count, 0.002, 0.12);
                Master.FadeEdges(bus.R, from, count, 0.002, 0.12);
            }
            r.Start = from; r.Frames = count;
            return r;
        }

        static void RenderPart(Bus bus, Part p, ulong seed)
        {
            ulong s = seed;
            if (p.Kind == Kind.Whistle)
            {
                Inst.Whistle(bus, new List<Hit>(p.Hits), p.Gain * 0.55, p.Pan, p.Send, 9, s);
                return;
            }
            if (p.Kind == Kind.Flute)
            {
                // softer, breathier, slower to speak and to let go; a smaller vibrato
                Inst.Whistle(bus, new List<Hit>(p.Hits), p.Gain * 0.5, p.Pan, p.Send, 7, s, 0.06, 0.05, 0.14, 0.22);
                return;
            }
            foreach (var h in p.Hits)
            {
                s = s * 6364136223846793005UL + 1442695040888963407UL;
                double f = Dsp.MidiToHz(h.Midi);
                double g = p.Gain;
                switch (p.Kind)
                {
                    case Kind.MusicBox: Inst.Strike(bus, h.T, f, h.Dur, g * 0.5, p.Pan, p.Send, Inst.MusicBox, h.Vel, s); break;
                    case Kind.Glock: Inst.Strike(bus, h.T, f, h.Dur, g * 0.4, p.Pan, p.Send, Inst.Glock, h.Vel, s); break;
                    case Kind.Marimba: Inst.Strike(bus, h.T, f, h.Dur, g * 0.55, p.Pan, p.Send, Inst.Marimba, h.Vel, s); break;
                    case Kind.MarimbaRoll:
                        Inst.Strike(bus, h.T, f, h.Dur, g * 0.55, p.Pan, p.Send, Inst.Marimba, h.Vel, s);
                        if (h.Dur >= 1.0)
                        {
                            // A soft roll on long notes, so a held marimba note is held and not a gap.
                            int k = 0;
                            for (double rt = h.T + 0.16; rt < h.T + h.Dur - 0.12; rt += 0.115, k++)
                                Inst.Strike(bus, rt, f, 0.1, g * 0.55, p.Pan, p.Send, Inst.Marimba, h.Vel * (k % 2 == 0 ? 0.34 : 0.28), s + (ulong)k);
                        }
                        break;
                    case Kind.Uke: Inst.Pluck(bus, h.T, f, h.Dur, g * 0.45 * h.Vel, p.Pan, p.Send, 1.1, 0.42, 0.45, 0.07, s); break;
                    case Kind.Harp: Inst.Pluck(bus, h.T, f, h.Dur, g * 0.45 * h.Vel, p.Pan, p.Send, 2.4, 0.22, 0.3, 0.35, s); break;
                    case Kind.Pizz: Inst.Pluck(bus, h.T, f, Math.Min(h.Dur, 0.12), g * 0.45 * h.Vel, p.Pan, p.Send, 0.5, 0.5, 0.35, 0.05, s); break;
                    case Kind.PizzBass: Inst.Pluck(bus, h.T, f, h.Dur, g * 0.6 * h.Vel, p.Pan, p.Send, 0.9, 0.5, 0.25, 0.08, s); break;
                    case Kind.Bass: Inst.Strike(bus, h.T, f, h.Dur, g * 0.5, p.Pan, p.Send, Inst.Bass, h.Vel, s); break;
                    case Kind.Reed: Inst.Reed(bus, h.T, f, h.Dur, g * 0.38, p.Pan, p.Send, 0.02, 0.05, 5.0, 4, h.Vel); break;
                    case Kind.ReedPad: Inst.Reed(bus, h.T, f, h.Dur, g * 0.3, p.Pan, p.Send, 0.18, 0.25, 2.2, 5, h.Vel); break;
                    case Kind.ReedChop: Inst.Reed(bus, h.T, f, Math.Min(h.Dur, 0.14), g * 0.3, p.Pan, p.Send, 0.008, 0.04, 3.5, 5, h.Vel); break;
                    // plucky and a little nasal: a resonant low-pass and a decay while held
                    case Kind.Bassoon: Inst.Reed(bus, h.T, f, h.Dur * 0.8, g * 0.5, p.Pan, p.Send, 0.012, 0.05, 3.2, 0, h.Vel, 0.9, 1.6); break;
                    case Kind.Horn: Inst.Reed(bus, h.T, f, h.Dur, g * 0.42, p.Pan, p.Send, 0.045, 0.09, 3.0, 3, h.Vel, 0, 0.9); break;
                    case Kind.Drone: Inst.Reed(bus, h.T, f, h.Dur, g * 0.3, p.Pan, p.Send, 0.6, 0.8, 1.6, 6, h.Vel); break;
                    case Kind.PadLong: Inst.Reed(bus, h.T, f, h.Dur, g * 0.3, p.Pan, p.Send, 0.4, 1.2, 2.0, 5, h.Vel); break;
                    case Kind.Shaker: Inst.Shaker(bus, h.T, g * 0.5 * h.Vel, p.Pan, p.Send, s); break;
                    case Kind.Kick: Inst.Kick(bus, h.T, g * 0.6 * h.Vel, p.Pan, s); break;
                    case Kind.Woodblock: Inst.Strike(bus, h.T, h.Tag == 1 ? 1180 : 880, 0.1, g * 0.45, p.Pan, p.Send, Inst.Woodblock, h.Vel, s); break;
                }
            }
        }
    }
}

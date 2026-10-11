// The FM patch library: the CPS-1 band. See Fm.cs for what each field means.
//
// Voiced by the textbook FM recipes for each family (Chowning's brass: a 1:1 pair whose
// modulator opens more slowly than the carrier; the DX7 tine piano: a 14:1 tine over a
// 1:1 body; bells from inharmonic ratios; a square-ish lead from 1:2, which has only odd
// harmonics) and pitched to sit in a Street Fighter II-era mix: bright brass on top, a
// slap bass that pops, an e-piano and bells for colour, strings and choir underneath.
// `tools/sound patches` (the CLI) renders a scale of every one to listen to.

using System.Collections.Generic;

namespace ArcadeSound
{
    public static class FmPatches
    {
        private static FmOp Op(float ratio, float level, float a, float d, float s, float r,
                               float detune = 0f, float d2 = 0f, float ks = 0f, float vel = 0.5f, float ls = 0f)
            => new FmOp { Ratio = ratio, Level = level, Attack = a, Decay = d, Sustain = s, Release = r,
                          Detune = detune, Decay2 = d2, KeyScale = ks, Velocity = vel, LevelScale = ls };

        /// The heroic lead: two detuned 1:1 brass pairs, the modulators opening a beat
        /// behind the carriers (the "blat"), a scoop up into the note, vibrato once held.
        public static readonly FmPatch Brass = new FmPatch
        {
            Name = "Brass", Algorithm = 4, Feedback = 0.55f, Gain = 0.62f,
            VibratoCents = 16f, VibratoHz = 5.6f, VibratoDelay = 0.22f, PitchStart = -0.7f, PitchTime = 0.035f,
            Ops = new[]
            {
                Op(1f, 2.3f, 0.045f, 0.30f, 0.62f, 0.10f, vel: 0.7f, ls: 2f),
                Op(1f, 0.62f, 0.014f, 0.45f, 0.86f, 0.11f),
                Op(1f, 1.7f, 0.055f, 0.35f, 0.55f, 0.10f, detune: 7f, vel: 0.7f, ls: 2f),
                Op(1f, 0.48f, 0.016f, 0.45f, 0.86f, 0.11f, detune: -6f),
            },
        };

        /// Short brass hits for the call-and-response: brighter, quicker, no vibrato.
        public static readonly FmPatch BrassStab = new FmPatch
        {
            Name = "BrassStab", Algorithm = 4, Feedback = 0.7f, Gain = 0.6f, PitchStart = -1.2f, PitchTime = 0.03f,
            MinLength = 0.09f,
            Ops = new[]
            {
                Op(1f, 3.0f, 0.012f, 0.16f, 0.35f, 0.08f, vel: 0.8f, ls: 2f),
                Op(1f, 0.65f, 0.004f, 0.28f, 0.5f, 0.09f),
                Op(1f, 2.4f, 0.016f, 0.14f, 0.3f, 0.08f, detune: 9f, vel: 0.8f, ls: 2f),
                Op(1f, 0.5f, 0.005f, 0.28f, 0.5f, 0.09f, detune: -8f),
            },
        };

        /// A rounder, slower brass: horns for fanfares and marches.
        public static readonly FmPatch Horn = new FmPatch
        {
            Name = "Horn", Algorithm = 4, Feedback = 0.2f, Gain = 0.7f,
            VibratoCents = 10f, VibratoHz = 5f, VibratoDelay = 0.3f, PitchStart = -0.4f, PitchTime = 0.05f,
            Ops = new[]
            {
                Op(1f, 1.2f, 0.07f, 0.4f, 0.7f, 0.14f, ls: 3f),
                Op(1f, 0.6f, 0.03f, 0.5f, 0.9f, 0.16f),
                Op(0.5f, 0.6f, 0.08f, 0.4f, 0.7f, 0.14f),
                Op(1f, 0.42f, 0.035f, 0.5f, 0.9f, 0.16f, detune: 4f),
            },
        };

        /// A synth lead: operator 0's feedback makes a saw, through a second detuned pair.
        public static readonly FmPatch SynthLead = new FmPatch
        {
            Name = "SynthLead", Algorithm = 4, Feedback = 1.05f, Gain = 0.55f,
            VibratoCents = 22f, VibratoHz = 5.8f, VibratoDelay = 0.18f, PitchStart = -0.3f, PitchTime = 0.02f,
            Ops = new[]
            {
                Op(1f, 1.5f, 0.004f, 0.4f, 0.75f, 0.08f, ls: 3f),
                Op(1f, 0.6f, 0.004f, 0.5f, 0.9f, 0.09f),
                Op(2f, 0.9f, 0.006f, 0.3f, 0.6f, 0.08f, ls: 3f),
                Op(1f, 0.4f, 0.004f, 0.5f, 0.9f, 0.09f, detune: 9f),
            },
        };

        /// An arcade bleep: 1:2 FM has only odd harmonics, so it is square-ish, hollow, chirpy.
        public static readonly FmPatch Bleep = new FmPatch
        {
            Name = "Bleep", Algorithm = 4, Feedback = 0f, Gain = 0.6f,
            VibratoCents = 14f, VibratoHz = 7f, VibratoDelay = 0.12f,
            Ops = new[]
            {
                Op(2f, 1.35f, 0.002f, 0.25f, 0.85f, 0.05f, ls: 2f),
                Op(1f, 0.6f, 0.002f, 0.3f, 0.92f, 0.05f),
                Op(2f, 0.9f, 0.002f, 0.1f, 0.4f, 0.05f),
                Op(1f, 0.3f, 0.002f, 0.3f, 0.9f, 0.05f, detune: 12f),
            },
        };

        /// The SF2-era slap bass: a 1:1 pluck whose brightness snaps shut, and a 3:1 pop on
        /// the attack.
        public static readonly FmPatch SlapBass = new FmPatch
        {
            Name = "SlapBass", Algorithm = 4, Feedback = 0.45f, Gain = 0.8f, MinLength = 0.06f,
            Ops = new[]
            {
                Op(1f, 3.4f, 0.001f, 0.13f, 0.22f, 0.05f, vel: 0.8f),
                Op(1f, 0.85f, 0.001f, 0.7f, 0.55f, 0.06f, d2: 5f),
                Op(3f, 2.2f, 0.001f, 0.035f, 0f, 0.03f, vel: 0.9f),
                Op(1f, 0.32f, 0.001f, 0.25f, 0.25f, 0.05f),
            },
        };

        /// A fat synth bass: a feedback saw over a sub an octave down.
        public static readonly FmPatch SynthBass = new FmPatch
        {
            Name = "SynthBass", Algorithm = 4, Feedback = 0.95f, Gain = 0.7f, MinLength = 0.06f,
            Ops = new[]
            {
                Op(1f, 1.9f, 0.001f, 0.22f, 0.35f, 0.05f, vel: 0.7f),
                Op(1f, 0.7f, 0.002f, 0.8f, 0.75f, 0.06f),
                Op(0.5f, 0.5f, 0.002f, 0.3f, 0.5f, 0.05f),
                Op(0.5f, 0.55f, 0.002f, 0.8f, 0.8f, 0.06f),
            },
        };

        /// The DX tine piano: a 14:1 tine that dies fast over a 1:1 body.
        public static readonly FmPatch EPiano = new FmPatch
        {
            Name = "EPiano", Algorithm = 4, Gain = 0.75f, Tremolo = 0.12f, TremoloHz = 4.5f,
            Ops = new[]
            {
                Op(14f, 1.1f, 0.001f, 0.22f, 0f, 0.1f, vel: 0.8f, ls: 4f),
                Op(1f, 0.32f, 0.001f, 0.6f, 0f, 0.15f, ks: 0.3f),
                Op(1f, 1.05f, 0.001f, 1.3f, 0.18f, 0.25f, vel: 0.7f, ks: 0.3f),
                Op(1f, 0.78f, 0.002f, 2.2f, 0.25f, 0.3f, ks: 0.4f),
            },
        };

        /// A bell: inharmonic modulators (3.5 and 1.41) and a long ring.
        public static readonly FmPatch Bell = new FmPatch
        {
            Name = "Bell", Algorithm = 4, Gain = 0.6f,
            Ops = new[]
            {
                Op(3.5f, 2.4f, 0.001f, 1.4f, 0f, 1.0f, ls: 3f),
                Op(1f, 0.6f, 0.001f, 2.8f, 0f, 1.4f, ks: 0.3f),
                Op(1.41f, 1.3f, 0.001f, 0.8f, 0f, 0.8f),
                Op(1f, 0.45f, 0.001f, 2.0f, 0f, 1.2f, detune: 3f, ks: 0.3f),
            },
        };

        /// A glockenspiel: higher, shorter, brighter than the bell.
        public static readonly FmPatch Glock = new FmPatch
        {
            Name = "Glock", Algorithm = 4, Gain = 0.55f,
            Ops = new[]
            {
                Op(5.19f, 1.6f, 0.001f, 0.35f, 0f, 0.4f, ls: 3f),
                Op(1f, 0.6f, 0.001f, 1.2f, 0f, 0.6f, ks: 0.4f),
                Op(3f, 0.8f, 0.001f, 0.25f, 0f, 0.3f),
                Op(4f, 0.12f, 0.001f, 0.4f, 0f, 0.4f),
            },
        };

        /// Strings: two feedback-saw pairs, detuned, a slow bow.
        public static readonly FmPatch Strings = new FmPatch
        {
            Name = "Strings", Algorithm = 4, Feedback = 0.85f, Gain = 0.5f,
            VibratoCents = 9f, VibratoHz = 5.2f, VibratoDelay = 0.3f,
            Ops = new[]
            {
                Op(1f, 1.15f, 0.22f, 0.6f, 0.85f, 0.35f, ls: 3f),
                Op(1f, 0.5f, 0.2f, 0.6f, 0.95f, 0.4f, detune: -7f),
                Op(1f, 1.1f, 0.26f, 0.6f, 0.85f, 0.35f, ls: 3f),
                Op(1f, 0.5f, 0.24f, 0.6f, 0.95f, 0.4f, detune: 8f),
            },
        };

        /// The orchestra hit: everything bright at once and gone in a third of a second. Play
        /// it as a chord, on the crunch bus, and it is the sample every 1991 game had.
        public static readonly FmPatch OrchHit = new FmPatch
        {
            Name = "OrchHit", Algorithm = 4, Feedback = 0.9f, Gain = 0.55f, PitchStart = 0.5f, PitchTime = 0.04f,
            MinLength = 0.12f,
            Ops = new[]
            {
                Op(1f, 3.6f, 0.001f, 0.12f, 0.1f, 0.08f, ls: 1f),
                Op(1f, 0.7f, 0.002f, 0.32f, 0f, 0.1f),
                Op(2f, 2.6f, 0.001f, 0.08f, 0f, 0.06f),
                Op(0.5f, 0.55f, 0.002f, 0.3f, 0f, 0.1f),
            },
        };

        /// An "aah" pad: one soft modulator under three carriers (1, 2, 3), slow and wavering.
        public static readonly FmPatch Choir = new FmPatch
        {
            Name = "Choir", Algorithm = 5, Gain = 0.6f,
            VibratoCents = 14f, VibratoHz = 5f, VibratoDelay = 0.25f,
            Ops = new[]
            {
                Op(1f, 0.55f, 0.35f, 0.6f, 0.9f, 0.4f),
                Op(1f, 0.55f, 0.3f, 0.6f, 0.95f, 0.45f, detune: -5f),
                Op(2f, 0.22f, 0.32f, 0.6f, 0.9f, 0.45f, detune: 6f),
                Op(3f, 0.1f, 0.36f, 0.6f, 0.85f, 0.45f),
            },
        };

        /// A drawbar organ (16', 8', 4', 2 2/3'), with the speaker's tremolo.
        public static readonly FmPatch Organ = new FmPatch
        {
            Name = "Organ", Algorithm = 7, Gain = 0.45f, Tremolo = 0.1f, TremoloHz = 6.2f,
            Ops = new[]
            {
                Op(0.5f, 0.55f, 0.004f, 0.5f, 1f, 0.05f),
                Op(1f, 0.65f, 0.004f, 0.5f, 1f, 0.05f),
                Op(2f, 0.4f, 0.004f, 0.5f, 1f, 0.05f),
                Op(3f, 0.28f, 0.003f, 0.25f, 0.4f, 0.04f),
            },
        };

        /// A church organ: principal ranks, a breath of attack, a long stone release.
        public static readonly FmPatch PipeOrgan = new FmPatch
        {
            Name = "PipeOrgan", Algorithm = 7, Gain = 0.45f,
            Ops = new[]
            {
                Op(0.5f, 0.5f, 0.05f, 0.5f, 1f, 0.35f),
                Op(1f, 0.6f, 0.04f, 0.5f, 1f, 0.35f, detune: 2f),
                Op(2f, 0.38f, 0.04f, 0.5f, 1f, 0.3f, detune: -2f),
                Op(4f, 0.2f, 0.03f, 0.5f, 1f, 0.25f),
            },
        };

        /// A harpsichord: a 3:1 pluck that dies, an octave pair for the jack's buzz.
        public static readonly FmPatch Harpsichord = new FmPatch
        {
            Name = "Harpsichord", Algorithm = 4, Gain = 0.62f,
            Ops = new[]
            {
                Op(3f, 2.1f, 0.001f, 0.35f, 0f, 0.08f, ks: 0.4f, ls: 2f),
                Op(1f, 0.6f, 0.001f, 1.4f, 0f, 0.1f, ks: 0.4f),
                Op(7f, 0.9f, 0.001f, 0.12f, 0f, 0.05f),
                Op(2f, 0.28f, 0.001f, 0.7f, 0f, 0.08f, ks: 0.4f),
            },
        };

        /// A clavinet: short, nasal, funky.
        public static readonly FmPatch Clav = new FmPatch
        {
            Name = "Clav", Algorithm = 4, Feedback = 0.4f, Gain = 0.6f, MinLength = 0.05f,
            Ops = new[]
            {
                Op(3f, 2.4f, 0.001f, 0.18f, 0.25f, 0.03f, vel: 0.8f),
                Op(1f, 0.6f, 0.001f, 0.35f, 0.4f, 0.03f),
                Op(1f, 1.6f, 0.001f, 0.1f, 0.2f, 0.03f),
                Op(2f, 0.3f, 0.001f, 0.3f, 0.3f, 0.03f),
            },
        };

        /// A flute: a nearly pure sine with a breath of noise and a wide, quick vibrato.
        public static readonly FmPatch Flute = new FmPatch
        {
            Name = "Flute", Algorithm = 6, Gain = 0.7f,
            VibratoCents = 18f, VibratoHz = 5.8f, VibratoDelay = 0.15f, PitchStart = -0.3f, PitchTime = 0.03f,
            Ops = new[]
            {
                Op(1f, 0.45f, 0.06f, 0.4f, 0.7f, 0.08f),
                Op(1f, 0.65f, 0.04f, 0.4f, 0.92f, 0.09f),
                new FmOp { Noise = true, Level = 0.03f, Attack = 0.02f, Decay = 0.1f, Sustain = 0.4f, Release = 0.05f },
                Op(2f, 0.07f, 0.05f, 0.4f, 0.8f, 0.08f),
            },
        };

        /// A plucked lute / guitar in FM: for when Karplus-Strong is too soft.
        public static readonly FmPatch Lute = new FmPatch
        {
            Name = "Lute", Algorithm = 4, Gain = 0.65f,
            Ops = new[]
            {
                Op(1f, 1.8f, 0.001f, 0.3f, 0f, 0.08f, ks: 0.3f, ls: 2f),
                Op(1f, 0.6f, 0.001f, 0.9f, 0f, 0.12f, ks: 0.3f),
                Op(4f, 0.6f, 0.001f, 0.08f, 0f, 0.05f),
                Op(1f, 0.25f, 0.001f, 0.5f, 0f, 0.1f, detune: 5f),
            },
        };

        /// A pizzicato string.
        public static readonly FmPatch Pizz = new FmPatch
        {
            Name = "Pizz", Algorithm = 4, Gain = 0.7f, MinLength = 0.05f,
            Ops = new[]
            {
                Op(1f, 1.2f, 0.001f, 0.08f, 0f, 0.05f),
                Op(1f, 0.7f, 0.001f, 0.35f, 0f, 0.08f, ks: 0.3f),
                Op(2f, 0.5f, 0.001f, 0.05f, 0f, 0.04f),
                Op(1f, 0.2f, 0.001f, 0.3f, 0f, 0.08f),
            },
        };

        /// A marimba: 1:4 struck bar, gone quickly.
        public static readonly FmPatch Marimba = new FmPatch
        {
            Name = "Marimba", Algorithm = 4, Gain = 0.75f,
            Ops = new[]
            {
                Op(4f, 1.0f, 0.001f, 0.06f, 0f, 0.05f),
                Op(1f, 0.7f, 0.001f, 0.6f, 0f, 0.15f, ks: 0.3f),
                Op(10f, 0.3f, 0.001f, 0.02f, 0f, 0.02f),
                Op(1f, 0.2f, 0.001f, 0.4f, 0f, 0.15f),
            },
        };

        /// Timpani: an inharmonic membrane (1:1.5), the pitch settling from sharp.
        public static readonly FmPatch Timpani = new FmPatch
        {
            Name = "Timpani", Algorithm = 4, Gain = 0.9f, PitchStart = 1.5f, PitchTime = 0.05f, MinLength = 0.3f,
            Ops = new[]
            {
                Op(1.5f, 1.0f, 0.001f, 0.3f, 0f, 0.6f),
                Op(1f, 0.85f, 0.002f, 1.4f, 0f, 1.0f),
                new FmOp { Noise = true, Level = 0.6f, Attack = 0.001f, Decay = 0.05f, Sustain = 0f, Release = 0.05f },
                Op(1f, 0.15f, 0.001f, 0.08f, 0f, 0.05f),
            },
        };

        /// Every patch above by name (what Track instrument strings like "fm:Brass" look up).
        public static readonly Dictionary<string, FmPatch> All = new Dictionary<string, FmPatch>
        {
            ["Brass"] = Brass, ["BrassStab"] = BrassStab, ["Horn"] = Horn, ["SynthLead"] = SynthLead, ["Bleep"] = Bleep,
            ["SlapBass"] = SlapBass, ["SynthBass"] = SynthBass, ["EPiano"] = EPiano, ["Bell"] = Bell, ["Glock"] = Glock,
            ["Strings"] = Strings, ["OrchHit"] = OrchHit, ["Choir"] = Choir, ["Organ"] = Organ, ["PipeOrgan"] = PipeOrgan,
            ["Harpsichord"] = Harpsichord, ["Clav"] = Clav, ["Flute"] = Flute, ["Lute"] = Lute, ["Pizz"] = Pizz,
            ["Marimba"] = Marimba, ["Timpani"] = Timpani,
        };
    }
}

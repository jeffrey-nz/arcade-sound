// The mix a piece is rendered into: stereo, with sends and buses, and loops that WRAP.
//
// From pickle-park's Band.Mix, made public and given a sample rate, a loop start and two
// more buses. With the defaults (24 kHz, loop start 0, no echo, no crunch) it is the same
// arithmetic as before, sample for sample.
//
// ── LOOPS WRAP ───────────────────────────────────────────────────────────────────────
//
// A note or a reverb tail ringing past the end of a loop continues at the loop's START,
// so the join is seamless by construction: there is no "end" to click at. With a loop
// start > 0 the buffer is an intro followed by the loop body, and what rings past the end
// wraps to the body's start, never into the intro. One file, `loop_offset` = the intro.
//
// ── BUSES ────────────────────────────────────────────────────────────────────────────
//
//   L/R       the main mix
//   Pad       pads, ducked under the kick (Duck) — the mix "breathes"
//   Crunch    run through the OKI ADPCM crunch (Oki.cs) before it joins the mix: drums
//             and orchestra hits played the way a CPS-1 played its samples
//   Send      mono send to the room (Reverb)
//   EchoSend  mono send to a tempo-synced ping-pong echo

using System;

namespace ArcadeSound
{
    public enum Bus { Main, Pad, Crunch }

    public sealed class Mix
    {
        public readonly int Rate;
        public float[] L, R, Send, PadL, PadR, Duck;
        public float[] EchoSend, CrunchL, CrunchR;
        public bool Loop;
        /// Where the loop body starts (samples). 0: the whole buffer loops.
        public int LoopStart;
        public float Beat, Swing;
        public Rng Rng;
        public int N => L.Length;

        public Mix(int n, bool loop, float beat, float swing, int seed, int rate = 24000, int loopStart = 0)
        {
            Rate = rate;
            L = new float[n]; R = new float[n]; Send = new float[n];
            PadL = new float[n]; PadR = new float[n]; Duck = new float[n];
            Loop = loop; LoopStart = Math.Max(0, Math.Min(loopStart, n - 1));
            Beat = beat; Swing = swing; Rng = new Rng(seed);
        }

        /// Seconds at eighth `e`, swung: an off-beat eighth is pushed late.
        public float Time(int e)
        {
            float t = (e / 2) * Beat;
            if (e % 2 == 1) t += Beat * (0.5f + 0.1667f * Swing);
            return t;
        }

        /// Seconds at sixteenth `s`, swung: an off-beat sixteenth is pushed late.
        public float Step(int s)
        {
            float q = Beat * 0.25f;
            float t = s * q;
            if (s % 2 == 1) t += q * 0.333f * Swing;
            return t;
        }

        /// Where sample `i` lands: wrapped into the loop body when looping, -1 when it is
        /// off the end of a one-shot.
        public int Idx(int i)
        {
            if (Loop)
            {
                if (i >= 0 && i < N) return i;
                if (LoopStart == 0) { i %= N; if (i < 0) i += N; return i; }
                if (i < 0) return -1;
                return LoopStart + (i - LoopStart) % (N - LoopStart);
            }
            return i < 0 || i >= N ? -1 : i;
        }

        /// Equal-power pan gains (-1 left .. 1 right), with the centre at unity.
        public static void PanGains(float pan, out float gl, out float gr)
        {
            float a = (MathF.Max(-1f, MathF.Min(1f, pan)) + 1f) * 0.25f * MathF.PI;
            gl = MathF.Cos(a) * 1.414f; gr = MathF.Sin(a) * 1.414f;
        }

        /// One sample into the mix: panned, with a share sent to the reverb. `pad` routes it
        /// to the bus the kick ducks.
        public void Add(int i, float v, float pan, float send, bool pad = false)
        {
            int k = Idx(i);
            if (k < 0) return;
            float a = (MathF.Max(-1f, MathF.Min(1f, pan)) + 1f) * 0.25f * MathF.PI;
            float gl = MathF.Cos(a) * 1.414f, gr = MathF.Sin(a) * 1.414f;
            if (pad) { PadL[k] += v * gl; PadR[k] += v * gr; }
            else { L[k] += v * gl; R[k] += v * gr; }
            Send[k] += v * send;
        }

        /// One sample onto a bus, with reverb and echo sends.
        public void Add(Bus bus, int i, float v, float pan, float send, float echo)
        {
            int k = Idx(i);
            if (k < 0) return;
            PanGains(pan, out float gl, out float gr);
            switch (bus)
            {
                case Bus.Pad: PadL[k] += v * gl; PadR[k] += v * gr; break;
                case Bus.Crunch:
                    if (CrunchL == null) { CrunchL = new float[N]; CrunchR = new float[N]; }
                    CrunchL[k] += v * gl; CrunchR[k] += v * gr; break;
                default: L[k] += v * gl; R[k] += v * gr; break;
            }
            Send[k] += v * send;
            if (echo > 0f)
            {
                if (EchoSend == null) EchoSend = new float[N];
                EchoSend[k] += v * echo;
            }
        }

        /// Mark the kick's duck envelope (the pads dip under it).
        public void MarkDuck(int i, float v)
        {
            int k = Idx(i);
            if (k >= 0) Duck[k] = MathF.Max(Duck[k], v);
        }

        /// A finished mono buffer dropped in at `at` seconds.
        public void Place(float[] mono, float at, float gain, float pan, float send, Bus bus = Bus.Main, float echo = 0f)
        {
            int start = (int)(at * Rate);
            for (int i = 0; i < mono.Length; i++) Add(bus, start + i, mono[i] * gain, pan, send, echo);
        }

        /// Run a stateful effect over the buffer as the listener hears it: the intro once,
        /// then the body as it sounds on its SECOND time round (with the end's state rung
        /// into its start). `step(i)` is called for each index in that order; the caller
        /// writes outputs by assignment, so the second pass's values are the ones kept.
        public static void Stream(int n, bool loop, int loopStart, Action<int> step)
        {
            for (int i = 0; i < n; i++) step(i);
            if (!loop) return;
            for (int i = loopStart; i < n; i++) step(i);
        }
    }
}

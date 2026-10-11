// A tiny deterministic generator, shared by every voice, kit piece and cue.
//
// System.Random's sequence is not specified across runtimes, and a render is only worth
// measuring if it is the same render every time. This is the xorshift32 the arcade games'
// sims use (pickle-park's Sim/Maths.cs Rng, homeward before it), copied bit for bit so that
// a game migrating onto this engine renders identical samples from the same seeds.

namespace ArcadeSound
{
    public sealed class Rng
    {
        private uint _s;

        public Rng(int seed)
        {
            _s = (uint)seed * 2654435761u + 0x9E3779B9u;
            if (_s == 0) _s = 1;
            Next(); Next();
        }

        public uint Next()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return _s;
        }

        /// 0 ≤ v < 1, 24 bits of it.
        public float Value => (Next() & 0xFFFFFF) / (float)0x1000000;
        /// -1 ≤ v < 1: white noise.
        public float Bipolar => Value * 2f - 1f;
        public float Range(float lo, float hi) => lo + (hi - lo) * Value;
        public int Range(int lo, int hiExclusive) => lo + (int)(Value * (hiExclusive - lo));
    }
}

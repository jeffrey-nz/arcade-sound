// THE UNITY SHIM: the five pieces of UnityEngine that the Unity-ported profiles touch
// (Profiles/MooMash, Profiles/Windfall), and nothing else. Those profiles are the Unity games'
// own synth sources (each game's Assets/.../Audio or Score at its tag unity-final), moved here
// with their arithmetic unchanged, and they compile against this instead of UnityEngine. It
// was Moo Mash's tools/sound/UnityEngine.cs, which Windfall's copied unchanged, so it is one
// file for both. The engine's own code does NOT use it; it is plain System.Math/MathF.
//
// ── THE SEMANTICS ARE UNITY'S, NOT .NET'S, WHERE THEY DIFFER ─────────────────────────────
//
// The synth is a long chain of float arithmetic and two renders of one score must be the
// same samples, so each member below is what UnityEngine.Mathf does (its reference source),
// not the nearest System.Math call:
//
//   Round / RoundToInt   banker's rounding (Math.Round's default), as Unity's do — 2.5 is 2.
//                        MathF.Round would agree; a hand-written floor(x + 0.5) would not,
//                        and SynthVoices rounds every note's start sample through here.
//   Lerp                 clamps t to 0..1 (Mathf.LerpUnclamped is the other one).
//   Max / Min            the ternaries Unity uses, so a NaN propagates the way it did there.
//   Sin, Pow, Exp, ...   computed in double and cast to float, as Mathf does.
//
// JsonUtility is System.Text.Json with public FIELDS included: SongPiece is a plain class of
// public fields, which is all JsonUtility ever read. Resources.Load reads <Root>/songs.json,
// and the game sets Root to wherever it keeps its bundle (the Unity games kept it at
// Resources/Music/songs.json). The game's data stays in the game.

namespace ArcadeSound.Profiles.Unity
{
    using System;
    using System.IO;
    using System.Text.Json;

    public static class Mathf
    {
        public const float PI = (float)Math.PI;

        public static float Sin(float f) => (float)Math.Sin(f);
        public static float Cos(float f) => (float)Math.Cos(f);
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Pow(float f, float p) => (float)Math.Pow(f, p);
        public static float Exp(float power) => (float)Math.Exp(power);
        public static float Log10(float f) => (float)Math.Log10(f);
        public static float Abs(float f) => Math.Abs(f);
        public static int Abs(int value) => Math.Abs(value);
        public static float Floor(float f) => (float)Math.Floor(f);
        public static float Ceil(float f) => (float)Math.Ceiling(f);
        public static float Round(float f) => (float)Math.Round(f);
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int RoundToInt(float f) => (int)Math.Round(f);

        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;

        public static float Clamp(float value, float min, float max)
        {
            if (value < min) value = min;
            else if (value > max) value = max;
            return value;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) value = min;
            else if (value > max) value = max;
            return value;
        }

        public static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }
    }

    public static class Debug
    {
        /// Set by a check that feeds the parser malformed input on purpose.
        public static bool Quiet;

        public static void Log(object message) { if (!Quiet) Console.WriteLine(message); }
        public static void LogWarning(object message) { if (!Quiet) Console.Error.WriteLine("warning: " + message); }
        public static void LogError(object message) { if (!Quiet) Console.Error.WriteLine("error: " + message); }
    }

    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            IncludeFields = true,
        };

        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Options);
    }

    public class TextAsset
    {
        public string text;
    }

    public static class Resources
    {
        /// Where the bundle is. The game's Program sets it (its tools/sound/, where songs.json
        /// is); a test may point it elsewhere before SongLibrary first loads.
        public static string Root = ".";

        /// "Music/songs" → <Root>/songs.json. Only the bundle is ever asked for.
        public static T Load<T>(string path) where T : TextAsset, new()
        {
            string file = Path.Combine(Root, Path.GetFileName(path) + ".json");
            if (!File.Exists(file)) return null;
            return new T { text = File.ReadAllText(file) };
        }
    }
}

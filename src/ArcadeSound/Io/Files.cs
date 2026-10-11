// Files: WAV in and out, Ogg Vorbis through ffmpeg, and a writer for a set of renders.
//
// What the four games' tools learned, in one place:
//   - find an ffmpeg that HAS libvorbis: Homebrew's plain `ffmpeg` does not (it carries
//     only the experimental native encoder); `ffmpeg-full` does. $FFMPEG wins.
//   - encode with -fflags +bitexact -flags:a +bitexact, so re-rendering the same PCM gives
//     the same bytes and git does not churn (Moo Mash, Peg Drop, Homeward; pickle-park
//     lacked it);
//   - $SOUND_VORBIS_Q overrides the quality;
//   - measure the shipped file's length from its last Ogg page (Analysis.OggFrames), not
//     from ffmpeg's demuxer.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ArcadeSound
{
    public static class Wav
    {
        public static void Write16(string path, float[] b, int rate, int channels)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using var w = new BinaryWriter(File.Create(path));
            int n = b.Length;
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(rate); w.Write(rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            foreach (float v in b) w.Write((short)Math.Clamp((int)MathF.Round(v * 32767f), -32768, 32767));
        }

        public static void WriteMono16(string path, float[] b, int rate) => Write16(path, b, rate, 1);

        /// A 16-bit PCM WAV (what `say` writes): interleaved samples, rate, channels.
        public static (float[] pcm, int rate, int channels) Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            int pos = 12, rate = 0, ch = 1, bits = 16;
            while (pos + 8 <= bytes.Length)
            {
                string id = Encoding.ASCII.GetString(bytes, pos, 4);
                int size = BitConverter.ToInt32(bytes, pos + 4);
                if (id == "fmt ")
                {
                    ch = BitConverter.ToInt16(bytes, pos + 10);
                    rate = BitConverter.ToInt32(bytes, pos + 12);
                    bits = BitConverter.ToInt16(bytes, pos + 22);
                }
                else if (id == "data")
                {
                    if (bits != 16) throw new InvalidDataException($"{path}: {bits}-bit WAV, want 16");
                    int n = Math.Min(size, bytes.Length - pos - 8) / 2;
                    var f = new float[n];
                    for (int i = 0; i < n; i++) f[i] = BitConverter.ToInt16(bytes, pos + 8 + i * 2) / 32768f;
                    return (f, rate, ch);
                }
                pos += 8 + size + (size & 1);
            }
            throw new InvalidDataException($"{path}: no data chunk");
        }
    }

    public static class Ffmpeg
    {
        public static string Quality => Environment.GetEnvironmentVariable("SOUND_VORBIS_Q") is string q && q.Length > 0 ? q : null;

        /// An ffmpeg that has libvorbis: $FFMPEG, the PATH, then Homebrew's ffmpeg-full and the
        /// usual places.
        public static string Find()
        {
            var cands = new List<string>();
            var env = Environment.GetEnvironmentVariable("FFMPEG");
            if (!string.IsNullOrEmpty(env)) cands.Add(env);
            cands.Add("ffmpeg");
            cands.Add("/opt/homebrew/opt/ffmpeg-full/bin/ffmpeg");
            cands.Add("/usr/local/opt/ffmpeg-full/bin/ffmpeg");
            cands.Add("/opt/homebrew/bin/ffmpeg");
            cands.Add("/usr/local/bin/ffmpeg");
            cands.Add("/usr/bin/ffmpeg");
            cands.Add(@"C:\ffmpeg\bin\ffmpeg.exe");
            foreach (var c in cands)
            {
                try
                {
                    var (code, stdout, _) = RunText(c, "-hide_banner -encoders");
                    if (code == 0 && stdout.Contains("libvorbis")) return c;
                }
                catch (Exception) { }
            }
            return null;
        }

        private static (int, string, string) RunText(string exe, string args)
        {
            var psi = new ProcessStartInfo(exe, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            var err = p.StandardError.ReadToEndAsync();
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, o, err.Result);
        }

        /// Float PCM (interleaved, `channels`) to Ogg Vorbis at `quality` (libvorbis -q).
        /// Returns an error message, or null.
        public static string EncodeVorbis(string exe, float[] pcm, int rate, int channels, string quality, string outPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            quality = Quality ?? quality;
            var psi = new ProcessStartInfo(exe,
                $"-hide_banner -loglevel error -y -f f32le -ar {rate} -ac {channels} -i pipe:0 -c:a libvorbis -q:a {quality} " +
                $"-map_metadata -1 -fflags +bitexact -flags:a +bitexact \"{outPath}\"")
            { RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            var err = p.StandardError.ReadToEndAsync();
            var outp = p.StandardOutput.ReadToEndAsync();
            var bytes = new byte[pcm.Length * 4];
            Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
            using (var stdin = p.StandardInput.BaseStream) stdin.Write(bytes, 0, bytes.Length);
            p.WaitForExit();
            return p.ExitCode == 0 ? null : err.Result.Trim();
        }

        /// Decode any file to interleaved float PCM at `rate` with `channels`, as a player hears it.
        public static float[] Decode(string exe, string path, int rate, int channels)
        {
            var psi = new ProcessStartInfo(exe, $"-hide_banner -loglevel error -i \"{path}\" -f f32le -ac {channels} -ar {rate} pipe:1")
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            var err = p.StandardError.ReadToEndAsync();
            using var ms = new MemoryStream();
            p.StandardOutput.BaseStream.CopyTo(ms);
            p.WaitForExit();
            if (p.ExitCode != 0) return null;
            var bytes = ms.ToArray();
            var f = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, f, 0, f.Length * 4);
            return f;
        }
    }

    /// One file a game ships: rendered PCM and where it goes.
    public sealed class Asset
    {
        public string Path;          // relative to the output directory, with its extension
        public float[] Pcm;          // interleaved
        public int Rate, Channels;
        public string Quality = "3";  // libvorbis -q for .ogg
        public long Bytes;           // filled in when written
    }

    public static class Export
    {
        /// Write every asset (.ogg through ffmpeg, .wav directly), in parallel. Returns the
        /// errors (empty on success).
        public static List<string> Write(string dir, IEnumerable<Asset> assets, string ffmpeg)
        {
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
            System.Threading.Tasks.Parallel.ForEach(assets, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, a =>
            {
                string path = System.IO.Path.Combine(dir, a.Path);
                if (a.Path.EndsWith(".wav")) Wav.Write16(path, a.Pcm, a.Rate, a.Channels);
                else
                {
                    string err = ffmpeg == null ? "no ffmpeg with libvorbis" : Ffmpeg.EncodeVorbis(ffmpeg, a.Pcm, a.Rate, a.Channels, a.Quality, path);
                    if (err != null) { errors.Add($"{a.Path}: {err}"); return; }
                }
                a.Bytes = new FileInfo(path).Length;
            });
            return new List<string>(errors);
        }

        /// Delete files under `dir/sub` that no asset names (and their Godot .import), so a
        /// build never ships a sound nothing asks for.
        public static int RemoveStale(string dir, IEnumerable<Asset> assets, params string[] subdirs)
        {
            var keep = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in assets) keep.Add(a.Path.Replace('\\', '/'));
            int n = 0;
            foreach (var sub in subdirs)
            {
                string d = System.IO.Path.Combine(dir, sub);
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d))
                {
                    string name = System.IO.Path.GetFileName(f);
                    string baseName = name.EndsWith(".import") ? name.Substring(0, name.Length - 7) : name;
                    if (!keep.Contains($"{sub}/{baseName}")) { File.Delete(f); n++; }
                }
            }
            return n;
        }
    }
}

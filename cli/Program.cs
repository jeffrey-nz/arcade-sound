// arcade-sound: the engine's own command line. See README.md.
//
//   arcade-sound patches [dir]          a phrase on every FM patch, band voice, pluck and
//                                       whistle, and every CPS-1 drum, as WAVs in dir
//                                       (default Logs/arcade-sound), with a level table
//   arcade-sound say [options] TEXT OUT say TEXT through a voice chain into OUT (.wav/.ogg)
//       --announcer                     the announcer preset (default)
//       --fighter VOICE PITCH           a fighter preset on a `say` voice, pitched
//       --raw                           no chain: what `say` said
//   arcade-sound measure FILE...        length, peak, RMS, LUFS and Ogg frames of each file
//   arcade-sound --help                 this, and nothing else
//
// Nothing here runs unless a command is named: `--help` prints and exits.

using System;
using System.Collections.Generic;
using System.IO;
using ArcadeSound;

static class Program
{
    static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] == "--help" || args[0] == "-h" || args[0] == "help")
        {
            Console.WriteLine(Usage);
            return args.Length == 0 ? 2 : 0;
        }
        switch (args[0])
        {
            case "patches": return Patches(args.Length > 1 ? args[1] : Path.Combine("Logs", "arcade-sound"));
            case "say": return Say(args);
            case "measure": return Measure(args);
            default:
                Console.Error.WriteLine($"arcade-sound: unknown command '{args[0]}'\n\n{Usage}");
                return 2;
        }
    }

    const string Usage = @"arcade-sound patches [dir]          render every patch and drum to WAVs (default Logs/arcade-sound)
arcade-sound say [--announcer | --fighter VOICE PITCH | --raw] TEXT OUT.wav|.ogg
arcade-sound measure FILE...        length, peak, RMS, LUFS, Ogg frames";

    const int Rate = 32000;

    static int Patches(string dir)
    {
        Directory.CreateDirectory(dir);
        int[] phrase = { 60, 64, 67, 72, 67, 64, 60 };
        Console.WriteLine($"  {"patch",-16} {"peak",6} {"rms dB",7} {"LUFS",6}");
        void Out(string name, float[] mono)
        {
            Wav.WriteMono16(Path.Combine(dir, name + ".wav"), mono, Rate);
            Console.WriteLine($"  {name,-16} {Analysis.Peak(mono),6:0.00} {Analysis.RmsDb(mono),7:0.0} {Analysis.Lufs(mono, 1, Rate),6:0.0}");
        }
        float[] Phrase(Action<Mix, float, int> note)
        {
            var m = new Mix((int)(Rate * 3.2f), false, 0.4f, 0f, 1, Rate);
            for (int i = 0; i < phrase.Length; i++) note(m, i * 0.36f, phrase[i]);
            var st = Master.Finish(m, new MasterOptions { ReverbWet = 0.1f, TargetLufs = float.NaN, PeakLevel = 0.9f, Drive = 0f });
            var raw = new float[m.N];
            for (int i = 0; i < m.N; i++) raw[i] = m.L[i];
            return raw;
        }
        foreach (var kv in FmPatches.All)
            Out("fm_" + kv.Key, Phrase((m, at, n) => Fm.Note(m, kv.Value, at, 0.3f, n - (kv.Key.Contains("Bass") ? 24 : 0), 0.8f, 1f, 0f, 0f)));
        foreach (Voice v in Enum.GetValues(typeof(Voice)))
            if (v != Voice.None) Out("band_" + v, Phrase((m, at, n) => Band.Note(m, v, at, 0.3f, n, 0.2f, 0f, 0f)));
        Out("pluck", Phrase((m, at, n) => Physical.Pluck(m, at, n, 0.3f, 0.5f, 0f, 0f, seed: n)));
        Out("whistle", Phrase((m, at, n) => Physical.Whistle(m, new List<Hit> { new Hit(at, 0.3f, n + 12, 0.8f) }, 0.5f, 0f, 0f)));
        foreach (var (name, make) in new (string, Func<int, float[]>)[]
                 { ("cps_kick", CpsDrums.Kick), ("cps_snare", CpsDrums.Snare), ("cps_hat", CpsDrums.Hat), ("cps_openhat", CpsDrums.OpenHat),
                   ("cps_crash", CpsDrums.Crash), ("cps_clap", CpsDrums.Clap), ("cps_tom", r => CpsDrums.Tom(r, 147f)),
                   ("cps_timpani", r => CpsDrums.Timpani(r, 43)), ("cps_orchhit", r => CpsDrums.OrchHit(r, new[] { 62, 65, 69 })) })
            Out(name, CpsDrums.Get(make, Rate, name));
        Console.WriteLine($"\n  wrote {dir}/");
        return 0;
    }

    static int Say(string[] args)
    {
        var chain = VoiceChain.Announcer;
        bool raw = false;
        int i = 1;
        for (; i < args.Length && args[i].StartsWith("--"); i++)
        {
            if (args[i] == "--announcer") chain = VoiceChain.Announcer;
            else if (args[i] == "--raw") raw = true;
            else if (args[i] == "--fighter" && i + 2 < args.Length) { chain = VoiceChain.Fighter(args[i + 1], float.Parse(args[i + 2])); i += 2; }
            else { Console.Error.WriteLine($"say: unknown option {args[i]}"); return 2; }
        }
        if (args.Length - i < 2) { Console.Error.WriteLine("say: TEXT OUT"); return 2; }
        string text = args[i], outPath = args[i + 1];
        var pcm = raw ? Speech.Say(text, chain.SayVoice, chain.Words, chain.Rate) : Speech.Render(text, chain);
        if (outPath.EndsWith(".ogg"))
        {
            var ff = Ffmpeg.Find();
            if (ff == null) { Console.Error.WriteLine("say: no ffmpeg with libvorbis (set FFMPEG)"); return 1; }
            var err = Ffmpeg.EncodeVorbis(ff, pcm, chain.Rate, 1, "4", outPath);
            if (err != null) { Console.Error.WriteLine(err); return 1; }
        }
        else Wav.WriteMono16(outPath, pcm, chain.Rate);
        Console.WriteLine($"  {outPath}: {pcm.Length / (float)chain.Rate:0.00} s");
        return 0;
    }

    static int Measure(string[] args)
    {
        var ff = Ffmpeg.Find();
        if (ff == null) { Console.Error.WriteLine("measure: no ffmpeg with libvorbis (set FFMPEG)"); return 1; }
        Console.WriteLine($"  {"file",-40} {"secs",7} {"peak",6} {"rms dB",7} {"LUFS",6} {"ogg frames",10}");
        for (int i = 1; i < args.Length; i++)
        {
            var st = Ffmpeg.Decode(ff, args[i], 44100, 2);
            if (st == null) { Console.WriteLine($"  {args[i],-40} does not decode"); continue; }
            Console.WriteLine($"  {Path.GetFileName(args[i]),-40} {st.Length / 2 / 44100f,7:0.00} {Analysis.Peak(st),6:0.00} {Analysis.RmsDb(st),7:0.0} " +
                              $"{Analysis.Lufs(st, 2, 44100),6:0.0} {(args[i].EndsWith(".ogg") ? Analysis.OggFrames(args[i]).ToString() : "-"),10}");
        }
        return 0;
    }
}

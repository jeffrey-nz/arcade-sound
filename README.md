# arcade-sound

The offline sound engine of the arcade games. Plain C# (.NET 8), with no Godot or Unity in
it. A game's `tools/sound` references this library, describes its songs, cues and voice
lines as data, and renders them to Ogg files before shipping. The engine is deterministic:
the same data renders the same samples, so a game can gate its shipped audio against its
score.

It started as pickle-park's `tools/sound`, the most advanced of four copies of one tool
that had drifted apart across the games. It has since absorbed what the other three did
better, and it gained the CPS-1 sound for SCRAP!. The four games and what each would keep
or change on migrating are in [docs/ENGINE.md](docs/ENGINE.md#migrating-the-four-forks).

## What's in it

| area | files | what |
|---|---|---|
| core | `Core/Dsp.cs`, `Core/Rng.cs` | PolyBLEP saw and pulse, a Simper state-variable filter, RBJ biquads; the arcade's xorshift32 Rng, bit for bit |
| mix | `Mix/Mix.cs`, `Mix/Master.cs` | a stereo mix with pad, crunch, reverb and echo buses, and loops that **wrap** (with an optional intro before the loop body); the master stage. `Master.Classic` is pickle-park's finish exactly. `Master.Finish` adds an echo, the OKI bus, a DAC low-pass and bit depth, LUFS or RMS levelling, and Homeward's limiter, which wraps around a loop |
| the band | `Band/*.cs`, `Score/Song.cs` | pickle-park's subtractive band, moved whole: about 20 voices, 6 bass voices, 12 drum styles, comp and bass styles, intro and transition, plus its Song notation (chords and a melody, played in a style) |
| FM | `Voices/Fm.cs`, `Voices/FmPatches.cs` | **YM2151-style four-operator FM**: 8 algorithms, feedback, per-operator ADSR with a second decay, key scaling, velocity, vibrato and tremolo, a pitch scoop, noise. 22 patches: brass, brass stab, horn, synth lead, bleep, slap bass, synth bass, e-piano, bell, glock, strings, orchestra hit, choir, organ, pipe organ, harpsichord, clav, flute, lute, pizz, marimba, timpani |
| physical | `Voices/Physical.cs` | Homeward's Karplus–Strong pluck (tuned exactly by an allpass) and legato whistle (portamento, re-tonguing, late vibrato) |
| drums | `Voices/DrumKit.cs` | drum kits as named lanes: `DrumKit.Cps` (sampled-style drums put through the OKI stage) and `DrumKit.Band` (pickle-park's) |
| tracks | `Score/Track.cs` | **songs written per part**: patterns, beat grids, sections, chord-relative bass and arpeggio notation, diatonic harmony doubling, 4/4 or 12/8, swing. Renders to one intro-plus-loop buffer |
| CPS-1 | `Fx/Oki.cs` | **the OKI MSM6295 sampler**: a real 4-bit ADPCM codec at ~7.6 kHz with a zero-order-hold output, on a one-shot or a loop-aware bus |
| speech | `Fx/Speech.cs` | macOS `say` and **an arcade voice chain**: resampled pitch, a falling bend, EQ, drive, slap echo, plate, then the OKI sampler; announcer and fighter presets; a cache so renders don't depend on the machine's `say` |
| SFX | `Fx/SfxKit.cs` | whoosh, thud, noise, sweep, metal ring, crackle; layer, concat, drive, room; a cue finish (trim, RMS level, ceiling, fades); seeded variants |
| checks | `Check/Analysis.cs` | peak, RMS, DC, **LUFS (BS.1770)**, loop seam step and level jump (against the music's own bar lines), gaps, lead and trail, width, correlation, SNR, pulse, brightness, an Ogg file's exact frames from its last page |
| files | `Io/Files.cs` | WAV in and out; ffmpeg found with libvorbis (Homebrew's `ffmpeg-full`) and run bitexact; parallel export; stale-file removal |
| profiles | `Profiles/*` | **a game's own synth, kept in its own arithmetic**: `MooMash` (Moo Mash's additive bank, ensembles and Bloom room) and `Windfall` (its older four-voice xylophone bank with a timbre per Master), both on `Profiles/Unity`, a shim with UnityEngine.Mathf's semantics; `Homeward` (Cowming Home's double-precision modal, plucked, whistle and reed band, its score language, Freeverb and limiter). See [docs/ENGINE.md](docs/ENGINE.md#profiles-a-games-own-synth-kept-in-its-own-arithmetic) |
| CLI | `cli/` | `arcade-sound patches` (every patch and drum to WAVs, with levels), `say`, `measure`, `--help` |

## How a game uses it

A game keeps only its data, in `tools/sound/`:

```
<game>/
  shared/sound/                  ← this repo, as a git submodule (or ../arcade-sound)
  tools/sound.sh                 ← runner: finds dotnet and ffmpeg-full, `dotnet run`
  tools/sound/sound.csproj       ← <ProjectReference> to shared/sound/src/ArcadeSound
  tools/sound/Songs.cs Cues.cs Voices.cs Index.cs Program.cs   ← the game's data and index
```

`sound.csproj` (SCRAP!'s, which falls back to a sibling checkout until the submodule
exists):

```xml
<PropertyGroup>
  <ArcadeSoundDir Condition="'$(ArcadeSoundDir)' == '' and Exists('$(MSBuildThisFileDirectory)../../shared/sound/src/ArcadeSound/ArcadeSound.csproj')">$(MSBuildThisFileDirectory)../../shared/sound</ArcadeSoundDir>
  <ArcadeSoundDir Condition="'$(ArcadeSoundDir)' == ''">$(MSBuildThisFileDirectory)../../../arcade-sound</ArcadeSoundDir>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="$(ArcadeSoundDir)/src/ArcadeSound/ArcadeSound.csproj" />
</ItemGroup>
```

Put an empty `.gdignore` in `tools/sound/`, and add `bin/` and `obj/` to `.gitignore`, so
Godot doesn't import the build output.

A song, a cue and a voice line, at their smallest:

```csharp
using ArcadeSound;

var t = new Track { Name = "Stage", Bpm = 150, Scale = Scales.DDorian, Kit = DrumKit.Cps };
t.Parts["lead"]  = new Part("fm:Brass", 5, echo: 0.2f);
t.Parts["bass"]  = new Part("fm:SlapBass", 2, gain: 0.8f);
t.Parts["drums"] = new Part("drums");
t.Patterns["mel"]  = "A4:2 D5:4 E5:2 F5:4 E5:2 D5:2 | C5:2 D5:10 . . . .";
t.Patterns["bass"] = "@0! @0' @12 @0' @0 @0' @12 @0' @0! @0' @12 @0' @10 @0' @12 @7";
t.Beats["beat"] = "k x . . . . . x . x . . . . . . . / s . . . . X . . . . . . . X . . . / h x x x x x x x x x x x x x x x x";
t.Sections.Add(new Section("A", 4, "Dm Dm Bb C") { ["lead"] = "mel", ["bass"] = "bass", ["drums"] = "beat" });
t.Body = "A";
RenderResult r = Tracker.Render(t, 32000);       // r.Stereo, r.LoopStart (frames), r.LoopStartSeconds

float[] hit = OkiSampler.Cps1.Crunch(SfxKit.Thud(32000, 0.3f, 180, 60, 12, 0.6f, seed: 1), 32000);
float[] shout = Speech.Render("Fight!", VoiceChain.Announcer, cacheDir: "Logs/audio/say");
Ffmpeg.EncodeVorbis(Ffmpeg.Find(), r.Stereo, 32000, 2, "3", "assets/audio/music/stage.ogg");
```

## Adding a voice

- **An FM instrument:** copy a patch in `FmPatches.cs` with `With` (for example
  `FmPatches.Brass.With(p => p.Feedback = 0.9f, "BrassBright")`), or write a new
  `FmPatch`. Pick the algorithm (4 is the two-pair brass/e-piano shape; 7 is additive
  organ), the operator ratios, levels (a modulator's level is its index in radians) and
  envelopes. Add it to `FmPatches.All` so tracks can name it `fm:<Name>`, or pass it to
  `Part.Patch`. Listen with `arcade-sound patches`, and keep its level within a few dB of
  the bank.
- **A band voice** (subtractive, pickle-park's): add a member at the END of `Voice`
  (append only; games index by it), a function in `Band/Voices.cs`, and a case in
  `Band.Note`.
- **A drum:** a lane is a delegate. Use `kit.Lanes["gong"] = (m, at, vel, c) => …` in a
  game, or add it to `DrumKit.Cps` here.
- **A speaking voice:** a `VoiceChain`. Start from `VoiceChain.Announcer` or
  `VoiceChain.Fighter("<say voice>", pitch)` and change it with `.With(c => …)`. `say -v '?'`
  lists the voices. Write shouts as words `say` can pronounce, because it spells anything
  else out letter by letter.

## Running

```sh
dotnet build src/ArcadeSound -c Release
dotnet run --project cli -c Release -- patches Logs/arcade-sound    # listen to every patch
dotnet run --project cli -c Release -- say --fighter Ralph -3 "Shush!" shush.wav
dotnet run --project cli -c Release -- measure some.ogg
```

On the Mac the SDK is at `~/.dotnet/dotnet`, and libvorbis is in
`/opt/homebrew/opt/ffmpeg-full/bin/ffmpeg` (`FFMPEG=` overrides). `SOUND_VORBIS_Q`
overrides every encode's quality.

## Licence

MIT: see [LICENSE](LICENSE).

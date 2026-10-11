# arcade-sound — the engine

How it works, the rules that keep it deterministic, the per-game synth profiles, which games
consume it, and how each game that still has its own fork would move onto it.

## The model

```
data (Track / Song / cue recipe / voice line)
   → voices write samples into a Mix (stereo + buses), wrapping at the loop
   → Master: duck pads under the kick, crunch bus (OKI), echo, room, low-pass, DC,
     drive, level (LUFS / RMS / peak), limiter, DAC bits, one-shot fade
   → interleaved float PCM → Ffmpeg.EncodeVorbis (bitexact) → the game's assets
```

### The Mix and loops that wrap

`Mix` holds L/R, a pad bus (ducked by the kick's `Duck` envelope), a crunch bus, a mono
reverb send and a mono echo send. `Mix.Add` pans equal-power, and centre is unity.

A looping mix has a `LoopStart`. Samples written past the end land at
`LoopStart + (i - LoopStart) % (N - LoopStart)`, onto the loop body's start and never into
the intro. With `LoopStart = 0` this is pickle-park's whole-buffer wrap, exactly.

Every stateful effect runs through `Mix.Stream(n, loop, loopStart, step)`. That calls `step`
for every index, then for the body's indices again. The caller writes its output by
assignment, so the body keeps its second-pass values: the state at the end of the body has
rung into its start, as it does when the game loops it. This generalises pickle-park's
"run the reverb twice, keep the second" to any effect and to an intro.

Result: **one file per piece**, the intro followed by exactly one loop body. The game sets
`loop = true` and `loop_offset = intro seconds`. The join has no click by construction,
and `Analysis.SeamStep` and `SeamJumpDb` verify it on the decoded file.

### Two ways to write music

- **`Song` + `Band.Play`** (pickle-park's): a melody in eighths over chord symbols, played
  by a style (bass style, comp style, drum style, a varied second pass, a breakdown). Fast
  to write; the arrangement is the band's.
- **`Track` + `Tracker.Render`** (new, for SCRAP!): every part written out. Patterns are
  token strings:
  - `C5:4`, `.` and `_` for notes, rests and holds;
  - `@n` (semitones from the chord root or slash bass), `^n` (the nth chord tone) and `*`
    (the whole chord), so one bass line or arpeggio follows any progression;
  - `+` stacks notes;
  - `!`, `'` and `,` set the dynamics.

  Beats are lane grids (`k x . . x`). Sections have bars, chords (`Dm*2`, `C/E`, `N.C.`),
  a transpose, and a line per part. `Part.Doubles`/`Degrees` harmonise a part diatonically.
  `StepsPerBar` 16 (4/4) or 12 (12/8). `Swing` delays the off-beat 16th. The render warns
  when a line doesn't fill its section or a pattern isn't a whole number of bars; games
  should fail on those warnings.

  An instrument is `fm:<Patch>` (or `Part.Patch`), `band:<Voice>`, `bass:<BassVoice>`,
  `pluck`, `whistle` or `drums`. `Tracker.Render(t, rate, only: {"lead"}, raw: true)` renders
  a stem at its true level, for balancing a mix by measurement.

### FM (`Voices/Fm.cs`)

YM2151-style: four sine operators, the 8 OPM algorithms, operator 0's feedback (averaging
the last two outputs, as the chip does), and per-operator settings:

- the ratio (MUL, including 0.5 and the DT2-style inharmonic ratios);
- detune in cents (DT1);
- level: a modulator's peak phase deviation in radians, a carrier's amplitude;
- the envelope: attack, decay, sustain level, a second decay in dB/s while held, release
  (60 dB);
- key scaling, level scaling per octave, velocity sensitivity;
- a noise source.

The patch adds vibrato with a delayed onset, tremolo, a pitch offset at note-on that
settles (the brass scoop, the drum drop), and a minimum length.

What is not modelled is the chip's log-sine table and quantised rates. That grit is the
master's DAC bits and the OKI stage.

Renders are cached per (patch, exact duration, pitch, velocity, rate). The cache is shared,
so `Fm.Render` hands out copies, and `Fm.Note` mixes from the cache read-only.

### The OKI sampler (`Fx/Oki.cs`)

The MSM6295 sound in three stages:

1. a pre-filter at 0.45 × the chip's rate, then sample at the chip's rate (7575 Hz by
   default), optionally rounded to 8-bit first;
2. 4-bit ADPCM, encoded and decoded exactly as the chip decodes: the 49-step Dialogic/OKI
   table, index shifts −1 −1 −1 −1 2 4 6 8, a 12-bit signal;
3. hold each value until the next (the zero-order hold's images are the fizz), then the
   board's output filter.

The input is normalised into the 12-bit range and restored afterwards, so it sounds the same
at any level. Presets: `Cps1`, `Cps1Voice`, `Clean11k`.

### Speech (`Fx/Speech.cs`)

`Speech.Say` runs `say -v <voice> -r <wpm> --data-format=LEI16@<rate>`, cached by a hash
of (voice, wpm, rate, text). `VoiceChain` then applies, in order:

1. trim;
2. resample pitch (the formants move too, which is what makes it big);
3. an optional varispeed bend (a falling KO scream);
4. high-pass, a presence peak, low-pass;
5. tanh drive;
6. a slap echo (two taps);
7. a Freeverb-shaped plate whose feedback is set for a 60 dB decay in the plate time;
8. the OKI sampler;
9. trim, normalise, fades.

## Profiles: a game's own synth, kept in its own arithmetic

Some games' music comes from a synth that is not this engine's band, FM or tracker: a voice
bank ported from the Unity game, with its own float (or double) arithmetic and its own seeds.
Merging that into the band would re-orchestrate every piece and move every sample. So it
comes here as a **profile**: the game's synth code, whole, in
`src/ArcadeSound/Profiles/<Game>/`, namespace `ArcadeSound.Profiles.<Game>`.

- **Only the namespace changes.** A profile's arithmetic is the fork's, line for line, and
  each one is verified bit-identical against the fork it came from before the fork is deleted
  (below). A profile does not call the engine's DSP, and the engine does not call it.
- **The game's songs and data stay in the game** (its `songs.json`, its bed rules, its index
  writer, its gates). The profile is the synth and the scheduler.
- **Usings go inside the namespace block.** In `namespace ArcadeSound.Profiles.X`, a type in
  `ArcadeSound` (`NoteEvent`, `Note`, `Mix`, ...) shadows a `using` at the top of the file
  without a warning; a `using` inside the block is looked up first.
- **The Unity shim** (`Profiles/Unity/UnityShim.cs`, namespace `ArcadeSound.Profiles.Unity`) is
  the little of UnityEngine the Unity-ported profiles touch: `Mathf` with **Unity's**
  semantics (double maths cast to float, banker's rounding, NaN-propagating `Min`/`Max`,
  clamped `Lerp`), `Debug` (with a `Quiet` switch for checks that feed bad input on purpose),
  `JsonUtility` (System.Text.Json with fields), `TextAsset`, and `Resources.Load`, which reads
  `<Resources.Root>/<name>.json`; the game sets `Root` to where it keeps its bundle. Swapping
  any of it for `MathF` moves the PCM.

| profile | game | what | rate | verified |
|---|---|---|---|---|
| `Homeward` | Cowming Home (homeward-godot) | **double precision**: `Dsp` (xorshift64 `Rng`, the 4096-point sine table, `Svf`, `Bus`, Freeverb `Reverb` with a 3 s pre-roll for loops, `Master`: wrapped look-ahead limiter, iterated RMS levelling, DC split, trims and fades), `Instruments` (modal `Strike`, Karplus–Strong `Pluck` with allpass tuning, legato `Whistle`, PolyBLEP `Reed`, shaker, kick), `Score` (sticky durations, ties, accents, slash chords, any metre, swing, ritardando; `Strum`, `Bass`, `Arp`, `Pad`, `Grid`, `Humanise`), `Renderer` (an `Arrangement` of parts to stereo: seeds 1000 + Number × 7919, +104729 per part, an LCG per hit; −18 dBFS RMS, 0.89 ceiling; one-shot trims −52/−48/−40), `Analysis` (the Unity gate's: level, gaps, seams, bar-line jump, YIN, spectrum). The tunes (`Tune`, `Music.Arrange`, every tune body) and the cues (`Cue`, `Sfx`, seeds `c × 1000003 + v × 7919 + 17`) stay in the game | 32,000 Hz (music stereo, cues mono) | bit-identical: all 78 files (15 tunes, 21 cues × 3 variants) hash the same, `render_hash` `a5324678…2a81` (2026-10-11, homeward-godot `89c8466`). Changed besides the namespace: `internal` types public (the tunes compile in the game's assembly), the renderer split out of `Music` as `Renderer`, and `Arrangement.Number` (an int) for `Arrangement.Tune` (the game's enum) in the seed |
| `Windfall` | Windfall (pegdrop-godot) | `SynthVoices` (the older four-voice, role-fused bank: Lead, Comp, Bass, Pluck as switch tables, xylophone partials, linear attack, and a `Timbre` per Master: Bright, Damp, Attack, Decay, Detune), `ScoreSynth` (four staves to four voices, √n chord split, a 1.2 s tail, peak pulled down to 0.89 only), `SongData` (Moo Mash's parser before `HasChordalMelody`/`NotesPerSecond`, kept separate) | 22,050 Hz mono | bit-identical: all 102 files (every piece in every voicing a world deals) hash the same, set `d52e8e50…c453` (2026-10-11, pegdrop-godot `d85c617`). The one change: the voicing is a `Timbre` argument of `Render`/`RenderNotes`, not the static `SynthVoices.Voicing`, so voicings render in parallel |
| `MooMash` | Moo Mash (moomash-godot) | `SynthVoices` (18 additive patches: inharmonic partials, per-partial roll-off and ratio damping, length-scaled ADSR, late vibrato, tremolo, detune, hashed breath; chip fields `Bits`, `EnvSteps`, `TickHz`, `DacHz`, `Arpeggiates`), `ScoreSynth` (10 ensembles, role weights, arpeggios, Bloom reverb, trim, RMS 0.18 with a soft knee), `SongData` (the songs.json v2 parser) | 22,050 Hz mono | bit-identical: one-piece SHA-256 and the whole set's `RENDER_HASH` `91f8be3d96eaab4c` equal the fork's (2026-10-11, moomash-godot `a5b4f98`) |

## Who uses the engine

| game | how | what it renders with |
|---|---|---|
| SCRAP! (`~/scrap`) | `tools/sound/sound.csproj` → `shared/sound` if present, else `../arcade-sound` | `Track` + FM, the OKI stage, `Speech`, `SfxKit` |
| Moo Mash (`~/moomash-godot`, branch `shared-sound` until merged) | `shared/sound` submodule, pinned | `Profiles/MooMash` + `Ffmpeg` |
| Windfall (`~/pegdrop-godot`, branch `shared-sound` until merged) | `shared/sound` submodule, pinned | `Profiles/Windfall` + `Ffmpeg` |
| Cowming Home (`~/homeward-godot`, branch `shared-sound` until merged) | `shared/sound` submodule, pinned | `Profiles/Homeward` + `Ffmpeg` |

A profile game's `tools/sound.sh hash [id]` (Windfall: `tools/sound/sound.sh hash [file]`)
prints each rendered file's PCM SHA-256 and the set's, and writes nothing. To move a game's
pin, compare its output before and after.

## Determinism: the rules

A render that differs run to run can't be gated against what shipped, and a game's
`check` would cry wolf. Three bugs taught these rules:

1. **Seed everything from data.** Use `Rng` (xorshift32) seeded from ids, and never
   `System.Random`. Never seed from `string.GetHashCode()` either, because .NET randomises
   it per process; use `SfxKit.StableHash`.
2. **Cache keys are exact.** Use a float's bits, never rounded. Keys rounded to 0.5 ms let two
   near-identical notes share an entry, filled by whichever thread rendered first, so the
   render depended on the scheduler (found by SCRAP!'s `tools/sound.sh hash`).
3. **Never write to a cached buffer.** `SfxKit.Finish` once high-passed the FM cache's own
   array in place, so the second render of a cue differed from the first. Public renders
   return copies; shared ones (`CpsDrums.Get`) are documented read-only.

Encodes pass `-fflags +bitexact -flags:a +bitexact`, so the same PCM gives the same bytes.

## Checks a game should run

`Check/Analysis.cs` measures and the game decides. The gates SCRAP! runs, which a new game
can copy, are in its `tools/sound/Program.cs` `Check()`:

- **The render:**
  - lines fill sections;
  - no NaN;
  - the same twice (hash).
- **The shipped music, decoded:**
  - `OggFrames` equals the rendered frames;
  - peak < 0.99;
  - LUFS within ±1.5 of the target;
  - the seam step at most max(0.02, 3 × p99.9 step);
  - the seam level jump at most max(6 dB, the bar lines' p90 + 3);
  - loop lengths;
  - no dead air (`LongestGap`, circular);
  - jingles short, starting at once, ending in silence.
- **SFX and voices:** peak, audible, length, a short lead-in.
- **A size budget**, and **no orphans:** no file the index doesn't name.

## Layout

```
src/ArcadeSound/
  Core/    Dsp.cs Rng.cs
  Mix/     Mix.cs Master.cs
  Band/    Band.cs Voices.cs Kit.cs          pickle-park's band (partial class Band)
  Score/   Song.cs Track.cs                  the two notations
  Voices/  Fm.cs FmPatches.cs Physical.cs DrumKit.cs
  Fx/      Oki.cs Speech.cs SfxKit.cs
  Check/   Analysis.cs
  Io/      Files.cs
  Profiles/
    Unity/    UnityShim.cs                   Mathf etc. with Unity's semantics
    MooMash/  SynthVoices.cs ScoreSynth.cs SongData.cs
    Windfall/ SynthVoices.cs ScoreSynth.cs SongData.cs
    Homeward/ Dsp.cs Instruments.cs Score.cs Renderer.cs Analysis.cs   (double precision)
cli/       Program.cs arcade-sound.csproj
.gdignore  so Godot skips this repo when it is a game's shared/sound
```

## Migrating the four forks

Four games carried their own copy of the sound tool when this engine was made. Other
sessions work in them, so a migration is a deliberate step per game, on a `shared-sound`
branch the lead merges. Done: **moomash-godot** (profile `MooMash`), **pegdrop-godot**
(profile `Windfall`), **homeward-godot** (profile `Homeward`). pickle-park is not migrated.
Each step pins this repo as `shared/sound` and replaces the game's synthesis files with a
`<ProjectReference>`. Then **the game's own check must show identical PCM, or say why
not.** The heads read for these notes:

| fork | head | lines |
|---|---|---|
| pickle-park | `5111a06` | 4,034 |
| moomash-godot | `7e56569` | 3,789 |
| pegdrop-godot | `e2e842b` | 1,563 |
| homeward-godot | `c7ab16b` | 657 + `unity/` |

### pickle-park (the seed): a drop-in

- **What moved here unchanged:**
  - `Band.cs`, as `Band/` (voices, kit, arranger; `Rate` is now the Mix's, and 24000 is
    `Band.DefaultRate`);
  - `Maths.cs`'s Rng, as `Core/Rng.cs`, identical sequence;
  - the generic half of `Score.cs` (`Song`, `Note`, `Chord` still padded to 32 bytes, the
    enums, the scales, and the parser, now `Notation.*`; `ParseChord` gained qualities but
    no existing one changed meaning);
  - `Finish`, as `Master.Classic`;
  - `Wav` and `Ffmpeg`, in `Io/Files.cs`.
- **What stays in the game:**
  - the `Piece`, `Jingle` and `Cue` enums, `Score.Of()` (every song), playlists, venues,
    `Endgame`;
  - `Music.cs` (play gains, `TransitionInto`), `Sfx.cs`'s cue bodies;
  - `Render.cs`'s `Index()` (game/audio_index.gd) and `Startup`;
  - the gates in `Sound.cs`.
- **The edits:**
  - `using PicklePark.Sim;` → `using ArcadeSound;` in Band's callers;
  - `Score.Chords/Melody/BarCount` → `Notation.*`;
  - `Band.Rate` → `Band.DefaultRate`.
- **To keep the output identical:**
  - render at 24 kHz with `Master.Classic`. This is **verified, not assumed**: a harness
    compiling pickle-park's own `Band.cs`, `Score.cs` and `Maths.cs` beside this engine
    rendered all 29 pieces, their intros and the transition bit-identical (2026-10-11,
    pickle-park `5111a06`);
  - keep the seeds (`Name.Length * 7919 + 17`, 99, 7, the Sfx formula);
  - keep `CueVariants = 6` and the cue WAVs at 44.1 kHz.

  The Ogg bytes change once when the encodes gain `+bitexact`; the PCM does not.
- **Worth taking:**
  - `Master.Finish` (LUFS levelling; a limiter instead of peak-normalise-then-tanh);
  - `Analysis.OggFrames` (its shipped-length gate trusts ffmpeg's demuxer);
  - `Mix.Stream` for intros (its intro is rendered separately and faded, so a lead-in
    can't ring into the loop).

  Its gated `Music.Seam()` is never called by a render.

### moomash-godot: a different synth, so a profile, not a merge

**Migrated 2026-10-11** (branch `shared-sound`): `SynthVoices`, `ScoreSynth`, `SongData` and
the `UnityEngine.cs` shim are `Profiles/MooMash` and `Profiles/Unity`; the game keeps
`songs.json`, `Beds.cs`, `Render.cs` (pipeline, web subset, index; its own `Ffmpeg` class
replaced by this engine's), `Checks.cs`, `Probe.cs` and `Program.cs`, and gained
`tools/sound.sh hash [id]`. PCM bit-identical. What is listed below as "not here yet" is now
here only as the profile; nothing of it has moved into the engine proper. The notes as
written before the move:

- **What it is:** an additive, Unity-ported synth (`SynthVoices.cs`: a `Patch` table of
  inharmonic partials with per-partial roll-off and ratio damping, ADSR with
  length-scaled decay, delayed vibrato, tremolo, detune, breath from *hashed* noise). It
  has chip fields (`Bits`, `EnvSteps`, a 60 Hz `TickHz`, `DacHz`, `Arpeggiates`) and
  `PulseParts(duty)`. It renders a 64-piece `songs.json` corpus (exported by reader-scripts)
  through 10 hash-chosen ensembles at 22.05 kHz mono. Effects:
  - a Bloom reverb with a high-passed send;
  - RMS normalisation to 0.18 with a soft knee at 0.6, ceiling 0.97, gain clamped 0.2–8.
- **Not here yet:**
  - the `Patch` additive voice and its chip fields;
  - the songs.json v2 parser (`*level` dynamics), `HasChordalMelody`, `NotesPerSecond`, the
    Krumhansl–Schmuckler key finder;
  - ensembles and `WebJar` packing;
  - the Bloom reverb;
  - its checks: bank flatness, range audibility, chunk independence, internal gaps, corpus
    level spread, the duty spectrum, the reverb tail;
  - the `probe` report.
- **Migrating it** means porting `SynthVoices` + `ScoreSynth` into a `Profiles/MooMash`
  folder here, in the same arithmetic. It runs on the **Unity shim's semantics**: `Mathf`
  computed in double and cast to float, banker's rounding in `Round`, NaN-propagating
  `Min`/`Max`. So keep the shim (`UnityEngine.cs`) as part of that profile, or its PCM moves.
- **To keep:**
  - 22.05 kHz mono; `TempoScale` 0.85, menus 0.80;
  - the role weights and ensemble order (reordering re-orchestrates pieces); `ArpHz` 16;
  - the Bloom constants, RMS 0.18, knee 0.6, ceiling 0.97;
  - `CueGain`;
  - the `RENDER_HASH` recipe (path, cue gain, PCM) and the `audio_index.gd` shape its
    `Checks` parses.

### pegdrop-godot: Moo Mash's older sibling

**Migrated 2026-10-11** (branch `shared-sound`): `SynthVoices`, `ScoreSynth` and `SongData`
are `Profiles/Windfall`, on the same `Profiles/Unity` shim (its `UnityEngine.cs` was Moo Mash's
word for word). The timbre became a parameter as advised below. The game keeps `songs.json`
and `Program.cs` (plan, Master voicings, render, `index.json`, check; its own `Ffmpeg` class
replaced by this engine's) and gained `tools/sound/sound.sh hash [file]`. PCM bit-identical.
Not yet taken: the `Analysis` gates. The notes as written before the move:

- **What it is:** the earlier, role-fused, four-voice bank (Lead, Comp, Bass, Pluck as
  switch tables; xylophone partials; linear attack). It has five `Timbre` "Master" voicings
  (NOVA, BLAZE, QUAKE, CLOVER, LUNA) held in a **mutable static**, renders each piece once
  per voicing a world needs, and normalises peaks down only, to 0.89. No reverb, no
  levelling, 22.05 kHz mono, with a JSON `index.json`.
- **Migrating it** means a "legacy xylophone" profile, which is not Moo Mash's patch table.
  Pass the timbre as a parameter, not a static, so the parallel render stays safe.
- **To keep:**
  - no tempo scale, √n chord split, a 1.2 s release tail;
  - the Master timbre values;
  - the double-precision `Band()` world formula (GDScript reproduces it);
  - the `<id>.<voice>.ogg` names and the index schema.

  Its `songs.json` differs from Moo Mash's in 10 pieces, so keep it per game.
- **Worth taking:** this engine's `Analysis` gates (its check only decodes files, never
  re-renders).

### homeward-godot: a third engine, double precision

**Migrated 2026-10-11** (branch `shared-sound`): `Dsp`, `Instruments`, `Score`, Music's
renderer (as `Renderer`) and `Tools/music/Analysis.cs` are `Profiles/Homeward`; the game keeps
the tunes (`Music.cs` less the renderer, `Regions.cs`, `Ending.cs`), the cues (`Sfx.cs`) and
`Program.cs` (its own `Ffmpeg` class replaced by this engine's; its `Ogg.LastGranule` kept, as
it skips granule −1 pages and `Analysis.OggFrames` does not). `ClipBudget.cs`, the Unity
runtime's clip cache that the tool never called, was dropped. **The gate changed as planned:**
`check` no longer byte-compares sources against `unity-final`; it holds a fresh render to a
pinned `GoldenRenderHash` (the Unity code's PCM, `a5324678…2a81`), beside the existing
render-hash-equals-index check. PCM bit-identical. The notes as written before the move:

- **What it is:** double-precision DSP. Its pieces:
  - an xorshift64 Rng and a 4096-point sine table;
  - modal `Strike` (MusicBox, Glock, Marimba, Bass, Woodblock), with pitch-tracked T60s;
  - Karplus–Strong `Pluck` with allpass tuning;
  - a legato `Whistle`;
  - a PolyBLEP `Reed` family;
  - Freeverb with a 3 s pre-roll for loops;
  - a circular look-ahead limiter;
  - RMS targeting in dB, iterated;
  - a 15 Hz high-pass for one-shots;
  - trims and fades in dB.

  Its score language has sticky beat durations, ties, accents, slash chords, any metre,
  swing as an off-beat position, a written ritardando, and the generators Strum, Bass, Arp,
  Pad, Grid and Humanise. Music is 32 kHz stereo, SFX 32 kHz mono, with per-cue RMS targets.
- **Already absorbed here (in float):**
  - `Pluck` and `Whistle` (`Voices/Physical.cs`);
  - the limiter idea (`Master.Limit`: look-ahead minimum, then average, then release,
    wrapped for loops);
  - iterated levelling (`Master.Level`);
  - the loop/one-shot DC split (`Master.RemoveDc`);
  - the cue finish (`SfxKit.Finish`);
  - the seam level-jump gate against bar lines (`Analysis.BarJumpP90`);
  - the Ogg granule length (`Analysis.OggFrames`);
  - SNR and correlation.
- **Not here:**
  - modal `Strike`, the `Reed` family, the sine table;
  - its score language and generators (`Track` covers ties, accents, slash chords, 12/8 and
    swing, but not sticky beat durations, any metre, or ritardando);
  - YIN, the centroid, `HarmonyClashes`, `DistinctFraction`.
- **Migrating it** means a double-precision profile. Its seeds (`1000 + tune * 7919`,
  +104729 per part, an LCG per hit; SFX `c * 1000003 + v * 7919 + 17`) and xorshift64 must
  carry over, or every sample moves.
- **To keep:**
  - 32 kHz;
  - −18 dBFS RMS with a 0.89 ceiling, and the per-cue dB targets;
  - the trims: −52/−48/−40 for music and −50/−46 for SFX;
  - the 3 s pre-roll and the 1 s limiter wrap;
  - its `index.json` schema with a full-hex `render_hash`.
- **One gate must change:** `check` byte-compares `unity/**` against
  `git show unity-final:…`. Once the code lives here, replace that with a PCM golden hash or
  a pinned engine version.

### What all three ports did that pickle-park didn't, now standard here

- `+bitexact` encodes and `SOUND_VORBIS_Q`;
- the ffmpeg-full search order;
- a runner whose `--help` prints and runs nothing;
- finding dotnet beyond the PATH (`~/.dotnet`, `/usr/local/share/dotnet`);
- removing stale files together with their Godot `.import`.

# patternr

A Beat Saber PC plugin (BSIPA) that finds maps containing a specific note pattern. Built and run on
Linux: the game runs under Proton from BSManager, the code builds with the .NET SDK.

## Layout

|Path|Holds|
|---|---|
|`src/Patternr.Core`|Map parsing and pattern matching. `netstandard2.0`, no Unity, game or mod types.|
|`src/Patternr.Plugin`|The BSIPA plugin, `net472`. Compiles Core's sources in; `manifest.json` is its BSIPA manifest.|
|`tests/Patternr.Core.Tests`|xUnit tests of Core on `net10.0`; they never need the game.|
|`scripts/decompile`|`just decompile`: game and mod code into `decompiled/` (gitignored).|
|`scripts/fetch-references`|Reference assemblies of one game version and its BeatMods mods, for builds without that game.|
|`game-versions.txt`|The supported game versions, one release zip per line; `scripts/build-game <line>` builds and checks one into `out/`.|
|`.github/workflows/build.yml`|CI: `just check`'s steps, then a zip per line of `game-versions.txt`. A `v*` tag publishes them as a release, its notes the version's `CHANGELOG.md` section.|

## Commands

- `just check` is the gate: format, build, tests. Run it once, after the last edit.
- `just build` also copies `Patternr.dll` into the game's `Plugins/`; the next game launch loads it.
  `just undeploy` takes it out.
- `just log` follows the game log. The game is launched by the user, from BSManager.
- `just decompile` before reading game or mod internals; search `decompiled/` instead of guessing APIs.

## The game

- Instance: `/mnt/steamlib/BSManager/BSInstances/1.40.8` (the `BeatSaberDir` property in
  `Directory.Build.props`). Game 1.40.8, BSIPA 4.3.6, SiraUtil 3.2.1, SongCore 3.15.3, BSML 1.12.5,
  BetterSongList 0.4.2, SongDetailsCache 1.4.0.
- Custom maps: `Beat Saber_Data/CustomLevels`, a link to BSManager's shared maps (about 750). Their
  difficulty files come in every format: v2 (`_notes`, mostly 2.0 to 2.6), v3 (`colorNotes`, 3.0 to
  3.3) and a few v4 (4.1). Core must read all three. Real maps from there are the test material for
  matching; tests that use them skip when the folder is absent.
- Runtime is Unity's Mono: C# language features need no runtime support beyond .NET Framework 4.7.2.
  Newtonsoft.Json 13 is the JSON library on both sides; System.Text.Json is not in the game.
- A plugin type the game loads references only assemblies the game has: add a mod reference in the
  csproj and its id to `manifest.json`'s `dependsOn` together.
- Players run 1.40.0 and later. Game and mod APIs that changed between those take `#if` on a
  constant the csproj defines from `GameVersion` (`BEAT_SABER_1_46_OR_LATER`). Read another
  version's API by decompiling its references from `scripts/fetch-references`.

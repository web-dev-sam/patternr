# Pattern search over the player's installed maps: plan

A player builds a short segment in-game, for example 8 jump notes with set positions and directions.
Patternr lists every installed custom map that contains that segment, the most liked first. Only
the **order** of the notes matters, not their timing: a pattern of half-beat jumps matches the same
jumps spaced a quarter beat apart. Think of it as case-insensitive matching for rhythm.

Constraints:

- Only maps already on the player's machine are searched. Patternr never downloads map files in
  bulk: no crawling of BeatSaver, no downloaded dataset. BeatSaver API calls for map information
  (votes, names, by hash) are fine.
- Searching takes milliseconds, not a scan of the map files.
- Parsing the library is the expensive part (1.5 GB of JSON for the 801 local maps), so it runs in
  the background and is done once per map, then cached.

## Decisions taken

| Topic | Decision |
|---|---|
| Maps searched | The custom levels SongCore has loaded, in every characteristic. Filtering (mode, difficulty) happens when results are shown. |
| Map identity | SongCore's level hash. It changes when a map's files change, which is what invalidates its cached tokens. |
| Timing | Matching ignores it: only the order of notes counts, plus whether notes belong together (see the grouping rules under "Token format"). The index keeps, per token, the second its group starts at, so results can say where in the song a pattern first comes. |
| Notes together | Notes at the same moment (doubles, stacks, walls of bombs) form a group. Same-colour notes within one swing (sliders, stacks, windows) also form a group. |
| Order inside a group | None: a group is a set, its tokens sorted. The editor's one "with previous" flag can't tell a stack (same moment) from a slider (one after another), so keeping slider order would make stacks entered in the "wrong" order miss. Cost: sliders that differ only in direction of travel, such as all-dot sliders, look alike. |
| Matching | Each pattern group matches one map group, the groups in a row. Loose by default: a map group matches when it holds the pattern group's notes, among others, so a player who remembers three notes of a four-note wall still finds it. The "Exact steps" option matches whole groups only: a pattern's groups never match part of a bigger group in the map (see "Query"). |
| What a note is | Colour, cut direction, column, row. Angle offset, arcs, walls and lighting are dropped. |
| Bombs | Kept in the stream, so a bomb inside a segment breaks a match. |
| Relevance | BeatSaver's rating, computed with BeatSaver's formula from the votes SongDetailsCache already has on disk, looked up by level hash. Maps without votes or unknown to it (WIPs, unpublished, deleted) come after, by hit count; no network requests. No relevance is stored in the index. |
| Variants | Mirror (columns and cut directions flipped left to right) and colour swap are search options, off by default. Each is one more lookup; identical variants of a symmetric pattern are searched once. |
| Index | A suffix array over the token texts, built on the player's machine. |

## Open decisions (defaults in bold)

`Tokenizer` (step 2) implements the defaults of 1 and 3; step 7 settled 2 and 5 (see "Decisions taken").

1. **Long breaks.** Should a segment match across a long pause? **Yes** (no break token). The
   alternative is a `BREAK` token after gaps of N beats or more.
2. **Mirrored and colour-swapped matches.** **Off by default**, as an option in the query. Each
   variant is one more lookup and costs no space.
3. **Slider/stack grouping threshold.** **About 70 ms** between consecutive same-colour notes,
   in song seconds with the difficulty's tempo changes (see 4).
4. ✓ **Keeping timing.** Group start times are kept for display (`times.bin`, token cache format 2),
   in seconds as the game computes them: BPM events for v2 (type 100, and type 10 before format 2.5)
   and v3 (`bpmEvents`), the level's audio data file for v4. The slider rule uses these seconds too.
5. ✓ **Relevance formula.** BeatSaver's rating: the upvote share pulled towards 0.5 the fewer votes
   there are, so a map with 3 of 3 upvotes (0.72) doesn't outrank one with 950 of 1000 (0.94), and
   players see the number BeatSaver shows. Unknown maps after, by hit count. (It replaced the
   Wilson lower bound, which ranked alike but read as a share it isn't.)

## The local library in numbers

The 801 local CustomLevels (`Beat Saber_Data/CustomLevels`):

| Fact | Value |
|---|---|
| Difficulties | 2,334 |
| Notes and bombs | 1.9 M |
| Difficulty files (JSON) | 1.5 GB, of which most is lighting the reader skips |
| Reading the difficulty files (.NET, one thread) | 3.2 s, 0.2 GB allocated (Newtonsoft's reader: 19 s, 6.5 GB) |
| Cold start in the game: parse, tokenize, build the index | 2.5 s (Newtonsoft's reader: 230 s) |
| Warm start in the game (nothing to parse, index reused) | 11 ms |
| Notes in the same group as the previous note | 20.2% |
| Off-grid notes (token 228) | 0.79% |
| Token text | about 2.3 M tokens (2.3 MB), suffix array about 7.6 MB |

At this size a plain scan of the token text would also answer in milliseconds. The suffix array is
kept because it is built (step 4), costs well under a second to build, and keeps search time flat
for libraries of tens of thousands of maps.

## Architecture

```mermaid
flowchart LR
  A[SongCore loaded levels<br/>folder + hash] --> B[Token cache<br/>parse + tokenize new/changed maps]
  B --> C[Build suffix array<br/>in the background]
  I[Pattern editor] --> J[PatternCompiler]
  J --> K[Binary search<br/>in suffix array]
  C --> K
  K --> L[Hits → maps → sort by relevance<br/>SongDetailsCache votes]
```

- `Patternr.Core` (netstandard2.0) holds everything that needs no game: map parsing, the tokenizer,
  the pattern compiler, the token cache and the index. Tests run it on plain .NET.
- `Patternr.Plugin` connects it to SongCore, SongDetailsCache and the UI.
- Plugin files live under the game's `UserData/Patternr/`.

## Token format

One byte per token. One text per difficulty; difficulties are concatenated with `END` between them.

| Token | Meaning |
|---|---|
| 0–215 | Colour note: `((c * 9 + d) * 4 + x) * 3 + y`, with c ∈ {0 red, 1 blue}, d ∈ 0..8 (cut direction, 8 = dot), x ∈ 0..3 (column), y ∈ 0..2 (row) |
| 216–227 | Bomb: `216 + x * 3 + y` |
| 228 | Off-grid or extended note: Mapping Extensions/Noodle position or direction outside the ranges above |
| 229 `JOIN` | The next note belongs to the same group as the previous one |
| 230 `END` | End of difficulty. Sorts above every other token so comparisons stop there; never part of a pattern. |
| 231 `BREAK` | Reserved for open decision 1 |

Building a difficulty's text:

1. Read every colour note and bomb as (beat, colour, x, y, direction).
2. Sort by beat.
3. Grouping: a note joins the previous group if it is less than 1/96 beat after the previous note
   (same moment), or if the group's latest note of its colour is at most the slider threshold
   before it (open decision 3; 70 ms, with the difficulty's tempo changes). Bombs join only by moment.
4. Inside a group, sort the notes' tokens, which orders them by (colour, direction, x, y), bombs
   and off-grid notes last.
5. Emit each note's token, with `JOIN` before every note except the first of its group. Append `END`.

The query side uses the same code (`PatternCompiler`). The editor produces notes in order, each
with a "with previous" flag. The flag stands in for steps 2–3 and step 4 sorts the group, so the
pattern becomes identical tokens.

Parsing per format (all three exist in CustomLevels):

| Format | Notes | Bombs |
|---|---|---|
| v2 | `_notes` with `_type` 0/1 (colour) or 3 (bomb), `_lineIndex`, `_lineLayer`, `_cutDirection`, `_time` | in `_notes` |
| v3 | `colorNotes` `{b, x, y, c, d, a}` | `bombNotes` `{b, x, y}` |
| v4 | `colorNotes` `{b, i}` → `colorNotesData[i]` `{x, y, c, d, a}` | `bombNotes` `{b, i}` → `bombNotesData[i]` |

Settled from `decompiled/` and the local maps (step 1, `Patternr.Core.Maps`):

- **Format choice.** The first `version` or `_version` in the text decides (SongCore patches
  `BeatmapSaveDataHelpers.GetVersion` to do this): below 3 is v2, below 4 is v3, otherwise v4. No
  version reads as v2. 10 local files carry both v2 and v3 arrays, for example `version` 3.2.0
  followed by `_version` 2.2.0 and an empty `_notes`.
- **Chain heads.** The game turns the colour note at a chain's head (same column and row, same time
  row) into the chain head (`BeatmapObjectsInTimeRowProcessor`), so chains add no notes. All 817 v3
  and 135 v4 chains in the local maps have that head note.
- **Timing.** Beats are kept as `float` exactly as written, without rounding. The game puts notes
  in one time row when they are within 0.001 **seconds** of the row's first note
  (`TimeSliceContainer`), not a fraction of a beat. Relevant to step 2's 1/96-beat rule.
- **Missing fields are 0.** Editors omit zero values: about 8.7k v3 notes have no `a`, 4.4k no `c`.
- **Dropped notes.** v2 `_type` 2 (unused ghost notes) and unknown types, v3/v4 colours other than
  0/1, and v2 Noodle `_customData._fake` notes. v3 keeps fake notes in `fakeColorNotes` arrays,
  which are not read.
- **Mods.** Mapping Extensions values outside the grid are kept as written. Noodle `_position`,
  `_cutDirection` (v2) and `coordinates` (v3) mark the note as custom-placed. Step 2 turns both into
  token 228.

## Local index (player's machine)

| File | Contents | Size (801 maps) |
|---|---|---|
| `tokens.bin` | Token texts back to back (u8) | about 2.3 MB |
| `sa.bin` | Header (magic, sort depth), then the suffix array (u32): start positions of suffixes that begin with a note token, sorted | about 7.6 MB |
| `times.bin` | Per token, the second its group starts at (f32) | about 9 MB |
| `diffs.bin` | Per difficulty, 12 bytes: start offset (u32), map index (u32), characteristic (u8), difficulty (u8), 2 bytes padding | about 28 kB |
| `maps.bin` | Per map index, its level hash (20 bytes) | about 16 kB |

The index is rebuilt whole from the token cache whenever the library changes: at this size that is
far cheaper than keeping a delta index.

Building it, bounded in memory and resumable:

1. Count suffixes per bucket of their first two tokens (about 53k buckets).
2. For each bucket: gather its positions, sort them with multikey quicksort up to a maximum depth
   `L = 64` tokens, and append them to `sa.bin`. Buckets are independent and run on several threads.
3. Sorting only to depth `L` is what keeps this fast on repetitive maps. Patterns longer than `L`
   search their first `L` tokens and check the rest against `tokens.bin`.

Buckets are gathered in batches of about 8 M positions (32 MB), one pass over `tokens.bin` per
batch. Each batch is appended to `sa.bin.partial`; an interrupted build resumes at the first bucket
that isn't completely written.

Scale check (step 4): the local maps in 4 variants (as is, mirrored, colour-swapped, both), copied
145 times, give 331 M tokens and 116k maps, far beyond any player's library. On a 24-thread
desktop, NVMe, files in the page cache: `sa.bin` (1.10 GB) builds in 48 s with a peak working set
of 532 MB. Four copies of the local library (9 M tokens) build in 0.2 s.

## Query

1. Tokenize the pattern (and its mirror/colour-swap variants if enabled).
2. Binary-search the range in `sa.bin` whose suffixes start with the pattern: about 22 steps for
   the local library, each comparing at most the pattern's length in `tokens.bin`. `hi - lo` is
   known immediately and is an upper bound on the hits (see 3).
3. For each hit position, drop it unless it matches whole groups: the token before it and the
   token after it must not be `JOIN`. Otherwise a pattern's first or last group would match part
   of a bigger group, and only for some notes: because groups are sorted, a single blue note can
   match the blue of a red-blue double, while a single red can't. Then binary-search `diffs.bin`
   for its difficulty and map index. Count hits per difficulty.

   Loose matching (the default) can't search the pattern's tokens as one run: a map group with
   more notes has other tokens between them. It searches the range of the pattern's rarest note
   instead, then checks around each place that the note's map group holds the note's pattern group
   and the groups before and after hold theirs, each a merge of two sorted runs. A match counts at
   the map group it starts at, once over all variants: one bomb wall holds a bomb and its mirror.
4. Filter (characteristic, difficulty) and sort the maps by relevance from SongDetailsCache
   upvotes/downvotes, looked up by level hash.

Targets:

| Case | Target |
|---|---|
| Finding the hit range (any pattern) | < 5 ms |
| Ranked list, typical 8-note pattern | < 20 ms |
| Ranked list, most generic pattern | < 300 ms |

Measured for steps 2–3 on the 116k-map scale check above (no ranking yet, page cache warm):

| Case | Time |
|---|---|
| Hit range, 300 random 8-group patterns from the maps | median 0.02 ms, max 0.14 ms |
| Hits per difficulty, the same patterns | median 0.04 ms (73 hits), p99 4 ms |
| The one with the most hits: 84k hits in 4.1k maps | 21 ms |
| A single note, the most common one: 9.2 M hits in 105k maps | 2.6 s |

Measured in-game (step 7, debug-build `SearchBenchmark`, 802 maps): the whole search with ranking
by SongDetailsCache votes, for 200 eight-group patterns taken from the installed maps, and for the
most common single note with all variants.

| Case | Time |
|---|---|
| Hit range | median 0.004 ms, max 0.25 ms |
| Ranked list, typical 8-group pattern | median 0.01 ms, p99 0.26 ms, max 0.87 ms (median 1 matching map, max 124) |
| Same, with mirror and colour swap | median 0.02 ms, max 2.6 ms |
| Most common single note, all variants: 254k hits in all 802 maps | 168 ms |

All within the targets. The generic case costs about 0.66 µs per hit under Mono, so the UI runs
searches off the main thread: 168 ms would be a visible hitch.

## Steps

Each step ends with `just check` green.

1. ✓ **Parse maps (Core).** Read `info.dat` (v2 and v4) and difficulty files (v2, v3, v4) into note
   lists. Settle the chain-head and rounding questions from `decompiled/`.
   *Done when:* every map in CustomLevels parses. Tests check note counts against a few known maps
   in all three formats; the tests skip when the folder is absent.
2. ✓ **Tokenizer (Core).** Grouping, ordering within groups, token encoding, `JOIN`/`END`.
   *Done when:* tests show that half-beat and quarter-beat versions of one pattern give the same
   tokens, that a double placed in either order gives the same tokens, that a slider becomes one
   group, that a bomb between notes changes the tokens, and that off-grid notes become 228.
3. ✓ **Pattern compiler (Core).** Editor notes (order index, with-previous flag) → tokens through the
   same group ordering.
   *Done when:* a pattern copied from a real map's notes matches that map's tokens.
4. ✓ **Index build and search (Core).** Bucketed suffix array sorted to depth `L`, files as in
   "Local index", binary search, hits → difficulties → maps.
   *Done when:* on the local corpus, results equal a brute-force scan for 1,000 random patterns of
   length 1–40 (including longer than `L`). Build time and query timings are measured and recorded.
5. ✓ **Token cache (Core).** Per level hash, the token texts of its difficulties with their
   characteristic and difficulty, in one file under `UserData/Patternr/`, with a format version.
   Given the current list of (hash, folder), parse only levels not in the cache, drop levels no
   longer listed, and write the index from it. `maps.bin` holds level hashes instead of BeatSaver
   keys.
   *Done when:* tests show a second run over the local library parses nothing, a changed hash is
   re-parsed, a removed level disappears from search results, and a cache from another format
   version is discarded.
   Built as `Patternr.Core.Library.TokenCache`. Levels that fail to read are cached too, without
   the unreadable difficulties, so they aren't retried every start. `TokenCache.FormatVersion`
   must be bumped whenever the reader or tokenizer would give other tokens for the same files.
6. ✓ **Plugin data layer.** Take the level list from SongCore once it has loaded, run step 5 and the
   index build in the background with progress, and redo both after SongCore refreshes. Each
   rebuild writes a fresh index directory, then swaps: Windows (and Wine) can't replace a file
   while it is memory-mapped. Check early that `MemoryMappedFile` works under Unity's Mono and
   Proton. If it doesn't, read with `FileStream` (the OS page cache keeps binary search fast).
   *Done when:* in-game, a cold start reaches "ready" in the log, a second start parses nothing,
   and a map added to CustomLevels is found after SongCore's refresh.
   Built as `MapLibrary` (plugin). `MemoryMappedFile` works under the game's Mono and Proton, so
   there is no `FileStream` fallback. The first in-game run took 230 s of parsing and about 80
   CPU-minutes: Newtonsoft allocates about 4 bytes of garbage per byte of JSON, and the game's
   Boehm collector scans a large heap on every collection. Difficulty files are now read by
   `JsonScanner`, which allocates only for the notes it returns; a test holds it to that.
7. ✓ **Plugin search and ranking.** Query, variants, filters, relevance from SongDetailsCache votes
   with our formula, results per map with hit counts and difficulties.
   *Done when:* the timing targets in "Query" hold in-game.
8. ✓ **Plugin UI (BSML).** Pattern editor: 4×3 grid, colour, cut direction, bomb, "with previous"
   toggle, order shown. Results list: name, mapper and cover from the installed level, plus the
   matching difficulties. Selecting a result opens that level in the level selection.
   *Done when:* placing 8 jump notes in-game lists matching installed maps, and selecting one opens it.
   Built as a "Patternr" main-menu button and screen (`Patternr.UI`):
   - The editor works in **steps**, one per moment or swing, instead of a "with previous" toggle:
     a single toggle left the time dimension invisible in play-testing. The grid edits the current
     step (click a cell to add the picked note, again to remove it); "Next step" moves on in time;
     the line on top lists every step. Each step compiles to one group.
   - The left screen holds **saved patterns** (named, in `UserData/Patternr/patterns.json`: open,
     new, save under a name, delete) and the search options.
   - Results show cover, song, mappers, rating, and per matching difficulty its hits and where the
     pattern first starts ("Expert+ ×3 at 1:05").
   - Selecting a result opens Solo on Custom Levels with the level and its best-matching difficulty
     selected. The game's own menu destinations leave the level category out, which lands on the
     first music pack instead.

## Risks

| Risk | Mitigation |
|---|---|
| Garbage during parsing stalls the game's collector | `JsonScanner` reads difficulty files without per-value allocation; parsing runs in the background and each map is parsed once. |
| SongDetailsCache absent or missing a map | Such maps rank after the ones with votes, by hit count; if SongDetailsCache fails to load, every map does. |
| Map-format oddities (Noodle, Mapping Extensions, broken JSON) | Token 228 for off-grid notes. Skip unreadable difficulties and log them. |
| Very generic patterns return most of the library | Show the count at once, rank, page the list. |

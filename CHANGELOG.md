# Changelog

## [0.2.2] - 2026-12-23

### Changed

- A step now also finds moments of a map with more notes or bombs than you placed, so a part of a pattern you remember finds the whole of it: three notes of a four-note wall find the wall. Turn on "Exact steps" for the old behaviour, where a step finds only moments with exactly its notes and bombs.

## [0.2.1] - 2026-12-23

### Changed

- The rating next to each result is now BeatSaver's rating, the same number BeatSaver shows for the map, and results are sorted by it. Maps nobody has voted on say "no votes" and come after the rated ones.

## [0.2.0] - 2026-12-23

### Added

- Runs on Beat Saber 1.40.0 to 1.40.8, 1.41.1 to 1.44.1 and 1.46.0 to 1.47.0: every version since 1.40.0 that BeatMods has Patternr's dependencies for. A release has one zip per range; take the one whose name has your game version's range.

## [0.1.0] - 2026-12-23

### Added

- A Patternr button among the mod buttons on the main menu opens a pattern editor: place red notes, blue notes and bombs on the grid with their cut directions, one step after another.
- Searches every installed custom map for the pattern while you edit it. Only the order of the notes counts, not their timing. Maps in every difficulty format (v2, v3, v4) are read.
- Results show each matching map with its mappers, its upvote rating, and the difficulties that contain the pattern, how often and when it first comes. Selecting a map opens it in Solo.
- Options to also find the pattern mirrored or with colours swapped, and to show only one mode or difficulty.
- Save, open and delete named patterns, kept in `UserData/Patternr/patterns.json`.
- Your maps are indexed once in the background; maps added or changed later are indexed when the game loads them.

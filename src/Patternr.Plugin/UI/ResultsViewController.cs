using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.ViewControllers;
using HMUI;
using Patternr.Core.Search;
using SongCore;
using UnityEngine;

namespace Patternr.UI
{
    /// <summary>The matching installed maps, most relevant first. Selecting one asks to open it.</summary>
    [ViewDefinition("Patternr.UI.ResultsView.bsml")]
    internal sealed class ResultsViewController : BSMLAutomaticViewController
    {
        // Covers are loaded for the top of the list only: each is a texture in memory.
        private const int Covers = 40;

        private readonly List<(MapMatch Match, BeatmapLevel Level)> _shown = new List<(MapMatch, BeatmapLevel)>();
        private int _generation;

        // Set by BSML when the view is parsed.
        [UIComponent("results")]
        private CustomListTableData? _list = null;

        /// <summary>Raised when the player selects a map.</summary>
        public event Action<MapMatch, BeatmapLevel>? MapSelected;

        [UIValue("summary")]
        private string Summary { get; set; } = "";

        /// <summary>Shows a message instead of results.</summary>
        public void ShowMessage(string message)
        {
            _generation++;
            _shown.Clear();
            SetSummary(message);
            Reload();
        }

        public void ShowResults(List<MapMatch> matches)
        {
            var generation = ++_generation;
            _shown.Clear();
            foreach (var match in matches)
            {
                // The index can lag behind a SongCore refresh by a moment: skip levels gone since.
                if (Loader.GetLevelByHash(match.LevelHash) is { } level)
                {
                    _shown.Add((match, level));
                }
            }
            if (_shown.Count < matches.Count)
            {
                Plugin.Log.Debug($"Search: {matches.Count} maps matched, {matches.Count - _shown.Count} of them not loaded by SongCore");
            }
            var hits = _shown.Sum(s => s.Match.Hits);
            SetSummary(_shown.Count == 0
                ? "No installed map plays this pattern."
                : $"{_shown.Count} {(_shown.Count == 1 ? "map" : "maps")}, {hits} {(hits == 1 ? "place" : "places")}");
            Reload();
            LoadCovers(generation);
        }

        [UIAction("open")]
        private void Open(TableView table, int index)
        {
            if (index >= 0 && index < _shown.Count)
            {
                MapSelected?.Invoke(_shown[index].Match, _shown[index].Level);
            }
        }

        private void SetSummary(string summary)
        {
            Summary = summary;
            NotifyPropertyChanged(nameof(Summary));
        }

        private void Reload()
        {
            if (_list is null)
            {
                return;
            }
            _list.Data = _shown.Select(s => new CustomListTableData.CustomCellInfo(Title(s.Level), Details(s.Match, s.Level), Loader.defaultCoverImage)).ToList();
            _list.TableView.ReloadData();
            _list.TableView.ClearSelection();
            if (_shown.Count > 0)
            {
                _list.TableView.ScrollToCellWithIdx(0, TableView.ScrollPositionType.Beginning, false);
            }
        }

        private async void LoadCovers(int generation)
        {
            for (var i = 0; i < Math.Min(Covers, _shown.Count); i++)
            {
                Sprite cover;
                try
                {
                    cover = await _shown[i].Level.previewMediaData.GetCoverSpriteAsync();
                }
                catch (Exception e)
                {
                    Plugin.Log.Debug($"No cover for {_shown[i].Level.levelID}: {e.Message}");
                    continue;
                }
                // A newer search replaced the list meanwhile.
                if (generation != _generation || _list is null)
                {
                    return;
                }
                _list.Data[i].Icon = cover;
                _list.TableView.RefreshCellsContent();
            }
        }

        private static string Title(BeatmapLevel level) =>
            $"{level.songName} <size=80%><color=#BBBBBB>{level.songAuthorName}</color></size>";

        /// <summary>
        /// Mappers, rating and the matching difficulties with where the pattern first comes:
        /// "Joetastic · 93.4% · Expert+ ×3 at 1:05, Hard at 2:41". The rating reads like BeatSaver's.
        /// </summary>
        private static string Details(MapMatch match, BeatmapLevel level)
        {
            var mappers = level.allMappers.Length > 0 ? string.Join(", ", level.allMappers) : "unknown mapper";
            var rating = match.Rating is { } r ? (r * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "no votes";
            var difficulties = string.Join(", ", match.Difficulties.Select(d =>
                (d.Characteristic == Core.Maps.Characteristic.Standard ? "" : NoteLabels.Name(d.Characteristic) + " ")
                + NoteLabels.Name(d.Difficulty) + (d.Hits > 1 ? $" ×{d.Hits}" : "") + $" at {Clock(d.FirstSeconds)}"));
            return $"{mappers} · {rating} · {difficulties}";
        }

        private static string Clock(float seconds)
        {
            var whole = Math.Max(0, (int)seconds);
            return $"{whole / 60}:{whole % 60:00}";
        }
    }
}

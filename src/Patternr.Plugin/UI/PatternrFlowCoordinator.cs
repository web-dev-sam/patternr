using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage;
using HMUI;
using IPA.Utilities.Async;
using Patternr.Core.Library;
using Patternr.Core.Maps;
using Patternr.Core.Search;
using Patternr.Core.Tokens;
using SongCore;
using Zenject;

namespace Patternr.UI
{
    /// <summary>
    /// The Patternr screen: search options on the left, the pattern editor in the middle, results on
    /// the right. Every edit searches again in the background; selecting a result opens that level in
    /// Solo, on the matching difficulty with the most hits.
    /// </summary>
    internal sealed class PatternrFlowCoordinator : FlowCoordinator
    {
        private MainFlowCoordinator _mainFlowCoordinator = null!;
        private SoloFreePlayFlowCoordinator _soloFreePlayFlowCoordinator = null!;
        private PlayerDataModel _playerDataModel = null!;
        private MapLibrary _library = null!;
        private MapSearch _search = null!;
        private PatternEditorViewController _editor = null!;
        private SearchOptionsViewController _options = null!;
        private ResultsViewController _results = null!;
        private int _searches;

        [Inject]
        private void Construct(
            MainFlowCoordinator mainFlowCoordinator, SoloFreePlayFlowCoordinator soloFreePlayFlowCoordinator, PlayerDataModel playerDataModel,
            MapLibrary library, MapSearch search,
            PatternEditorViewController editor, SearchOptionsViewController options, ResultsViewController results)
        {
            _mainFlowCoordinator = mainFlowCoordinator;
            _soloFreePlayFlowCoordinator = soloFreePlayFlowCoordinator;
            _playerDataModel = playerDataModel;
            _library = library;
            _search = search;
            _editor = editor;
            _options = options;
            _results = results;
        }

        protected override void DidActivate(bool firstActivation, bool addedToHierarchy, bool screenSystemEnabling)
        {
            if (firstActivation)
            {
                SetTitle("Patternr");
                showBackButton = true;
            }
            if (addedToHierarchy)
            {
                ProvideInitialViewControllers(_editor, _options, _results);
                _editor.PatternChanged += OnPatternChanged;
                _options.OptionsChanged += Search;
                _options.PatternOpened += OnPatternOpened;
                _options.NewPattern += OnNewPattern;
                _options.CurrentSteps = () => _editor.Steps;
                _results.MapSelected += Open;
                _library.IndexChanged += OnIndexChanged;
                Search();
            }
        }

        protected override void DidDeactivate(bool removedFromHierarchy, bool screenSystemDisabling)
        {
            if (removedFromHierarchy)
            {
                _editor.PatternChanged -= OnPatternChanged;
                _options.OptionsChanged -= Search;
                _options.PatternOpened -= OnPatternOpened;
                _options.NewPattern -= OnNewPattern;
                _results.MapSelected -= Open;
                _library.IndexChanged -= OnIndexChanged;
            }
        }

        protected override void BackButtonWasPressed(ViewController topViewController) =>
            _mainFlowCoordinator.DismissFlowCoordinator(this);

        private void OnPatternChanged(IReadOnlyList<PatternNote> pattern) => Search();

        private void OnPatternOpened(SavedPattern pattern) => _editor.Load(pattern.Steps);

        private void OnNewPattern() => _editor.Load([]);

        // Raised on a worker thread when a rebuilt index is in use.
        private void OnIndexChanged() => UnityMainThreadTaskScheduler.Factory.StartNew(Search);

        /// <summary>Searches in the background; only the latest search shows its results.</summary>
        private void Search()
        {
            var search = ++_searches;
            var pattern = _editor.Pattern.ToList();
            if (pattern.Count == 0)
            {
                _results.ShowMessage("Results appear here as you place notes.");
                return;
            }
            var options = _options.Options;
            Task.Run(() => _search.Search(pattern, options)).ContinueWith(task =>
            {
                if (search != _searches)
                {
                    return;
                }
                if (task.IsFaulted)
                {
                    Plugin.Log.Error("Search failed:");
                    Plugin.Log.Error(task.Exception!.GetBaseException());
                    _results.ShowMessage("The search failed; see the log.");
                }
                else if (task.Result is { } matches)
                {
                    Plugin.Log.Debug($"Search: {pattern.Count} notes, exact {options.Exact}, mirror {options.Mirror}, swap {options.SwapColours}, {matches.Count} maps");
                    _results.ShowResults(matches);
                }
                else
                {
                    _results.ShowMessage($"Indexing your maps… {_library.Progress:P0}");
                }
            }, UnityMainThreadTaskScheduler.Default);
        }

        private void Open(MapMatch match, BeatmapLevel level)
        {
            var best = match.Difficulties.OrderByDescending(d => d.Hits).First();
            var pack = Loader.BeatmapLevelsModelSO.GetLevelPackForLevelId(level.levelID) ?? Loader.CustomLevelsPack;

            // Solo shows the last selected difficulty and characteristic of a level.
            _playerDataModel.playerData.SetLastSelectedBeatmapDifficulty(GameDifficulty(best.Difficulty));
#if BEAT_SABER_1_46_OR_LATER
            // 1.46 made characteristics an enum.
            if (SerializedName(best.Characteristic) is { } name && name.BeatmapCharacteristicFromSerializedName(out var characteristic))
            {
                _playerDataModel.playerData.SetLastSelectedBeatmapCharacteristic(characteristic);
            }
#else
            if (SerializedName(best.Characteristic) is { } name
                && Loader.beatmapCharacteristicCollection.GetBeatmapCharacteristicBySerializedName(name) is { } characteristic)
            {
                _playerDataModel.playerData.SetLastSelectedBeatmapCharacteristic(characteristic);
            }
#endif
            // The category matters: without it Solo opens on the first music pack (the game's own
            // menu destinations leave it out), not the custom levels.
            _soloFreePlayFlowCoordinator.Setup(new LevelSelectionFlowCoordinator.State(
                SelectLevelCategoryViewController.LevelCategory.CustomSongs, pack, default(BeatmapKey), level));
            _mainFlowCoordinator.DismissFlowCoordinator(this, () => _mainFlowCoordinator.PresentFlowCoordinator(_soloFreePlayFlowCoordinator), immediately: true);
        }

        private static string? SerializedName(Characteristic characteristic) => characteristic switch
        {
            Characteristic.Degree360 => "360Degree",
            Characteristic.Degree90 => "90Degree",
            Characteristic.Other => null,
            _ => characteristic.ToString(),
        };

        private static BeatmapDifficulty GameDifficulty(Difficulty difficulty) => difficulty switch
        {
            Difficulty.Easy => BeatmapDifficulty.Easy,
            Difficulty.Normal => BeatmapDifficulty.Normal,
            Difficulty.Hard => BeatmapDifficulty.Hard,
            Difficulty.Expert => BeatmapDifficulty.Expert,
            _ => BeatmapDifficulty.ExpertPlus,
        };
    }
}

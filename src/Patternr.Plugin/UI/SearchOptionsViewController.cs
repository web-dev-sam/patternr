using System;
using System.Collections.Generic;
using System.Linq;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components.Settings;
using BeatSaberMarkupLanguage.ViewControllers;
using Patternr.Core.Library;
using Patternr.Core.Maps;
using Patternr.Core.Search;
using Patternr.Core.Tokens;
using Zenject;

namespace Patternr.UI
{
    /// <summary>The left screen: named patterns to open and save, then the search's variants and filters.</summary>
    [ViewDefinition("Patternr.UI.SearchOptionsView.bsml")]
    internal sealed class SearchOptionsViewController : BSMLAutomaticViewController
    {
        private const string Any = "Any";
        private const string Unsaved = "—";

        private static readonly Characteristic[] Characteristics =
        [
            Characteristic.Standard, Characteristic.OneSaber, Characteristic.NoArrows, Characteristic.Degree360,
            Characteristic.Degree90, Characteristic.Lawless, Characteristic.Legacy,
        ];

        private static readonly Difficulty[] Difficulties =
            [Difficulty.Easy, Difficulty.Normal, Difficulty.Hard, Difficulty.Expert, Difficulty.ExpertPlus];

        private PatternStore _store = null!;
        private bool _exact;
        private bool _mirror;
        private bool _swapColours;
        private string _characteristic = Any;
        private string _difficulty = Any;
        private string _saved = Unsaved;
        private string _name = "";
        private string _status = "";

        // Set by BSML when the view is parsed.
        [UIComponent("saved")]
        private DropDownListSetting? _savedDropdown = null;

        /// <summary>Raised on the main thread after any search option changed.</summary>
        public event Action? OptionsChanged;

        /// <summary>Raised when the player opens a saved pattern; the editor should show its steps.</summary>
        public event Action<SavedPattern>? PatternOpened;

        /// <summary>Raised when the player starts a new pattern; the editor should be cleared.</summary>
        public event Action? NewPattern;

        /// <summary>The steps of the pattern being edited, for saving.</summary>
        public Func<IReadOnlyList<IReadOnlyList<PatternNote>>> CurrentSteps { get; set; } = () => [];

        public SearchOptions Options => new SearchOptions
        {
            Exact = _exact,
            Mirror = _mirror,
            SwapColours = _swapColours,
            Characteristics = _characteristic == Any ? null : [Characteristics.First(c => NoteLabels.Name(c) == _characteristic)],
            Difficulties = _difficulty == Any ? null : [Difficulties.First(d => NoteLabels.Name(d) == _difficulty)],
        };

        [UIValue("saved-names")]
        private List<object> SavedNames => [Unsaved, .. _store.Patterns.All.Select(p => p.Name)];

        [UIValue("saved")]
        private string Saved
        {
            get => _saved;
            set
            {
                _saved = value;
                if (_store.Patterns.Find(value) is { } pattern)
                {
                    SetName(pattern.Name);
                    SetStatus("");
                    PatternOpened?.Invoke(pattern);
                }
            }
        }

        [UIValue("name")]
        private string PatternName
        {
            get => _name;
            set => _name = value;
        }

        [UIValue("status")]
        private string Status => _status;

        [UIValue("exact")]
        private bool Exact
        {
            get => _exact;
            set => Set(ref _exact, value);
        }

        [UIValue("mirror")]
        private bool Mirror
        {
            get => _mirror;
            set => Set(ref _mirror, value);
        }

        [UIValue("swap-colours")]
        private bool SwapColours
        {
            get => _swapColours;
            set => Set(ref _swapColours, value);
        }

        [UIValue("characteristic-choices")]
        private List<object> CharacteristicChoices => [Any, .. Characteristics.Select(NoteLabels.Name)];

        [UIValue("characteristic")]
        private string SelectedCharacteristic
        {
            get => _characteristic;
            set => Set(ref _characteristic, value);
        }

        [UIValue("difficulty-choices")]
        private List<object> DifficultyChoices => [Any, .. Difficulties.Select(NoteLabels.Name)];

        [UIValue("difficulty")]
        private string SelectedDifficulty
        {
            get => _difficulty;
            set => Set(ref _difficulty, value);
        }

        [Inject]
        private void Construct(PatternStore store) => _store = store;

        [UIAction("new")]
        private void New()
        {
            SelectSaved(Unsaved);
            SetName("");
            SetStatus("");
            NewPattern?.Invoke();
        }

        /// <summary>Saves the pattern under the name, replacing a saved pattern of that name.</summary>
        [UIAction("save")]
        private void Save()
        {
            var steps = CurrentSteps();
            if (steps.Count == 0)
            {
                SetStatus("Place some notes first.");
                return;
            }
            var name = _name.Trim();
            if (name.Length == 0 || name == Unsaved)
            {
                var n = 1;
                while (_store.Patterns.Find($"Pattern {n}") is not null)
                {
                    n++;
                }
                name = $"Pattern {n}";
            }
            var replaced = _store.Patterns.Find(name) is not null;
            _store.Patterns.Put(new SavedPattern(name, steps));
            _store.Save();
            SetName(name);
            SelectSaved(name);
            SetStatus(replaced ? $"Updated \"{name}\"." : $"Saved \"{name}\".");
        }

        [UIAction("delete")]
        private void Delete()
        {
            if (_store.Patterns.Remove(_saved))
            {
                _store.Save();
                SetStatus($"Deleted \"{_saved}\".");
                SelectSaved(Unsaved);
            }
        }

        /// <summary>Shows <paramref name="name"/> in the dropdown, with the current list, without opening it again.</summary>
        private void SelectSaved(string name)
        {
            _saved = _store.Patterns.Find(name)?.Name ?? Unsaved;
            if (_savedDropdown is not null)
            {
                _savedDropdown.Values = SavedNames;
                _savedDropdown.UpdateChoices();
                _savedDropdown.Value = _saved;
            }
        }

        private void SetName(string name)
        {
            _name = name;
            NotifyPropertyChanged(nameof(PatternName));
        }

        private void SetStatus(string status)
        {
            _status = status;
            NotifyPropertyChanged(nameof(Status));
        }

        private void Set<T>(ref T field, T value)
        {
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
                OptionsChanged?.Invoke();
            }
        }
    }
}

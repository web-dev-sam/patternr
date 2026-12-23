using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.ViewControllers;
using Patternr.Core.Maps;
using Patternr.Core.Tokens;

namespace Patternr.UI
{
    /// <summary>
    /// The pattern editor. A pattern is a sequence of steps, one per moment or swing; the grid shows
    /// the current step. Pick a note (colour or bomb, cut direction) and click a cell to put it in the
    /// step, click it again to take it out. "Next step" moves on in time. The line on top shows every
    /// step in order.
    /// </summary>
    [ViewDefinition("Patternr.UI.PatternEditorView.bsml")]
    internal sealed class PatternEditorViewController : BSMLAutomaticViewController
    {
        private const string Highlight = "#FFD54A";
        private static readonly NoteKind[] KindOrder = [NoteKind.Red, NoteKind.Blue, NoteKind.Bomb];

        private readonly List<List<PatternNote>> _steps = [[]];
        private readonly List<ButtonHost> _kinds = new List<ButtonHost>();
        private readonly ButtonHost[] _directions = new ButtonHost[9];
        private readonly ButtonHost[,] _cells = new ButtonHost[4, 3];
        private int _current;
        private NoteKind _kind = NoteKind.Red;
        private int _direction = 1;

        public PatternEditorViewController()
        {
            foreach (var kind in KindOrder)
            {
                _kinds.Add(new ButtonHost(() => Pick(kind)));
            }
            for (var d = 0; d < 9; d++)
            {
                var direction = d;
                _directions[d] = new ButtonHost(() => PickDirection(direction));
            }
            for (var x = 0; x < 4; x++)
            {
                for (var y = 0; y < 3; y++)
                {
                    var (column, row) = (x, y);
                    _cells[x, y] = new ButtonHost(() => Toggle(column, row));
                }
            }
            Refresh();
        }

        /// <summary>Raised on the main thread after every change to the notes.</summary>
        public event Action<IReadOnlyList<PatternNote>>? PatternChanged;

        /// <summary>The steps in order, each one group: its first note starts it, the others are "with previous".</summary>
        public IReadOnlyList<PatternNote> Pattern =>
            _steps.SelectMany(step => step.Select((n, i) => new PatternNote(n.Kind, n.X, n.Y, n.Direction, withPrevious: i > 0))).ToList();

        /// <summary>The notes of each step, as a saved pattern keeps them; empty steps left out.</summary>
        public IReadOnlyList<IReadOnlyList<PatternNote>> Steps =>
            _steps.Where(s => s.Count > 0).Select(s => (IReadOnlyList<PatternNote>)s.ToList()).ToList();

        /// <summary>Replaces the pattern being edited, starting at its first step.</summary>
        public void Load(IReadOnlyList<IReadOnlyList<PatternNote>> steps)
        {
            _steps.Clear();
            _steps.AddRange(steps.Where(s => s.Count > 0).Select(s => s.ToList()));
            if (_steps.Count == 0)
            {
                _steps.Add([]);
            }
            _current = 0;
            Changed(true);
        }

        [UIValue("kinds")]
        private List<object> Kinds => _kinds.Cast<object>().ToList();

        // The direction pad as on screen: up-left, up, up-right / left, dot, right / down-left, down, down-right.
        [UIValue("direction-row-0")]
        private List<object> DirectionRow0 => [_directions[4], _directions[0], _directions[5]];

        [UIValue("direction-row-1")]
        private List<object> DirectionRow1 => [_directions[2], _directions[8], _directions[3]];

        [UIValue("direction-row-2")]
        private List<object> DirectionRow2 => [_directions[6], _directions[1], _directions[7]];

        // Grid rows from the top: row 2 is the top layer.
        [UIValue("cell-row-0")]
        private List<object> CellRow0 => CellRow(2);

        [UIValue("cell-row-1")]
        private List<object> CellRow1 => CellRow(1);

        [UIValue("cell-row-2")]
        private List<object> CellRow2 => CellRow(0);

        [UIValue("steps-text")]
        private string StepsText { get; set; } = "";

        [UIValue("step-text")]
        private string StepText { get; set; } = "";

        [UIAction("previous-step")]
        private void PreviousStep()
        {
            if (_current > 0)
            {
                _current--;
                Refresh();
            }
        }

        /// <summary>Moves on in time: to the next step, or a new one after the last.</summary>
        [UIAction("next-step")]
        private void NextStep()
        {
            if (_current == _steps.Count - 1)
            {
                if (_steps[_current].Count == 0)
                {
                    return;
                }
                _steps.Add([]);
            }
            _current++;
            Refresh();
        }

        [UIAction("delete-step")]
        private void DeleteStep()
        {
            var hadNotes = _steps[_current].Count > 0;
            _steps.RemoveAt(_current);
            if (_steps.Count == 0)
            {
                _steps.Add([]);
            }
            _current = Math.Min(_current, _steps.Count - 1);
            Changed(hadNotes);
        }

        [UIAction("clear")]
        private void Clear() => Load([]);

        private List<object> CellRow(int y) => [_cells[0, y], _cells[1, y], _cells[2, y], _cells[3, y]];

        private void Pick(NoteKind kind)
        {
            _kind = kind;
            Refresh();
        }

        private void PickDirection(int direction)
        {
            _direction = direction;
            Refresh();
        }

        /// <summary>Puts the picked note into the cell, or takes out the note there.</summary>
        private void Toggle(int x, int y)
        {
            var step = _steps[_current];
            var at = step.FindIndex(n => n.X == x && n.Y == y);
            if (at >= 0)
            {
                step.RemoveAt(at);
            }
            else
            {
                step.Add(new PatternNote(_kind, x, y, _kind == NoteKind.Bomb ? 0 : _direction, withPrevious: false));
            }
            Changed(true);
        }

        private void Changed(bool notesChanged)
        {
            Refresh();
            if (notesChanged)
            {
                PatternChanged?.Invoke(Pattern);
            }
        }

        private void Refresh()
        {
            for (var k = 0; k < KindOrder.Length; k++)
            {
                var kind = KindOrder[k];
                var name = $"<color={NoteLabels.Colour(kind)}>{NoteLabels.Name(kind)}</color>";
                _kinds[k].Label = kind == _kind ? $"<u>{name}</u>" : name;
            }
            for (var d = 0; d < 9; d++)
            {
                var arrow = NoteLabels.Arrow(d);
                _directions[d].Label = d == _direction && _kind != NoteKind.Bomb ? $"<color={Highlight}>{arrow}</color>" : arrow;
            }
            var step = _steps[_current];
            for (var x = 0; x < 4; x++)
            {
                for (var y = 0; y < 3; y++)
                {
                    var at = step.FindIndex(n => n.X == x && n.Y == y);
                    _cells[x, y].Label = at >= 0 ? NoteLabels.Symbol(step[at]) : "<color=#555555>·</color>";
                }
            }

            StepText = $"Step {_current + 1} of {_steps.Count}";
            StepsText = Describe();
            NotifyPropertyChanged(nameof(StepText));
            NotifyPropertyChanged(nameof(StepsText));
        }

        /// <summary>Every step in order with its notes and their columns; the current step underlined.</summary>
        private string Describe()
        {
            if (_steps.All(s => s.Count == 0))
            {
                return "<color=#999999>Pick a note and click the grid. \"Next step\" moves on in time.</color>";
            }
            var text = new StringBuilder();
            for (var i = 0; i < _steps.Count; i++)
            {
                var notes = _steps[i].Count == 0
                    ? "<color=#777777>–</color>"
                    : string.Concat(_steps[i].OrderBy(n => n.X).Select(n => NoteLabels.Symbol(n) + $"<size=60%>{n.X + 1}</size>"));
                text.Append(i == _current ? $"<u><color={Highlight}>{i + 1}</color></u> " : $"<color=#999999>{i + 1}</color> ").Append(notes);
                if (i < _steps.Count - 1)
                {
                    text.Append("   ");
                }
            }
            return text.ToString();
        }

        /// <summary>One button in a <c>for-each</c>: its label and what a click does.</summary>
        private sealed class ButtonHost : NotifiableBase
        {
            private readonly Action _click;
            private string _label = "";

            public ButtonHost(Action click) => _click = click;

            [UIValue("label")]
            public string Label
            {
                get => _label;
                set
                {
                    if (_label != value)
                    {
                        _label = value;
                        NotifyPropertyChanged(nameof(Label));
                    }
                }
            }

            [UIAction("click")]
            private void Click() => _click();
        }
    }
}

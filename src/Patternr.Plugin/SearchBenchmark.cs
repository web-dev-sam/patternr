#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Patternr.Core.Index;
using Patternr.Core.Search;
using Patternr.Core.Tokens;
using Zenject;

namespace Patternr
{
    /// <summary>
    /// Debug builds only: once the first index is ready, times searches against the plan's targets
    /// and logs the result. Patterns are 8-group stretches of the installed maps themselves.
    /// </summary>
    internal sealed class SearchBenchmark : IInitializable, IDisposable
    {
        private const int Samples = 200;
        private const int Groups = 8;

        private readonly MapLibrary _library;
        private readonly MapSearch _search;
        private int _ran;

        public SearchBenchmark(MapLibrary library, MapSearch search)
        {
            _library = library;
            _search = search;
        }

        public void Initialize() => _library.IndexChanged += OnIndexChanged;

        public void Dispose() => _library.IndexChanged -= OnIndexChanged;

        private void OnIndexChanged()
        {
            if (Interlocked.Exchange(ref _ran, 1) == 0)
            {
                _search.VotesLoaded.ContinueWith(_ => Run(), TaskScheduler.Default);
            }
        }

        private void Run()
        {
            try
            {
                var samples = _library.Use(index => Sample(index, new Random(1))) ?? [];
                if (samples.Count == 0)
                {
                    return;
                }
                var all = new SearchOptions();
                var exact = new SearchOptions { Exact = true };
                var variants = new SearchOptions { Mirror = true, SwapColours = true };
                foreach (var (_, pattern) in samples.Take(20))
                {
                    _search.Search(pattern, all); // Warm-up: JIT and page cache.
                }

                var range = samples.Select(s => Time(() => _library.Use(index => (object)index.Range(s.Tokens)))).ToList();
                var plain = samples.Select(s => Time(() => _search.Search(s.Pattern, all))).ToList();
                var exactly = samples.Select(s => Time(() => _search.Search(s.Pattern, exact))).ToList();
                var withVariants = samples.Select(s => Time(() => _search.Search(s.Pattern, variants))).ToList();
                var matches = samples.Select(s => _search.Search(s.Pattern, all)!.Count).ToList();

                // The most common note on its own: the most generic pattern there is.
                var common = samples.SelectMany(s => s.Tokens).Where(t => t < Tokenizer.OffGrid).GroupBy(t => t).OrderByDescending(g => g.Count()).First().Key;
                var single = PatternCompiler.Decompile([common]);
                List<MapMatch>? generic = null;
                var genericMs = Time(() => generic = _search.Search(single, variants));

                Plugin.Log.Info(
                    $"Search benchmark, {samples.Count} patterns of {Groups} groups from the installed maps: " +
                    $"hit range median {Median(range):F3} ms, max {range.Max():F3} ms; " +
                    $"ranked list median {Median(plain):F2} ms, p99 {Percentile(plain, 0.99):F2} ms, max {plain.Max():F2} ms " +
                    $"(matching maps median {Median(matches.Select(m => (double)m)):F0}, max {matches.Max()}); " +
                    $"exact steps median {Median(exactly):F2} ms, max {exactly.Max():F2} ms; " +
                    $"with mirror and colour swap median {Median(withVariants):F2} ms, max {withVariants.Max():F2} ms; " +
                    $"most common single note with variants: {generic!.Count} maps, {generic.Sum(m => m.Hits)} hits in {genericMs:F1} ms");
            }
            catch (Exception e)
            {
                Plugin.Log.Error("Search benchmark failed:");
                Plugin.Log.Error(e);
            }
        }

        /// <summary>Stretches of <see cref="Groups"/> whole groups without off-grid notes, from random difficulties.</summary>
        private static List<(byte[] Tokens, List<PatternNote> Pattern)> Sample(PatternIndex index, Random random)
        {
            var samples = new List<(byte[], List<PatternNote>)>();
            for (var attempt = 0; samples.Count < Samples && attempt < Samples * 20 && index.DifficultyCount > 0; attempt++)
            {
                var text = index.Text(random.Next(index.DifficultyCount));
                var start = random.Next(text.Length);
                if (text[start] > Tokenizer.OffGrid || (start > 0 && text[start - 1] == Tokenizer.Join))
                {
                    continue;
                }
                int end = start, groups = 0;
                while (groups < Groups && text[end] != Tokenizer.End)
                {
                    end++;
                    while (text[end] == Tokenizer.Join)
                    {
                        end += 2;
                    }
                    groups++;
                }
                var tokens = text.Skip(start).Take(end - start).ToArray();
                if (groups == Groups && !tokens.Contains(Tokenizer.OffGrid))
                {
                    samples.Add((tokens, PatternCompiler.Decompile(tokens)));
                }
            }
            return samples;
        }

        private static double Time(Action search)
        {
            var watch = Stopwatch.StartNew();
            search();
            return watch.Elapsed.TotalMilliseconds;
        }

        private static double Median(IEnumerable<double> values) => Percentile(values, 0.5);

        private static double Percentile(IEnumerable<double> values, double share)
        {
            var sorted = values.OrderBy(v => v).ToArray();
            return sorted[(int)(share * (sorted.Length - 1))];
        }
    }
}
#endif

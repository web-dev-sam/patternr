using System.Collections.Generic;
using System.Threading.Tasks;
using Patternr.Core.Search;
using Patternr.Core.Tokens;
using SongDetailsCache;
using Zenject;

namespace Patternr
{
    /// <summary>Searches the installed maps, ranked by votes from SongDetailsCache.</summary>
    internal sealed class MapSearch : IInitializable
    {
        private readonly MapLibrary _library;
        private volatile SongDetails? _songDetails;

        public MapSearch(MapLibrary library) => _library = library;

        /// <summary>Completes once votes are available, or failed to load; searches before then rank every map as unknown.</summary>
        public Task VotesLoaded { get; private set; } = Task.CompletedTask;

        public void Initialize()
        {
            VotesLoaded = SongDetails.Init().ContinueWith(task =>
            {
                if (task.Status == TaskStatus.RanToCompletion)
                {
                    _songDetails = task.Result;
                    Plugin.Log.Debug($"SongDetailsCache: {task.Result.songs.Length} maps with votes");
                }
                else
                {
                    Plugin.Log.Warn($"SongDetailsCache failed to load, maps are ranked by hits only: {task.Exception?.GetBaseException().Message}");
                }
            }, TaskScheduler.Default);
        }

        /// <summary>The matching maps, most relevant first; null until the first index is ready. Safe on any thread.</summary>
        public List<MapMatch>? Search(IReadOnlyList<PatternNote> pattern, SearchOptions options) =>
            _library.Use(index => PatternSearch.Search(index, pattern, options, VotesOf));

        private Votes? VotesOf(string levelHash) =>
            _songDetails is { } details && details.songs.FindByHash(levelHash, out var song) ? new Votes(song.upvotes, song.downvotes) : null;
    }
}

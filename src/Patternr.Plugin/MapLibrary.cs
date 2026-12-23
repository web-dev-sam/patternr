using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IPA.Utilities;
using Patternr.Core.Index;
using Patternr.Core.Library;
using SongCore;
using Zenject;

namespace Patternr
{
    /// <summary>
    /// Keeps a pattern index of every level SongCore has loaded. After each SongCore load or refresh
    /// it updates the token cache and, when the set of levels changed, builds a new index directory
    /// in the background and swaps it in. Everything lives in <c>UserData/Patternr/</c>.
    /// </summary>
    internal sealed class MapLibrary : IInitializable, IDisposable
    {
        private static readonly string Root = Path.Combine(UnityGame.UserDataPath, "Patternr");
        private static readonly string CachePath = Path.Combine(Root, "tokens.cache");
        private const string IndexPrefix = "index-";

        private readonly object _schedule = new object();
        private readonly ReaderWriterLockSlim _indexLock = new ReaderWriterLockSlim();
        private CancellationTokenSource? _rebuild;
        private Task _running = Task.CompletedTask;

        // Only the rebuild chain touches these; rebuilds never overlap.
        private TokenCache? _cache;
        private string? _indexDirectory;

        private PatternIndex? _index;
        private double _progress;

        /// <summary>Raised on a worker thread after a new index is in use.</summary>
        public event Action? IndexChanged;

        /// <summary>Progress of the running rebuild, 0 to 1; 1 when idle.</summary>
        public double Progress => Volatile.Read(ref _progress);

        public void Initialize()
        {
            Loader.SongsLoadedEvent += OnSongsLoaded;
            Loader.OnLevelPacksRefreshed += Schedule;
            if (Loader.AreSongsLoaded)
            {
                Schedule();
            }
        }

        public void Dispose()
        {
            Loader.SongsLoadedEvent -= OnSongsLoaded;
            Loader.OnLevelPacksRefreshed -= Schedule;
            lock (_schedule)
            {
                _rebuild?.Cancel();
            }
            Swap(null);
        }

        /// <summary>
        /// Runs <paramref name="search"/> on the current index, which stays open meanwhile; null
        /// before the first index is ready.
        /// </summary>
        public T? Use<T>(Func<PatternIndex, T> search)
            where T : class
        {
            _indexLock.EnterReadLock();
            try
            {
                return _index is null ? null : search(_index);
            }
            finally
            {
                _indexLock.ExitReadLock();
            }
        }

        private void OnSongsLoaded(Loader loader, System.Collections.Concurrent.ConcurrentDictionary<string, BeatmapLevel> levels) => Schedule();

        /// <summary>
        /// Takes the level list now and rebuilds after any running rebuild, which is cancelled: only
        /// the latest list matters. Called on the main thread or SongCore's loading thread.
        /// </summary>
        private void Schedule()
        {
            if (Loader.AreSongsLoading)
            {
                // SongsLoadedEvent follows when the load ends.
                return;
            }
            var levels = InstalledLevels();
            lock (_schedule)
            {
                _rebuild?.Cancel();
                var cancellation = new CancellationTokenSource();
                _rebuild = cancellation;
                _running = _running.ContinueWith(_ => Rebuild(levels, cancellation.Token), TaskScheduler.Default);
            }
        }

        /// <summary>Every loaded level with its SongCore hash: custom, WIP and separate folders.</summary>
        private static List<InstalledLevel> InstalledLevels()
        {
            var folders = Loader.CustomLevels
                .Concat(Loader.CustomWIPLevels)
                .Concat(Loader.CachedWIPLevels)
                .Concat(Loader.SeparateSongFolders.SelectMany(f => f.Levels));
            var levels = new List<InstalledLevel>();
            foreach (var folder in folders)
            {
                var hash = Collections.GetCustomLevelHash(folder.Value.levelID);
                if (hash.Length == LevelHash.Size * 2)
                {
                    levels.Add(new InstalledLevel(hash, folder.Key));
                }
            }
            return levels;
        }

        private void Rebuild(List<InstalledLevel> levels, CancellationToken cancellation)
        {
            try
            {
                var total = Stopwatch.StartNew();
                Volatile.Write(ref _progress, 0);
                Directory.CreateDirectory(Root);
                if (_cache is null)
                {
                    _cache = TokenCache.Load(CachePath);
                    Plugin.Log.Debug($"Token cache: {_cache.Count} levels in {CachePath}");
                }

                var update = _cache.Update(levels, new ProgressCallback(p => Volatile.Write(ref _progress, 0.9 * p)), cancellation);
                Plugin.Log.Info($"Library: {levels.Count} levels, {update.Parsed} parsed, {update.Kept} cached, {update.Removed} removed in {total.ElapsedMilliseconds} ms");
                if (update.Problems.Count > 0)
                {
                    Plugin.Log.Warn($"{update.Problems.Count} map files could not be read; their difficulties are left out.");
                    foreach (var problem in update.Problems)
                    {
                        Plugin.Log.Debug(problem);
                    }
                }
                if (_cache.HasUnsavedChanges)
                {
                    _cache.Save(CachePath);
                }
                cancellation.ThrowIfCancellationRequested();

                var directory = Path.Combine(Root, IndexPrefix + _cache.Fingerprint());
                if (directory != _indexDirectory)
                {
                    var build = Stopwatch.StartNew();
                    if (!File.Exists(Path.Combine(directory, "sa.bin")))
                    {
                        _cache.WriteIndex(directory);
                        SuffixArrayBuilder.Build(directory, progress: new ProgressCallback(p => Volatile.Write(ref _progress, 0.9 + 0.1 * p)), cancellation: cancellation);
                        Plugin.Log.Debug($"Index built in {build.ElapsedMilliseconds} ms");
                    }
                    var index = PatternIndex.Open(directory);
                    Swap(index);
                    _indexDirectory = directory;
                    DeleteOtherIndexes(directory);
                    Plugin.Log.Info($"Ready: {index.MapCount} maps, {index.DifficultyCount} difficulties, {index.SuffixCount} positions, {total.ElapsedMilliseconds} ms");
                    IndexChanged?.Invoke();
                }
                else
                {
                    Plugin.Log.Info($"Ready: index unchanged, {total.ElapsedMilliseconds} ms");
                }
            }
            catch (OperationCanceledException)
            {
                Plugin.Log.Debug("Library rebuild cancelled for a newer level list.");
            }
            catch (Exception e)
            {
                Plugin.Log.Error("Library rebuild failed:");
                Plugin.Log.Error(e);
            }
            finally
            {
                Volatile.Write(ref _progress, 1);
            }
        }

        /// <summary>Puts <paramref name="index"/> in use and closes the previous one once no search holds it.</summary>
        private void Swap(PatternIndex? index)
        {
            PatternIndex? previous;
            _indexLock.EnterWriteLock();
            try
            {
                previous = _index;
                _index = index;
            }
            finally
            {
                _indexLock.ExitWriteLock();
            }
            previous?.Dispose();
        }

        /// <summary>Old index directories; one still mapped elsewhere stays until a later rebuild.</summary>
        private static void DeleteOtherIndexes(string keep)
        {
            foreach (var directory in Directory.EnumerateDirectories(Root, IndexPrefix + "*"))
            {
                if (directory == keep)
                {
                    continue;
                }
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (IOException e)
                {
                    Plugin.Log.Debug($"Kept {directory}: {e.Message}");
                }
                catch (UnauthorizedAccessException e)
                {
                    Plugin.Log.Debug($"Kept {directory}: {e.Message}");
                }
            }
        }

        private sealed class ProgressCallback : IProgress<double>
        {
            private readonly Action<double> _report;

            public ProgressCallback(Action<double> report) => _report = report;

            public void Report(double value) => _report(value);
        }
    }
}

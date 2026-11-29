using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;

namespace Sleet
{
    [SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Get is a well-established method name in this API")]
    public abstract class FileSystemBase : ISleetFileSystem
    {
        /// <summary>
        /// URI written to files.
        /// </summary>
        public Uri BaseURI { get; private set; }

        /// <summary>
        /// Actual URI
        /// </summary>
        public Uri Root { get; private set; }

        public LocalCache LocalCache { get; private set; }

        public ConcurrentDictionary<Uri, ISleetFile> Files { get; private set; } = new ConcurrentDictionary<Uri, ISleetFile>();

        public string? FeedSubPath { get; protected set; }

        private readonly string[] _roots;

        protected FileSystemBase(LocalCache cache, Uri root)
            : this(cache, root, root)
        {
        }

        protected FileSystemBase(LocalCache cache, Uri root, Uri baseUri, string? feedSubPath = null)
        {
            BaseURI = baseUri ?? throw new ArgumentNullException(nameof(baseUri));
            LocalCache = cache ?? throw new ArgumentNullException(nameof(cache));
            Root = root ?? throw new ArgumentNullException(nameof(root));
            FeedSubPath = feedSubPath;

            BaseURI = UriUtility.EnsureTrailingSlash(BaseURI);
            Root = UriUtility.EnsureTrailingSlash(Root);

            // Ensure the longest root is first to avoid conflicts in StartsWith
            _roots = (new[] { BaseURI.AbsoluteUri, Root.AbsoluteUri })
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(e => e.Length)
                .ThenBy(e => e, StringComparer.Ordinal)
                .ToArray();
        }

        public abstract ISleetFileSystemLock CreateLock(ILogger log);

        public abstract ISleetFile Get(Uri path);

        public abstract Task<IReadOnlyList<ISleetFile>> GetFiles(ILogger log, CancellationToken token);

        public abstract Task<bool> Validate(ILogger log, CancellationToken token);

        public async Task<bool> Commit(ILogger log, CancellationToken token)
        {
            var perfTracker = LocalCache.PerfTracker;

            // Find all files with changes
            var withChanges = Files.Values.Where(e => e.HasChanges).ToList();

            // Order files so that nupkgs are pushed first to help clients avoid
            // missing files during the push.
            withChanges.Sort(new SleetFileComparer());

            if (withChanges.Count > 0)
            {
                var bytes = withChanges.Select(e => e as FileBase)
                    .Where(e => e != null)
                    .Sum(e => e!.LocalFileSizeIfExists);

                // Create tasks to run in parallel
                var tasks = withChanges.Select(e => GetCommitFileFunc(e, log, token));

                var message = $"Files committed: {withChanges.Count} Size: {PrintUtility.GetBytesString(bytes)} Total upload time: " + "{0}";
                using (var timer = PerfEntryWrapper.CreateSummaryTimer(message, perfTracker))
                {
                    // Push in parallel
                    await TaskUtils.RunAsync(
                        tasks: tasks,
                        useTaskRun: true,
                        maxThreads: 8,
                        token: token);
                }
            }

            return true;
        }

        private static Func<Task> GetCommitFileFunc(ISleetFile file, ILogger log, CancellationToken token)
        {
            return new Func<Task>(() => file.Push(log, token));
        }

        public virtual async Task<bool> Destroy(ILogger log, CancellationToken token)
        {
            var success = true;

            var files = await GetFiles(log, token);

            // Root can be the container or bucket when feedSubPath is set, so find nested feeds from the feed URIs.
            var nestedFeeds = NestedFeedUtility.GetNestedFeedRoots(BaseURI, files.Select(e => e.EntityUri));

            foreach (var nestedFeed in nestedFeeds)
            {
                log.LogWarning($"Skipping {nestedFeed}, it contains another feed.");
            }

            foreach (var file in Files.Values.Where(e => !NestedFeedUtility.IsInNestedFeed(e.EntityUri, nestedFeeds)))
            {
                try
                {
                    log.LogInformation($"Deleting {file.EntityUri.AbsoluteUri}");
                    file.Delete(log, token);
                }
                catch
                {
                    log.LogError($"Unable to delete {file.EntityUri.AbsoluteUri}");
                    success = false;
                }
            }

            return success;
        }

        public ISleetFile Get(string relativePath)
        {
            return Get(GetPath(relativePath));
        }

        public Uri GetPath(string relativePath)
        {
            ArgumentNullException.ThrowIfNull(relativePath);

            return UriUtility.GetPath(BaseURI, relativePath);
        }

        public virtual string GetRelativePath(Uri uri)
        {
            ArgumentNullException.ThrowIfNull(uri);

            var path = uri.AbsoluteUri;

            // The root can be either the display root (BaseURI) or the actual root.
            foreach (var prefix in _roots)
            {
                // This must have a trailing slash already.
                if (path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return path.Replace(prefix, string.Empty);
                }
            }

            throw new InvalidOperationException($"Unable to make '{uri.AbsoluteUri}' relative to '{BaseURI}'.");
        }

        /// <summary>
        /// Create a file and add it to Files
        /// </summary>
        protected ISleetFile GetOrAddFile(Uri path, bool caseSensitive, Func<SleetUriPair, ISleetFile> createFile)
        {
            ArgumentNullException.ThrowIfNull(path);

            // Return a tracked file before converting the path. Uri equality ignores case in Windows file paths, but
            // converting a root path to its BaseURI path is case sensitive and throws when only the root's case differs.
            if (Files.TryGetValue(path, out var file))
            {
                return file;
            }

            var pair = GetUriPair(path, caseSensitive);

            // Track files by their root path, which is where the file is stored. Requesting a file by its root path or by
            // its BaseURI path must return the same ISleetFile, otherwise one copy keeps stale content after the other is
            // changed or deleted.
            return Files.GetOrAdd(pair.Root, (uri) => createFile(pair));
        }

        /// <summary>
        /// Inspect a URI and determine the correct root and display URIs
        /// </summary>
        protected SleetUriPair GetUriPair(Uri path, bool caseSensitive)
        {
            ArgumentNullException.ThrowIfNull(path);

            var isRoot = UriUtility.HasRoot(Root, path, caseSensitive);
            var isDisplay = UriUtility.HasRoot(BaseURI, path, caseSensitive);

            if (!isRoot && !isDisplay)
            {
                throw new InvalidOperationException($"URI does not match the feed root or baseURI: {path.AbsoluteUri}");
            }

            var pair = new SleetUriPair()
            {
                BaseURI = path,
                Root = path
            };

            if (!isRoot)
            {
                pair.Root = UriUtility.ChangeRoot(BaseURI, Root, path);
            }

            if (!isDisplay)
            {
                pair.BaseURI = UriUtility.ChangeRoot(Root, BaseURI, path);
            }

            return pair;
        }

        /// <summary>
        /// Clear all tracked files
        /// </summary>
        public void Reset()
        {
            // Mark all files as invalid so that any external users will fail when trying to use them.
            foreach (var file in Files.Values)
            {
                file.Invalidate();
            }

            // Clear all tracked filed
            Files.Clear();
        }

        public abstract Task<bool> HasBucket(ILogger log, CancellationToken token);

        public abstract Task CreateBucket(ILogger log, CancellationToken token);

        public abstract Task DeleteBucket(ILogger log, CancellationToken token);
    }
}

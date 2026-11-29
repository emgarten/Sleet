using System;
using System.Collections.Generic;
using System.Linq;

namespace Sleet
{
    /// <summary>
    /// Finds other Sleet feeds stored in sub folders of a feed.
    /// </summary>
    public static class NestedFeedUtility
    {
        // A feed root always has both files. A package can add a file with one of these names to the feed,
        // such as badges/v/sleet.settings.json for a package with the id sleet.settings, but not both in one folder.
        private const string SettingsFile = "sleet.settings.json";
        private const string ServiceIndexFile = "index.json";

        /// <summary>
        /// Returns the root of each feed found in a sub folder of the feed, ending with /.
        /// </summary>
        public static IReadOnlyList<string> GetNestedFeedRoots(Uri feedRoot, IEnumerable<Uri> files)
        {
            var rootPath = feedRoot.AbsoluteUri.TrimEnd('/') + '/';
            var settingsFolders = new HashSet<string>(StringComparer.Ordinal);
            var indexFolders = new HashSet<string>(StringComparer.Ordinal);

            foreach (var file in files)
            {
                var path = file.AbsoluteUri;
                var lastSlash = path.LastIndexOf('/');

                // Files at the root of the feed belong to the feed itself.
                if (!path.StartsWith(rootPath, StringComparison.Ordinal) || lastSlash < rootPath.Length)
                {
                    continue;
                }

                var fileName = path.AsSpan(lastSlash + 1);

                if (fileName.Equals(SettingsFile, StringComparison.OrdinalIgnoreCase))
                {
                    settingsFolders.Add(path.Substring(0, lastSlash + 1));
                }
                else if (fileName.Equals(ServiceIndexFile, StringComparison.OrdinalIgnoreCase))
                {
                    indexFolders.Add(path.Substring(0, lastSlash + 1));
                }
            }

            settingsFolders.IntersectWith(indexFolders);

            // A feed inside a nested feed is already covered by the outer one.
            return settingsFolders
                .Where(e => !settingsFolders.Any(other => other != e && e.StartsWith(other, StringComparison.Ordinal)))
                .OrderBy(e => e, StringComparer.Ordinal)
                .ToList();
        }

        public static bool IsInNestedFeed(Uri file, IReadOnlyList<string> nestedFeedRoots)
        {
            return nestedFeedRoots.Any(e => file.AbsoluteUri.StartsWith(e, StringComparison.Ordinal));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Sleet
{
    public static class UriUtility
    {
        private static readonly char[] _dirChars = new char[] { '\\', '/' };

        /// <summary>
        /// Check if the URI has the expected root
        /// </summary>
        public static bool HasRoot(Uri expectedRoot, Uri fullPath, bool caseSensitive)
        {
            var compare = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            return fullPath.AbsoluteUri.StartsWith(expectedRoot.AbsoluteUri, compare);
        }

        /// <summary>
        /// Convert a URI from one root to another.
        /// </summary>
        public static Uri ChangeRoot(Uri origRoot, Uri destRoot, Uri origPath)
        {
            var relativePath = GetRelativePath(origRoot, origPath);

            return GetPath(destRoot, relativePath);
        }

        /// <summary>
        /// Combine a root and relative path
        /// </summary>
        public static Uri GetPath(Uri root, params string[] relativePaths)
        {
            ArgumentNullException.ThrowIfNull(relativePaths);

            if (relativePaths.Length < 1)
            {
                Debug.Fail("bad path");
                throw new ArgumentException("At least one relative path must be provided.", nameof(relativePaths));
            }

            var parts = new List<string>(relativePaths.Length);

            for (var i = 0; i < relativePaths.Length; i++)
            {
                if ((i + 1) == relativePaths.Length)
                {
                    // Leaving trailing slashes on the final piece
                    parts.Add(relativePaths[i].TrimStart(_dirChars));
                }
                else
                {
                    parts.Add(relativePaths[i].Trim(_dirChars));
                }
            }

            var relativePath = string.Join("/", parts);

            // Uri reads a colon before the first slash as a scheme or a drive letter, for example in a file named
            // backup-2026-01-01T00:00:00Z.json. A ./ prefix keeps the path relative to the root.
            var colon = relativePath.IndexOf(':');
            var separator = relativePath.IndexOfAny(_dirChars);

            if (colon >= 0 && (separator < 0 || colon < separator))
            {
                relativePath = "./" + relativePath;
            }

            var combined = new Uri(EnsureTrailingSlash(root), relativePath);
            return combined;
        }

        public static string GetRelativePath(Uri basePath, Uri path)
        {
            if (path.AbsoluteUri.StartsWith(basePath.AbsoluteUri, StringComparison.Ordinal))
            {
                return path.AbsoluteUri.Substring(basePath.AbsoluteUri.Length);
            }

            throw new ArgumentException($"Uri {path} is not rooted in the basePath: {basePath}");
        }

        /// <summary>
        /// Create a URI in a safe manner that works for UNIX file paths.
        /// </summary>
        public static Uri CreateUri(params string[] paths)
        {
            if (paths.Length == 0)
            {
                throw new ArgumentException("At least one path must be provided.", nameof(paths));
            }

            var root = CreateUri(paths[0]);

            return GetPath(root, paths.Skip(1).ToArray());
        }

        /// <summary>
        /// Create a URI in a safe manner that works for UNIX file paths.
        /// </summary>
        public static Uri CreateUri(string path)
        {
            if (Path.DirectorySeparatorChar == '/' && !string.IsNullOrEmpty(path) && path[0] == '/')
            {
                return new Uri("file://" + path);
            }

            return new Uri(path);
        }

        /// <summary>
        /// Create a URI in a safe manner that works for UNIX file paths.
        /// </summary>
        public static Uri CreateUri(string path, bool ensureTrailingSlash)
        {
            var uri = CreateUri(path);

            if (ensureTrailingSlash)
            {
                uri = EnsureTrailingSlash(uri);
            };

            return uri;
        }

        public static Uri EnsureTrailingSlash(Uri uri)
        {
            var s = uri.AbsoluteUri;

            if (s.EndsWith("//", StringComparison.OrdinalIgnoreCase))
            {
                // Trim if needed
                s = s.TrimEnd('/');
            }

            if (s.EndsWith('/'))
            {
                // noop
                return uri;
            }

            return new Uri(s + "/");
        }

        public static Uri RemoveTrailingSlash(Uri uri)
        {
            var s = uri.AbsoluteUri;

            if (!s.EndsWith('/'))
            {
                // noop
                return uri;
            }

            return new Uri(s.TrimEnd('/'));
        }

        public static bool IsHttp(Uri uri)
        {
            return (uri.AbsoluteUri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || uri.AbsoluteUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Returns the file name from a Uri or null if this is a directory.
        /// </summary>
        public static string? GetFileName(Uri uri)
        {
            var absolute = uri.AbsoluteUri;

            if (absolute.EndsWith('/'))
            {
                return null;
            }
            else
            {
                return uri.AbsoluteUri.Split('/').Last();
            }
        }

        /// <summary>
        /// Returns the path without the file name or the same path if this is a directory.
        /// </summary>
        public static Uri GetPathWithoutFile(Uri uri)
        {
            var file = GetFileName(uri);

            if (file != null)
            {
                return new Uri(uri.AbsoluteUri.Substring(0, uri.AbsoluteUri.Length - file.Length));
            }

            return uri;
        }
    }
}

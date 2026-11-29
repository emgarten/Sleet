using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;

namespace Sleet
{
    public static class InitCommand
    {
        /// <summary>
        /// Package gallery written to the root of the feed.
        /// </summary>
        public const string GalleryFileName = "index.html";

        public static Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, ILogger log)
        {
            var token = CancellationToken.None;
            return RunAsync(settings, source, enableCatalog: false, log: log, token: token);
        }

        public static Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, bool enableCatalog, ILogger log, CancellationToken token)
        {
            return RunAsync(settings, source, enableCatalog, setSettings: [], log: log, token: token);
        }

        /// <summary>
        /// Initialize the feed. setSettings are feed settings in the form {key}:{value} to apply to the new feed.
        /// </summary>
        public static Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, bool enableCatalog, IEnumerable<string> setSettings, ILogger log, CancellationToken token)
        {
            return RunAsync(settings, source, enableCatalog, setSettings, feedArguments: [], log: log, token: token);
        }

        /// <summary>
        /// Initialize the feed. setSettings are feed settings in the form {key}:{value} to apply to the new feed.
        /// feedArguments are the command line arguments that select the feed, such as -c and -s. They are added to the
        /// recreate command that is printed when the feed already exists, so that the command changes the same feed.
        /// </summary>
        public static async Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, bool enableCatalog, IEnumerable<string> setSettings, IEnumerable<string> feedArguments, ILogger log, CancellationToken token)
        {
            // Check the settings before the feed is read or changed
            var values = FeedSettingsUtility.ParseAndValidateSettingValues(setSettings);

            if (enableCatalog && values.Any(e => e.Key == "catalogenabled" && e.Value.Equals("false", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Invalid combination of arguments. --with-catalog may not be combined with catalogenabled:false.");
            }

            var hasBucket = await source.HasBucket(log, token);

            // A missing bucket has no settings to read, InitAsync creates it
            var feedSettings = hasBucket
                ? await FeedSettingsUtility.GetSettingsOrDefault(source, log, token)
                : new FeedSettings();

            // Init only creates feeds. Running it on an existing feed would reset its settings and index.json.
            if (hasBucket && await source.Get("index.json").ExistsWithFetch(log, token))
            {
                var requested = FeedSettingsUtility.ApplySettings(feedSettings, values);
                requested.CatalogEnabled |= enableCatalog;

                var current = FeedSettingsUtility.LoadSettings(feedSettings);
                var conflicts = FeedSettingsUtility.LoadSettings(requested)
                    .Where(e => !current.TryGetValue(e.Key, out var value) || !StringComparer.Ordinal.Equals(value, e.Value))
                    .Select(e => $"{e.Key}:{e.Value}")
                    .ToList();

                if (conflicts.Count > 0)
                {
                    var arguments = feedArguments.Concat(conflicts.SelectMany(e => new[] { "--set", e })).Select(QuoteArgument);
                    log.LogError($"{source.BaseURI.AbsoluteUri} is already initialized, and init doesn't change an existing feed. To change its settings, run 'sleet recreate {string.Join(" ", arguments)}'.");
                    return false;
                }

                log.LogMinimal($"{source.BaseURI.AbsoluteUri} is already initialized. No changes were made.");
                return true;
            }

            feedSettings.CatalogEnabled = enableCatalog;

            if (values.Count > 0)
            {
                feedSettings = FeedSettingsUtility.ApplySettings(feedSettings, values);
            }

            var success = await InitAsync(settings, source, feedSettings, log, token);

            // InitAsync points search at the static search files, apply an external search url passed in.
            if (success && values.Any(e => e.Key == "externalsearch"))
            {
                success = await FeedSettingsUtility.ApplySettingHandlersAsync(settings, source, feedSettings, log, token);
            }

            return success;
        }

        /// <summary>
        /// Quote an argument that has spaces or characters that shells treat as special, such as &amp; in a url.
        /// </summary>
        private static string QuoteArgument(string value)
        {
            if (value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || "-_.:/\\=".Contains(c)))
            {
                return value;
            }

            return $"\"{value.Replace("\"", "\\\"")}\"";
        }

        public static Task<bool> InitAsync(SleetContext context)
        {
            return InitAsync(context.LocalSettings, context.Source, context.SourceSettings, context.Log, context.Token);
        }

        public static Task<bool> InitAsync(LocalSettings settings, ISleetFileSystem source, FeedSettings feedSettings, ILogger log, CancellationToken token)
        {
            return InitAsync(settings, source, feedSettings, autoCreateBucket: true, log: log, token: token);
        }

        public static async Task<bool> InitAsync(LocalSettings settings, ISleetFileSystem source, FeedSettings feedSettings, bool autoCreateBucket, ILogger log, CancellationToken token)
        {
            SourceUtility.ValidateFileSystem(source);
            await SourceUtility.EnsureBucketOrThrow(source, autoCreateBucket, log, token);

            var exitCode = true;
            var now = DateTimeOffset.UtcNow;

            var context = new SleetContext()
            {
                LocalSettings = settings,
                Source = source,
                SourceSettings = feedSettings,
                Log = log,
                Token = token,
                OperationStart = now
            };

            log.LogMinimal($"Initializing {source.BaseURI.AbsoluteUri}");

            // Validate source
            var exists = await source.Validate(log, token);

            if (!exists)
            {
                return false;
            }

            // Create service index.json
            await CreateServiceIndexAsync(source, log, now, token);

            var serviceIndexFile = source.Get("index.json");
            var serviceIndexJson = await serviceIndexFile.GetJson(log, token);

            serviceIndexJson["resources"] = new JArray();

            // Create sleet.settings.json
            await CreateSettingsAsync(source, feedSettings, log, now, serviceIndexJson, token);

            // Create catalog/index.json
            if (feedSettings.CatalogEnabled)
            {
                await CreateCatalogAsync(source, log, now, serviceIndexJson, token);
            }

            // Create autocomplete
            await CreateAutoCompleteAsync(source, log, now, serviceIndexJson, token);

            // Create search
            await CreateSearchAsync(source, log, now, serviceIndexJson, token);

            // Create package index
            await CreatePackageIndexAsync(context, serviceIndexJson);

            // Create index.html
            await CreateGalleryAsync(context, serviceIndexJson);

            // Additional entries
            AddServiceIndexEntry(source.BaseURI, "registration/", "RegistrationsBaseUrl/3.4.0", "Package registrations used for search and packages.config.", serviceIndexJson);
            AddServiceIndexEntry(source.BaseURI, "", "ReportAbuseUriTemplate/3.0.0", "Report abuse template.", serviceIndexJson);
            AddServiceIndexEntry(source.BaseURI, "flatcontainer/", "PackageBaseAddress/3.0.0", "Packages used by project.json", serviceIndexJson);
            AddServiceIndexEntry(source.BaseURI, "flatcontainer/{lower_id}/{lower_version}/readme", "ReadmeUriTemplate/6.13.0", "URI template used by NuGet Client to construct a URL for downloading a package's README.", serviceIndexJson);

            // Write the service index out
            await serviceIndexFile.Write(serviceIndexJson, log, token);

            // Save all
            exitCode &= await source.Commit(log, token);

            if (exitCode)
            {
                log.LogMinimal($"Successfully initialized {source.BaseURI.AbsoluteUri}");
            }
            else
            {
                log.LogError($"Failed to initialize {source.BaseURI.AbsoluteUri}");
            }

            return exitCode;
        }

        private static void AddServiceIndexEntry(Uri baseUri, string relativeFilePath, string type, string comment, JObject json)
        {
            var id = UriUtility.GetPath(baseUri, relativeFilePath);

            RemoveServiceIndexEntry(id, json);

            var array = (JArray?)json["resources"];

            array?.Add(GetServiceIndexEntry(baseUri, relativeFilePath, type, comment));
        }

        internal static JObject GetServiceIndexEntry(Uri baseUri, string relativeFilePath, string type, string comment)
        {
            var id = UriUtility.GetPath(baseUri, relativeFilePath);
            var url = id.AbsoluteUri;

            // Remove encoding for templates
            url = url.Replace("%7Blower_id%7D", "{lower_id}");
            url = url.Replace("%7Blower_version%7D", "{lower_version}");
            url = url.Replace("%7Bid%7D", "{id}");
            url = url.Replace("%7Bversion%7D", "{version}");

            var json = new JObject
            {
                ["@id"] = url,
                ["@type"] = type,
                ["comment"] = comment
            };

            return json;
        }

        private static void RemoveServiceIndexEntry(Uri id, JObject json)
        {
            var array = (JArray?)json["resources"];

            foreach (var item in array?.Where(e => id.Equals(((JObject)e).GetIdUri())) ?? Enumerable.Empty<JToken>())
            {
                array!.Remove(item);
            }
        }

        private static async Task<bool> CreateFromTemplateAsync(
            ISleetFileSystem source,
            ILogger log,
            DateTimeOffset now,
            string templatePath,
            string sourcePath,
            CancellationToken token)
        {
            var remoteFile = source.Get(sourcePath);

            if (!await remoteFile.Exists(log, token))
            {
                var json = await TemplateUtility.LoadTemplate(templatePath, now, source.BaseURI);
                await remoteFile.Write(JObject.Parse(json), log, token);

                return true;
            }

            return false;
        }

        private static async Task<bool> CreateCatalogAsync(ISleetFileSystem source, ILogger log, DateTimeOffset now, JObject serviceIndexJson, CancellationToken token)
        {
            AddServiceIndexEntry(source.BaseURI, "catalog/index.json", "Catalog/3.0.0", "Catalog service.", serviceIndexJson);

            return await CreateFromTemplateAsync(source, log, now, "CatalogIndex", "catalog/index.json", token);
        }

        private static async Task<bool> CreateAutoCompleteAsync(ISleetFileSystem source, ILogger log, DateTimeOffset now, JObject serviceIndexJson, CancellationToken token)
        {
            AddServiceIndexEntry(source.BaseURI, "autocomplete/query", "SearchAutocompleteService/3.0.0-beta", "Powershell autocomplete.", serviceIndexJson);

            return await CreateFromTemplateAsync(source, log, now, "AutoComplete", "autocomplete/query", token);
        }

        private static async Task<bool> CreateSearchAsync(ISleetFileSystem source, ILogger log, DateTimeOffset now, JObject serviceIndexJson, CancellationToken token)
        {
            AddServiceIndexEntry(source.BaseURI, "search/query", "SearchQueryService/3.0.0-beta", "Static package list in search result form.", serviceIndexJson);

            return await CreateFromTemplateAsync(source, log, now, "Search", "search/query", token);
        }

        private static async Task<bool> CreateServiceIndexAsync(ISleetFileSystem source, ILogger log, DateTimeOffset now, CancellationToken token)
        {
            return await CreateFromTemplateAsync(source, log, now, "ServiceIndex", "index.json", token);
        }

        private static async Task<bool> CreateSettingsAsync(ISleetFileSystem source, FeedSettings feedSettings, ILogger log, DateTimeOffset now, JObject serviceIndexJson, CancellationToken token)
        {
            AddServiceIndexEntry(source.BaseURI, "sleet.settings.json", "http://schema.emgarten.com/sleet#SettingsFile/1.0.0", "Sleet feed settings.", serviceIndexJson);

            // Create new file.
            var result = await CreateFromTemplateAsync(source, log, now, "Settings", "sleet.settings.json", token);

            // Write out the current settings.
            await FeedSettingsUtility.SaveSettings(source, feedSettings, log, token);

            return result;
        }

        private static async Task<bool> CreatePackageIndexAsync(SleetContext context, JObject serviceIndexJson)
        {
            var packageIndex = context.Source.Get("sleet.packageindex.json");

            AddServiceIndexEntry(context.Source.BaseURI, "sleet.packageindex.json", "http://schema.emgarten.com/sleet#PackageIndex/1.0.0", "Sleet package index.", serviceIndexJson);

            if (!await packageIndex.Exists(context.Log, context.Token))
            {
                var index = new PackageIndex(context);
                await index.InitAsync();

                return true;
            }

            return false;
        }

        /// <summary>
        /// Write the package gallery to the root of the feed.
        /// Returns true if the feed was modified.
        /// </summary>
        private static async Task<bool> CreateGalleryAsync(SleetContext context, JObject serviceIndexJson)
        {
            if (!context.SourceSettings.GalleryEnabled)
            {
                return false;
            }

            // Visual Studio uses this to link each package to its page in the gallery.
            GalleryUtility.SetPackageDetailsResource(context.Source.BaseURI, serviceIndexJson);

            // Init only creates the file. An existing file may be a custom page, so it is left alone.
            // Recreate deletes the feed first and writes a fresh copy, and 'sleet gallery update' replaces it.
            if (await GalleryUtility.GetGalleryFile(context.Source).Exists(context.Log, context.Token))
            {
                return false;
            }

            await GalleryUtility.WriteGalleryFileAsync(context);

            return true;
        }
    }
}

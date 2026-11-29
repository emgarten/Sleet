using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;

namespace Sleet
{
    /// <summary>
    /// Write and remove the package gallery, and the index.json resource that links packages to it.
    /// </summary>
    public static class GalleryUtility
    {
        /// <summary>
        /// index.json resource that NuGet clients use to link each package to its page in the gallery.
        /// </summary>
        public const string PackageDetailsType = "PackageDetailsUriTemplate/5.1.0";

        private const string PackageDetailsPath = InitCommand.GalleryFileName + "#package/{id}/{version}";

        private const string PackageDetailsComment = "URI template used by NuGet Client to construct a URL for viewing package details.";

        private const string TemplateName = "templateGallery.html";

        private const string SettingKey = "galleryenabled";

        /// <summary>
        /// index.html on the feed.
        /// </summary>
        public static ISleetFile GetGalleryFile(ISleetFileSystem source)
        {
            return source.Get(InitCommand.GalleryFileName);
        }

        /// <summary>
        /// Write the gallery from this version of Sleet to index.html, replacing the file if it exists.
        /// </summary>
        public static async Task WriteGalleryFileAsync(SleetContext context)
        {
            var html = await TemplateUtility.LoadTemplateFile(TemplateName, context.OperationStart, context.Source.BaseURI);

            await GetGalleryFile(context.Source).Write(new MemoryStream(Encoding.UTF8.GetBytes(html)), context.Log, context.Token);
        }

        /// <summary>
        /// Add the resource that links packages to the gallery to index.json, or replace it if it is different.
        /// Returns true if the json changed.
        /// </summary>
        public static bool SetPackageDetailsResource(Uri baseUri, JObject serviceIndex)
        {
            var expected = InitCommand.GetServiceIndexEntry(baseUri, PackageDetailsPath, PackageDetailsType, PackageDetailsComment);

            if (serviceIndex["resources"] is not JArray resources)
            {
                resources = new JArray();
                serviceIndex["resources"] = resources;
            }

            // Match on the type, Uri equality ignores the #package/ fragment of the @id.
            var existing = GetPackageDetailsResources(resources);

            if (existing.Count == 1 && JToken.DeepEquals(existing[0], expected))
            {
                return false;
            }

            if (existing.Count == 0)
            {
                resources.Add(expected);
            }
            else
            {
                // Keep the position of the first entry
                existing[0].Replace(expected);

                foreach (var duplicate in existing.Skip(1))
                {
                    duplicate.Remove();
                }
            }

            return true;
        }

        /// <summary>
        /// Remove the resources that link packages to the gallery from index.json.
        /// Returns true if the json changed.
        /// </summary>
        public static bool RemovePackageDetailsResources(JObject serviceIndex)
        {
            if (serviceIndex["resources"] is not JArray resources)
            {
                return false;
            }

            var existing = GetPackageDetailsResources(resources);

            foreach (var entry in existing)
            {
                entry.Remove();
            }

            return existing.Count > 0;
        }

        /// <summary>
        /// Set galleryenabled in sleet.settings.json, without changing the other settings.
        /// Returns true if the value changed.
        /// </summary>
        public static async Task<bool> SetGalleryEnabledAsync(ISleetFileSystem source, bool enabled, ILogger log, CancellationToken token)
        {
            var file = FeedSettingsUtility.GetSettingsFileFromFeed(source);
            var json = await file.GetJson(log, token);
            var settings = FeedSettingsUtility.GetSettings(json);
            var value = enabled ? "true" : "false";

            // A feed without the setting has the gallery on by default. Write it anyway, so the value
            // is explicit and recreate keeps the gallery in the same state.
            if (settings.TryGetValue(SettingKey, out var current) && StringComparer.OrdinalIgnoreCase.Equals(current, value))
            {
                return false;
            }

            settings[SettingKey] = value;
            FeedSettingsUtility.Set(json, settings);

            await file.Write(json, log, token);

            return true;
        }

        private static List<JToken> GetPackageDetailsResources(JArray resources)
        {
            return resources
                .Where(e => e is JObject && StringComparer.Ordinal.Equals(e["@type"]?.ToString(), PackageDetailsType))
                .ToList();
        }
    }
}

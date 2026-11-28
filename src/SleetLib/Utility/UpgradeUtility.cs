using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Versioning;

namespace Sleet
{
    public static class UpgradeUtility
    {
        /// <summary>
        /// Service index resources added by the removed symbols server.
        /// </summary>
        private static readonly HashSet<string> SymbolsServerResourceTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "http://schema.emgarten.com/sleet#SymbolsServer/1.0.0",
            "http://schema.emgarten.com/sleet#SymbolsPackageIndex/1.0.0"
        };

        /// <summary>
        /// Currently supported capabilities. New optional features can be added here if they need to block older clients.
        /// This is an alternative to blocking all older versions of Sleet from a feed with requiredVersion.
        /// </summary>
        public static List<FeedCapability> SupportedFeedCapabilities = new List<FeedCapability>()
        {
            FeedCapability.Parse("schema:1.0.0")
        };


        /// <summary>
        /// Read the assembly version.
        /// </summary>
        public static async Task<FeedRequirements> GetFeedRequirementsAsync(ISleetFileSystem fileSystem, ILogger log, CancellationToken token)
        {
            var requirements = new FeedRequirements();

            // Read feed index.json data
            var indexPath = fileSystem.Get("index.json");
            var json = await indexPath.GetJson(log, token);

            var sleetVersion = json.GetValue("sleet:version")?.ToString();
            if (!string.IsNullOrEmpty(sleetVersion))
            {
                if (!SemanticVersion.TryParse(sleetVersion, out var version))
                {
                    throw new InvalidOperationException("Invalid sleet:version in index.json");
                }

                requirements.CreatorSleetVersion = version;
            }

            var requiredVersion = json.GetValue("sleet:requiredVersion")?.ToString();
            if (!string.IsNullOrEmpty(requiredVersion))
            {
                if (!VersionRange.TryParse(requiredVersion, out var range))
                {
                    throw new InvalidOperationException("Invalid sleet:requiredVersion in index.json");
                }

                requirements.RequiredVersion = range;
            }

            var requiredCaps = json.GetValue("sleet:capabilities")?.ToString();
            if (!string.IsNullOrEmpty(requiredCaps))
            {
                // Space delimited list of caps
                foreach (var s in requiredCaps.Split([' '], StringSplitOptions.RemoveEmptyEntries))
                {
                    requirements.RequiredCapabilities.Add(FeedCapability.Parse(s));
                }
            }

            return requirements;
        }

        /// <summary>
        /// Throw if the tool versions does not match the feed.
        /// </summary>
        public static Task EnsureCompatibility(ISleetFileSystem fileSystem, ILogger log, CancellationToken token)
        {
            return EnsureCompatibility(fileSystem, allowOlderFeed: false, log: log, token: token);
        }

        /// <summary>
        /// Throw if the tool versions does not match the feed.
        /// allowOlderFeed allows feeds that need to be upgraded, recreate uses it to upgrade them.
        /// </summary>
        public static async Task EnsureCompatibility(ISleetFileSystem fileSystem, bool allowOlderFeed, ILogger log, CancellationToken token)
        {
            var requirements = await GetFeedRequirementsAsync(fileSystem, log, token);
            AddDefaultCapabilities(requirements);

            var originalVersion = AssemblyVersionHelper.GetVersion();
            var assemblyVersion = new NuGetVersion(originalVersion.Major, originalVersion.Minor, originalVersion.Patch);

            // Check if a newer client is needed for the feed
            if (!requirements.RequiredVersion.Satisfies(assemblyVersion))
            {
                throw new InvalidOperationException($"{fileSystem.BaseURI} requires Sleet version: {requirements.RequiredVersion.PrettyPrint()}  Upgrade your Sleet client to work with this feed.");
            }

            var compareResult = CompareCapabilities(SupportedFeedCapabilities, requirements.RequiredCapabilities);
            if (compareResult < 0)
            {
                throw new InvalidOperationException($"{fileSystem.BaseURI} requires a newer version of Sleet. Upgrade your Sleet client to work with this feed.");
            }
            else if (compareResult > 0 && !allowOlderFeed)
            {
                throw new InvalidOperationException($"{fileSystem.BaseURI} uses an older version of Sleet: {requirements.CreatorSleetVersion.ToNormalizedString()}. Upgrade the feed to {assemblyVersion} by running 'sleet recreate' against this feed.");
            }

            await WarnIfSymbolsServerEnabled(fileSystem, log, token);
        }

        /// <summary>
        /// Symbols server support was removed. Feeds created with it keep working, but the symbols files are no longer updated.
        /// </summary>
        private static async Task WarnIfSymbolsServerEnabled(ISleetFileSystem fileSystem, ILogger log, CancellationToken token)
        {
            var json = await fileSystem.Get("index.json").GetJson(log, token);
            var resources = json["resources"] as JArray ?? new JArray();

            if (resources.OfType<JObject>().Any(e => SymbolsServerResourceTypes.Contains(e["@type"]?.ToString() ?? string.Empty)))
            {
                log.LogWarning("This feed has the symbol server enabled. Sleet no longer supports the symbol server and files under symbols/ are no longer updated. Run 'sleet recreate' to remove it from the feed. See: https://github.com/emgarten/Sleet/blob/main/doc/symbol-server.md");
            }
        }

        /// <summary>
        /// -1 if the client needs to upgrade (supported caps are lower)
        /// 0 if the client and feed can work together.
        /// 1 if the feed requires an upgrade due to being incompatible with the newer client
        /// A client upgrade wins over a feed upgrade, since upgrading the feed can't fix it.
        /// </summary>
        private static int CompareCapabilities(List<FeedCapability> supportedCaps, List<FeedCapability> requiredCaps)
        {
            var result = 0;

            foreach (var cap in requiredCaps)
            {
                var supportedCap = supportedCaps.FirstOrDefault(e => StringComparer.OrdinalIgnoreCase.Equals(e.Name, cap.Name));

                if (supportedCap == null)
                {
                    // The feed is newer
                    return -1;
                }

                // Versions must be an exact match
                var capResult = VersionComparer.Compare(supportedCap.Version, cap.Version, VersionComparison.Version);

                if (capResult < 0)
                {
                    return -1;
                }

                if (capResult > 0)
                {
                    result = 1;
                }
            }

            return result;
        }

        /// <summary>
        /// Add default capabilities if none are provided.
        /// </summary>
        public static void AddDefaultCapabilities(FeedRequirements requirements)
        {
            // Infer default schema from Sleet 2.2.x if none is provided.
            if (requirements.RequiredCapabilities.Count < 1)
            {
                if (requirements.CreatorSleetVersion < new SemanticVersion(2, 2, 0))
                {
                    requirements.RequiredCapabilities.Add(FeedCapability.Parse("schema:0.1.0"));
                }
                else
                {
                    requirements.RequiredCapabilities.Add(FeedCapability.Parse("schema:1.0.0"));
                }
            }
        }
    }
}

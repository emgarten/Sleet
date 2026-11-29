using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;

namespace Sleet
{
    /// <summary>
    /// --unset
    /// --unset-all
    /// --get
    /// --get-all
    /// --set
    /// </summary>
    public static class FeedSettingsCommand
    {
        public static async Task<bool> RunAsync(
            LocalSettings settings,
            ISleetFileSystem source,
            bool unsetAll,
            bool getAll,
            IEnumerable<string> getSettings,
            IEnumerable<string> unsetSettings,
            IEnumerable<string> setSettings,
            ILogger log,
            CancellationToken token)
        {
            // Copy the --set values, since they are read twice: checked here and applied below
            var setInputs = setSettings.ToList();

            // Check the settings before the feed is read or changed
            FeedSettingsUtility.ParseAndValidateSettingValues(setInputs);

            log.LogInformation($"Reading feed {source.BaseURI.AbsoluteUri}");

            // Check if already initialized
            using (var feedLock = await SourceUtility.VerifyInitAndLock(settings, source, "Feed settings", log, token))
            {
                // Validate source
                await UpgradeUtility.EnsureCompatibility(source, log, token);

                // Get sleet.settings.json
                var sourceSettings = await FeedSettingsUtility.GetSettingsOrDefault(source, log, token);

                // Settings context used for all operations
                var context = new SleetContext()
                {
                    LocalSettings = settings,
                    SourceSettings = sourceSettings,
                    Log = log,
                    Source = source,
                    Token = token
                };

                return await ApplySettingsAsync(context, unsetAll, getAll, getSettings, unsetSettings, setInputs);
            }
        }

        public static async Task<bool> ApplySettingsAsync(
            SleetContext context,
            bool unsetAll,
            bool getAll,
            IEnumerable<string> getSettings,
            IEnumerable<string> unsetSettings,
            IEnumerable<string> setSettings)
        {
            var log = context.Log;
            var token = context.Token;
            var source = context.Source;

            var settingHandlers = FeedSettingsUtility.GetSettingHandlers(context);
            var feedSettings = FeedSettingsUtility.GetSettingsFileFromFeed(source);
            var feedSettingsJson = await feedSettings.GetJson(log, CancellationToken.None);

            var settings = FeedSettingsUtility.GetSettings(feedSettingsJson);
            var settingsBefore = new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase);

            var getKeys = new SortedSet<string>(getSettings, StringComparer.OrdinalIgnoreCase);
            var setKeys = new SortedSet<string>(setSettings, StringComparer.OrdinalIgnoreCase);
            var unsetKeys = new SortedSet<string>(unsetSettings, StringComparer.OrdinalIgnoreCase);

            if ((getKeys.Count + setKeys.Count + unsetKeys.Count) == 0 && !unsetAll && !getAll)
            {
                throw new ArgumentException("No arguments specified.");
            }

            if (getAll)
            {
                getKeys.UnionWith(settings.Keys);
            }

            if (unsetAll)
            {
                unsetKeys.UnionWith(settings.Keys);
            }

            if (getKeys.Count > 0 && (setKeys.Count + unsetKeys.Count) > 0)
            {
                throw new ArgumentException("Invalid combination of arguments. Get may not be combined with set or unset.");
            }

            // Get and unset take any key, so that keys Sleet doesn't read, such as a misspelled key saved by an older version, can be removed.
            var setValues = FeedSettingsUtility.ParseAndValidateSettingValues(setKeys);

            // Get
            foreach (var key in getKeys)
            {
                if (!settings.TryGetValue(key, out var value))
                {
                    value = "not found!";
                }

                log.LogMinimal($"{key} : {value}");
            }

            // Unset
            foreach (var key in unsetKeys)
            {
                if (settings.Remove(key))
                {
                    // Allow handlers to perform additional work
                    if (settingHandlers.TryGetValue(key, out var handler))
                    {
                        await handler.UnSet();
                    }
                }
            }

            // Set
            foreach (var pair in setValues)
            {
                settings[pair.Key] = pair.Value;

                // Allow handlers to perform additional work
                if (settingHandlers.TryGetValue(pair.Key, out var handler))
                {
                    await handler.SetValue(pair.Value);
                }
            }

            if (setKeys.Count > 0 || unsetKeys.Count > 0)
            {
                FeedSettingsUtility.Set(feedSettingsJson, settings);

                log.LogMinimal($"Updating settings");

                await feedSettings.Write(feedSettingsJson, log, token);

                // Save all
                log.LogInformation($"Committing changes to {source.BaseURI.AbsoluteUri}");

                var success = await source.Commit(log, token);

                var recreateKeys = GetChangesThatNeedRecreate(settingsBefore, settings);

                if (success && recreateKeys.Count > 0)
                {
                    log.LogMinimal($"Run 'recreate' to rebuild the feed with the new settings: {string.Join(", ", recreateKeys)}");
                }

                var galleryReminder = GetGalleryReminder(settingsBefore, settings);

                if (success && galleryReminder != null)
                {
                    log.LogMinimal(galleryReminder);
                }

                return success;
            }

            return true;
        }

        /// <summary>
        /// Keys of the changed settings that only apply to the existing feed after it is recreated.
        /// </summary>
        private static List<string> GetChangesThatNeedRecreate(Dictionary<string, string> before, IDictionary<string, string> after)
        {
            var oldSettings = FeedSettingsUtility.LoadSettings(before);
            var newSettings = FeedSettingsUtility.LoadSettings(after);
            var keys = new List<string>();

            // Push updates badges once they are on, recreate adds them for the packages already on the feed.
            if (!oldSettings.BadgesEnabled && newSettings.BadgesEnabled)
            {
                keys.Add("badgesenabled");
            }

            // Only init and recreate add or remove the catalog.
            if (oldSettings.CatalogEnabled != newSettings.CatalogEnabled)
            {
                keys.Add("catalogenabled");
            }

            return keys;
        }

        /// <summary>
        /// The gallery command that applies a changed galleryenabled setting to the existing feed, or null if it didn't change.
        /// </summary>
        private static string? GetGalleryReminder(Dictionary<string, string> before, IDictionary<string, string> after)
        {
            var oldSettings = FeedSettingsUtility.LoadSettings(before);
            var newSettings = FeedSettingsUtility.LoadSettings(after);

            // Feeds created before the gallery was added don't have it, or the setting, which defaults to true.
            var changed = oldSettings.GalleryEnabled != newSettings.GalleryEnabled
                || (!before.ContainsKey("galleryenabled") && after.ContainsKey("galleryenabled"));

            if (!changed)
            {
                return null;
            }

            return newSettings.GalleryEnabled
                ? "Run 'sleet gallery update' to add the gallery to the feed."
                : "Run 'sleet gallery remove' to remove the gallery from the feed.";
        }
    }
}

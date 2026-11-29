using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;

namespace Sleet
{
    public static class GalleryUpdateCommand
    {
        /// <summary>
        /// Lock the feed, replace index.html with the package gallery from this version of Sleet,
        /// and turn on galleryenabled.
        /// </summary>
        public static async Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, ILogger log, CancellationToken token)
        {
            log.LogInformation($"Reading feed {source.BaseURI.AbsoluteUri}");

            // Check if already initialized
            using (var feedLock = await SourceUtility.VerifyInitAndLock(settings, source, "Gallery update", log, token))
            {
                // Validate source, the gallery and its index.json entry use the base URI of the feed
                await SourceUtility.ValidateFeedForClient(source, log, token);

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

                var galleryUrl = GalleryUtility.GetGalleryFile(source).EntityUri.AbsoluteUri;

                // Replace the file even if it is a custom page
                log.LogInformation($"Writing {galleryUrl} from Sleet {AssemblyVersionHelper.GetVersion().ToFullVersionString()}");

                await GalleryUtility.WriteGalleryFileAsync(context);

                // Visual Studio uses this to link each package to its page in the gallery.
                var serviceIndexFile = source.Get("index.json");
                var serviceIndexJson = await serviceIndexFile.GetJson(log, token);

                if (GalleryUtility.SetPackageDetailsResource(source.BaseURI, serviceIndexJson))
                {
                    log.LogInformation($"Adding the package details link to {serviceIndexFile.EntityUri.AbsoluteUri}");

                    await serviceIndexFile.Write(serviceIndexJson, log, token);
                }

                // Keep the setting in sync, so that recreate keeps the gallery
                if (await GalleryUtility.SetGalleryEnabledAsync(source, enabled: true, log, token))
                {
                    log.LogInformation("Setting galleryenabled:true");
                }

                // Save all
                log.LogInformation($"Committing changes to {source.BaseURI.AbsoluteUri}");

                var success = await source.Commit(log, token);

                if (success)
                {
                    log.LogMinimal($"Successfully updated the package gallery: {galleryUrl}");
                }
                else
                {
                    log.LogError("Failed to update the package gallery.");
                }

                return success;
            }
        }
    }
}

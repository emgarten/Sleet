using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;

namespace Sleet
{
    public static class GalleryRemoveCommand
    {
        /// <summary>
        /// Lock the feed, delete index.html and its index.json entry, and turn off galleryenabled.
        /// </summary>
        public static async Task<bool> RunAsync(LocalSettings settings, ISleetFileSystem source, ILogger log, CancellationToken token)
        {
            var hasChanges = false;

            log.LogInformation($"Reading feed {source.BaseURI.AbsoluteUri}");

            // Check if already initialized
            using (var feedLock = await SourceUtility.VerifyInitAndLock(settings, source, "Gallery remove", log, token))
            {
                // Validate source
                await UpgradeUtility.EnsureCompatibility(source, log, token);

                // Delete the file even if it is a custom page
                var galleryFile = GalleryUtility.GetGalleryFile(source);

                if (await galleryFile.Exists(log, token))
                {
                    log.LogInformation($"Removing {galleryFile.EntityUri.AbsoluteUri}");

                    galleryFile.Delete(log, token);
                    hasChanges = true;
                }

                var serviceIndexFile = source.Get("index.json");
                var serviceIndexJson = await serviceIndexFile.GetJson(log, token);

                if (GalleryUtility.RemovePackageDetailsResources(serviceIndexJson))
                {
                    log.LogInformation($"Removing the package details link from {serviceIndexFile.EntityUri.AbsoluteUri}");

                    await serviceIndexFile.Write(serviceIndexJson, log, token);
                    hasChanges = true;
                }

                // Write false even when the setting is missing, it defaults to true and recreate would add the gallery back
                if (await GalleryUtility.SetGalleryEnabledAsync(source, enabled: false, log, token))
                {
                    log.LogInformation("Setting galleryenabled:false");

                    hasChanges = true;
                }

                if (!hasChanges)
                {
                    log.LogMinimal("The feed doesn't have a package gallery. No changes were made.");

                    return true;
                }

                // Save all
                log.LogInformation($"Committing changes to {source.BaseURI.AbsoluteUri}");

                var success = await source.Commit(log, token);

                if (success)
                {
                    log.LogMinimal("Successfully removed the package gallery.");
                }
                else
                {
                    log.LogError("Failed to remove the package gallery.");
                }

                return success;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class GalleryCommandTests
    {
        private const string PackageDetailsType = "PackageDetailsUriTemplate/5.1.0";

        private static readonly Uri BaseUri = UriUtility.CreateUri("https://example.com/feed/");

        [Fact]
        public async Task GivenACustomIndexHtmlVerifyGalleryUpdateReplacesIt()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;
                var galleryPath = Path.Combine(target.Root, "index.html");

                var success = await RunAsync(target.Root, fileSystem => InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log, token));
                File.WriteAllText(galleryPath, "<html><body>custom</body></html>");

                // Act
                success &= await RunAsync(target.Root, fileSystem => GalleryUpdateCommand.RunAsync(settings, fileSystem, log, token));

                // Assert
                success.Should().BeTrue();
                log.GetMessages().Should().Contain("Successfully updated the package gallery: https://example.com/feed/index.html");

                var html = File.ReadAllText(galleryPath);
                html.Should().Contain("sleet.packageindex.json");
                html.Should().NotContain("<body>custom</body>");
                html.Should().NotContain("$SLEETVERSION$");
            }
        }

        [Fact]
        public async Task GivenAFeedWithoutTheGalleryVerifyGalleryUpdateAddsIt()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;

                var success = await RunAsync(target.Root, fileSystem => InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, new[] { "galleryenabled:false" }, log, token));
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeFalse();

                // Act
                // The second run must not add another index.json entry.
                success &= await RunAsync(target.Root, fileSystem => GalleryUpdateCommand.RunAsync(settings, fileSystem, log, token));
                success &= await RunAsync(target.Root, fileSystem => GalleryUpdateCommand.RunAsync(settings, fileSystem, log, token));

                // Assert
                success.Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeTrue();
                GetFeedSettings(target.Root)["galleryenabled"].Should().Be("true");

                // NuGet fills in the template by replacing the literal {id} and {version}
                // placeholders, so they must not be percent encoded.
                GetResources(target.Root).Should().ContainSingle(e => e["@type"].ToString() == PackageDetailsType)
                    .Which["@id"].ToString().Should().Be("https://example.com/feed/index.html#package/{id}/{version}");
            }
        }

        [Fact]
        public async Task GivenASettingUnknownToThisVersionVerifyGalleryUpdateKeepsIt()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;
                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");

                var success = await RunAsync(target.Root, fileSystem => InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, new[] { "galleryenabled:false", "badgesenabled:true" }, log, token));

                // A newer version of Sleet may add settings that this version doesn't know.
                var settingsJson = JObject.Parse(File.ReadAllText(settingsPath));
                var feedSettings = FeedSettingsUtility.GetSettings(settingsJson);
                feedSettings["futuresetting"] = "value";
                FeedSettingsUtility.Set(settingsJson, feedSettings);
                File.WriteAllText(settingsPath, settingsJson.ToString());

                var expected = new Dictionary<string, string>(feedSettings) { ["galleryenabled"] = "true" };

                // Act
                success &= await RunAsync(target.Root, fileSystem => GalleryUpdateCommand.RunAsync(settings, fileSystem, log, token));

                // Assert
                success.Should().BeTrue();
                GetFeedSettings(target.Root).Should().BeEquivalentTo(expected);
            }
        }

        [Fact]
        public void GivenAStaleAndADuplicatePackageDetailsEntryVerifyOnlyTheCurrentEntryIsKept()
        {
            // Arrange
            var currentId = "https://example.com/feed/index.html#package/{id}/{version}";
            var packageIndexId = "https://example.com/feed/sleet.packageindex.json";

            var serviceIndex = new JObject
            {
                ["resources"] = new JArray
                {
                    new JObject { ["@id"] = "https://old.example.com/index.html#package/{id}/{version}", ["@type"] = PackageDetailsType },
                    new JObject { ["@id"] = packageIndexId, ["@type"] = "http://schema.emgarten.com/sleet#PackageIndex/1.0.0" },
                    new JObject { ["@id"] = currentId, ["@type"] = PackageDetailsType }
                }
            };

            // Act
            var changed = GalleryUtility.SetPackageDetailsResource(BaseUri, serviceIndex);
            var changedAgain = GalleryUtility.SetPackageDetailsResource(BaseUri, serviceIndex);

            // Assert
            changed.Should().BeTrue();
            changedAgain.Should().BeFalse();

            // The entry keeps the position of the first match.
            serviceIndex["resources"].Select(e => e["@id"].ToString()).Should().Equal(currentId, packageIndexId);
        }

        [Fact]
        public async Task GivenAFeedWithTheGalleryVerifyGalleryRemoveDeletesIt()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;

                var success = await RunAsync(target.Root, fileSystem => InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log, token));

                // Without the setting the gallery is on by default.
                success &= await RunAsync(target.Root, fileSystem => FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new[] { "galleryenabled" },
                    setSettings: new string[] { },
                    log: log,
                    token: token));

                // Act
                success &= await RunAsync(target.Root, fileSystem => GalleryRemoveCommand.RunAsync(settings, fileSystem, log, token));

                // Assert
                success.Should().BeTrue();
                log.GetMessages().Should().Contain("Successfully removed the package gallery.");
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeFalse();
                GetResources(target.Root).Should().NotContain(e => e["@type"].ToString() == PackageDetailsType);

                // Recreate would add the gallery back if the setting was left unset.
                GetFeedSettings(target.Root)["galleryenabled"].Should().Be("false");
            }
        }

        [Fact]
        public async Task GivenAFeedWithoutTheGalleryVerifyGalleryRemoveMakesNoChanges()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;

                var success = await RunAsync(target.Root, fileSystem => InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, new[] { "galleryenabled:false" }, log, token));
                var before = GetFeedFiles(target.Root);

                // Act
                success &= await RunAsync(target.Root, fileSystem => GalleryRemoveCommand.RunAsync(settings, fileSystem, log, token));

                // Assert
                success.Should().BeTrue();
                log.GetMessages().Should().Contain("The feed doesn't have a package gallery. No changes were made.");
                GetFeedFiles(target.Root).Should().BeEquivalentTo(before);
            }
        }

        // Each command reads the feed with a new cache, the same as separate runs of sleet.
        private static async Task<bool> RunAsync(string root, Func<ISleetFileSystem, Task<bool>> command)
        {
            using (var cache = new LocalCache())
            {
                return await command(new PhysicalFileSystem(cache, UriUtility.CreateUri(root), BaseUri));
            }
        }

        private static IDictionary<string, string> GetFeedSettings(string root)
        {
            return FeedSettingsUtility.GetSettings(JObject.Parse(File.ReadAllText(Path.Combine(root, "sleet.settings.json"))));
        }

        private static IEnumerable<JObject> GetResources(string root)
        {
            return ((JArray)JObject.Parse(File.ReadAllText(Path.Combine(root, "index.json")))["resources"]).Cast<JObject>();
        }

        private static Dictionary<string, string> GetFeedFiles(string root)
        {
            return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(root, path), File.ReadAllText);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class FeedSettingsCommandTests
    {
        [Fact]
        public async Task GivenThatTheFeedIsNotInitializedVerifySettingsFails()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                Func<Task> action = async () => await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                await action.Should().ThrowAsync<InvalidOperationException>("the feed is not initialized");
            }
        }

        [Fact]
        public async Task GivenBothGetAndSetArePassedVerifyFailure()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                Func<Task> action = async () => await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                await action.Should().ThrowAsync<ArgumentException>().WithMessage("Invalid combination of arguments. Get may not be combined with set or unset.");
            }
        }

        [Fact]
        public async Task GivenInvalidSettingFormatVerifyFailure()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                Func<Task> action = async () => await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "blah" },
                    log: log,
                    token: context.Token);

                await action.Should().ThrowAsync<ArgumentException>("invalid format");
            }
        }

        [Fact]
        public async Task GivenAnEmptyFeedVerifyGetSettingsSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().NotContain("Run 'recreate'");
            }
        }

        [Fact]
        public async Task GivenSettingsAddedVerifyGetReturnsThem()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "catalogenabled:false", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().Contain("catalogenabled : false");
                log.GetMessages().Should().Contain("catalogpagesize : 5");
            }
        }

        [Fact]
        public async Task GivenDuplicateSetsVerifyFailure()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                Func<Task> action = async () => await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "catalogpagesize:1", "catalogpagesize:2" },
                    log: log,
                    token: context.Token);

                await action.Should().ThrowAsync<ArgumentException>().WithMessage("Duplicate values for 'catalogpagesize'. This value may only be set once.");
            }
        }

        [Fact]
        public async Task GivenSettingsAddedVerifySingleGetReturnsJustOne()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "catalogenabled:false", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { "catalogpagesize" },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().NotContain("catalogenabled : false");
                log.GetMessages().Should().Contain("catalogpagesize : 5");
            }
        }

        [Fact]
        public async Task GivenRequestForAMissingSettingVerifyNotFoundShown()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "retentionmaxstableversions:2", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { "c" },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().Contain("c : not found!");
            }
        }

        [Fact]
        public async Task GivenSettingsAddedVerifySingleUnsetClearsValue()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "retentionmaxstableversions:2", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { "retentionmaxstableversions" },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().NotContain("retentionmaxstableversions : 2");
                log.GetMessages().Should().Contain("catalogpagesize : 5");
            }
        }

        [Fact]
        public async Task GivenSettingsAddedVerifySingleUnsetAllClearsValues()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "retentionmaxstableversions:2", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: true,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().NotContain("retentionmaxstableversions : 2");
                log.GetMessages().Should().NotContain("catalogpagesize : 5");
            }
        }

        [Fact]
        public async Task GivenSetAndUnsetCombinedVerifyResult()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var context = new SleetContext()
                {
                    Token = CancellationToken.None,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem,
                    SourceSettings = new FeedSettings()
                };

                var success = await InitCommand.RunAsync(settings, fileSystem, log);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { "retentionmaxstableversions:2", "catalogpagesize:5" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { "retentionmaxstableversions" },
                    setSettings: new string[] { "retentionmaxprereleaseversions:3" },
                    log: log,
                    token: context.Token);

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: log,
                    token: context.Token);

                success.Should().BeTrue();
                log.GetMessages().Should().NotContain("retentionmaxstableversions : 2");
                log.GetMessages().Should().Contain("catalogpagesize : 5");
                log.GetMessages().Should().Contain("retentionmaxprereleaseversions : 3");
            }
        }

        [Theory]
        [InlineData("catalogenabeld:true", "Unknown feed setting 'catalogenabeld'. Use one of: *")]
        [InlineData("catalogenabled:yes", "Invalid value 'yes' for 'catalogenabled'. Use true or false.")]
        public async Task GivenAnInvalidSetVerifyTheSettingsAreNotChanged(string setting, string expectedMessage)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: TestContext.Current.CancellationToken);
                var settingsBefore = File.ReadAllText(settingsPath);

                // Act
                Func<Task> action = async () => await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new[] { "catalogpagesize:5", setting },
                    log: log,
                    token: TestContext.Current.CancellationToken);

                // Assert
                success.Should().BeTrue();
                await action.Should().ThrowAsync<ArgumentException>().WithMessage(expectedMessage);
                File.ReadAllText(settingsPath).Should().Be(settingsBefore);
            }
        }

        [Fact]
        public async Task GivenSetValuesThatCanOnlyBeReadOnceVerifyTheyAreSaved()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;
                var queue = new Queue<string>(new[] { "catalogpagesize:5" });

                // Like a stream, the values are gone once they are read
                IEnumerable<string> ReadOnce()
                {
                    while (queue.Count > 0)
                    {
                        yield return queue.Dequeue();
                    }
                }

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: token);

                // Act
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: ReadOnce(),
                    log: log,
                    token: token);

                // Assert
                success.Should().BeTrue();
                (await FeedSettingsUtility.GetSettingsOrDefault(fileSystem2, log, token)).CatalogPageSize.Should().Be(5);
            }
        }

        [Fact]
        public async Task GivenAnUnknownSettingOnTheFeedVerifyUnsetRemovesIt()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                var token = TestContext.Current.CancellationToken;

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: token);

                // Older versions saved any key passed to --set
                var settingsFile = FeedSettingsUtility.GetSettingsFileFromFeed(fileSystem);
                var settingsJson = await settingsFile.GetJson(log, token);
                var values = FeedSettingsUtility.GetSettings(settingsJson);
                values["catalogenabeld"] = "true";
                FeedSettingsUtility.Set(settingsJson, values);
                await settingsFile.Write(settingsJson, log, token);
                success &= await fileSystem.Commit(log, token);

                File.ReadAllText(Path.Combine(target.Root, "sleet.settings.json")).Should().Contain("catalogenabeld");

                // Act
                var unsetLog = new TestLogger();

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new[] { "catalogenabeld" },
                    setSettings: new string[] { },
                    log: unsetLog,
                    token: token);

                var getLog = new TestLogger();

                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem2,
                    unsetAll: false,
                    getAll: true,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new string[] { },
                    log: getLog,
                    token: token);

                // Assert
                success.Should().BeTrue();
                unsetLog.GetMessages().Should().NotContain("Run 'recreate'");
                getLog.GetMessages().Should().NotContain("catalogenabeld");
                getLog.GetMessages().Should().Contain("catalogenabled : false");
            }
        }

        [Theory]
        [InlineData(new string[] { }, new[] { "catalogenabled:true" }, new string[] { }, "catalogenabled")]
        [InlineData(new string[] { }, new[] { "badgesenabled:true", "catalogpagesize:5", "galleryenabled:false" }, new string[] { }, "badgesenabled")]
        [InlineData(new[] { "catalogenabled:true" }, new string[] { }, new[] { "catalogenabled" }, "catalogenabled")]
        public async Task GivenAChangeThatNeedsRecreateVerifyTheReminderNamesTheSettings(string[] initSettings, string[] setSettings, string[] unsetSettings, string expectedKeys)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var initLog = new TestLogger();
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, initSettings, initLog, TestContext.Current.CancellationToken);

                // Act
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: unsetSettings,
                    setSettings: setSettings,
                    log: log,
                    token: TestContext.Current.CancellationToken);

                // Assert
                success.Should().BeTrue();
                GetLines(log).Should().Contain($"Run 'recreate' to rebuild the feed with the new settings: {expectedKeys}");
            }
        }

        [Fact]
        public async Task GivenAFeedWithoutTheGallerySettingVerifySettingItShowsTheReminder()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var initLog = new TestLogger();
                var unsetLog = new TestLogger();
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: initLog, token: TestContext.Current.CancellationToken);

                // Feeds created before the gallery was added don't have the setting
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new[] { "galleryenabled" },
                    setSettings: new string[] { },
                    log: unsetLog,
                    token: TestContext.Current.CancellationToken);

                // Act
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: new[] { "galleryenabled:true" },
                    log: log,
                    token: TestContext.Current.CancellationToken);

                // Assert
                success.Should().BeTrue();
                unsetLog.GetMessages().Should().NotContain("Run '");
                GetLines(log).Should().Contain("Run 'sleet gallery update' to add the gallery to the feed.");
                log.GetMessages().Should().NotContain("Run 'recreate'");
            }
        }

        [Theory]
        [InlineData(new string[] { }, new[] { "galleryenabled:false" }, new string[] { }, "Run 'sleet gallery remove' to remove the gallery from the feed.")]
        [InlineData(new[] { "galleryenabled:false" }, new[] { "galleryenabled:true" }, new string[] { }, "Run 'sleet gallery update' to add the gallery to the feed.")]
        [InlineData(new[] { "galleryenabled:false" }, new string[] { }, new[] { "galleryenabled" }, "Run 'sleet gallery update' to add the gallery to the feed.")]
        public async Task GivenAGallerySettingChangeVerifyTheReminderNamesTheGalleryCommand(string[] initSettings, string[] setSettings, string[] unsetSettings, string expectedReminder)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var initLog = new TestLogger();
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, initSettings, initLog, TestContext.Current.CancellationToken);

                // Act
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: unsetSettings,
                    setSettings: setSettings,
                    log: log,
                    token: TestContext.Current.CancellationToken);

                // Assert
                success.Should().BeTrue();
                GetLines(log).Should().Contain(expectedReminder);
                log.GetMessages().Should().NotContain("Run 'recreate'");
            }
        }

        [Theory]
        [InlineData(new string[] { }, new[] { "catalogpagesize:5" })]
        [InlineData(new string[] { }, new[] { "externalsearch:https://example.org/search/query" })]
        [InlineData(new string[] { }, new[] { "catalogenabled:false" })]
        [InlineData(new string[] { }, new[] { "galleryenabled:true" })]
        [InlineData(new[] { "badgesenabled:true" }, new[] { "badgesenabled:false" })]
        public async Task GivenAChangeThatDoesNotNeedRecreateVerifyNoReminder(string[] initSettings, string[] setSettings)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var initLog = new TestLogger();
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, initSettings, initLog, TestContext.Current.CancellationToken);

                // Act
                success &= await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new string[] { },
                    setSettings: setSettings,
                    log: log,
                    token: TestContext.Current.CancellationToken);

                // Assert
                success.Should().BeTrue();
                log.GetMessages().Should().Contain("Updating settings");
                log.GetMessages().Should().NotContain("Run '");
            }
        }

        private static string[] GetLines(TestLogger log)
        {
            return log.GetMessages().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class RecreateCommandTests
    {
        [Fact]
        public async Task GivenThatTheFeedIsNotInitializedVerifyRecreateFails()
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

                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, fileSystem, outputFolder, force: false, log: log);

                await action.Should().ThrowAsync<InvalidOperationException>("the feed is not initialized");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasPackagesVerifyRecreateSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();

                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                // A regular package published under a build artifact name. Its canonical backup name ends in .symbols.nupkg.
                var packageC = new TestNupkg("c", "1.0.0-rc.symbols").Save(packagesFolder.Root);
                File.Move(packageC.FullName, Path.Combine(packagesFolder.Root, "build.nupkg"));

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeTrue();

                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));

                var finalPackages = (await fileSystem3.GetFiles(log, CancellationToken.None))
                                    .Select(e => Path.GetFileName(e.EntityUri.LocalPath))
                                    .Where(e => e.EndsWith(".nupkg"))
                                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase);

                // The folder existed before recreate, only the downloaded nupkgs are removed.
                Directory.Exists(outputFolder).Should().BeTrue();
                Directory.EnumerateFileSystemEntries(outputFolder).Should().BeEmpty();

                finalPackages.Should().BeEquivalentTo(new string[] { "a.1.0.0.nupkg", "b.2.0.0-beta.nupkg", "c.1.0.0-rc.symbols.nupkg" });
            }
        }

        [Fact]
        public async Task GivenALocalFeedWithABaseUriVerifyRecreateKeepsThePackages()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var root = UriUtility.CreateUri(target.Root);
                var baseUri = new Uri("https://example.com/feed/");
                var fileSystem = new PhysicalFileSystem(cache, root, baseUri);

                await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: TestContext.Current.CancellationToken);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                new TestNupkg("b", "2.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var fileSystem2 = new PhysicalFileSystem(cache2, root, baseUri);

                // Act
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                // Assert
                success.Should().BeTrue(log.GetMessages(NuGet.Common.LogLevel.Error));
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "b", "2.0.0", "b.2.0.0.nupkg")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasNoPackagesVerifyRecreateSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();

                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeTrue();
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task GivenAnUnrestorableArchiveVerifyRecreateLeavesTheFeedIntact(bool corruptArchive, bool force)
        {
            using var packages = new TestFolder();
            using var target = new TestFolder();
            using var cache = new LocalCache();
            var token = TestContext.Current.CancellationToken;
            var settings = new LocalSettings();
            var source = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
            var log = new TestLogger();

            var package = new TestNupkg("a", "1.0.0").Save(packages.Root);
            (await PushCommand.RunAsync(settings, source, [package.FullName], force: false, skipExisting: false, log)).Should().BeTrue();
            var index = Path.Combine(target.Root, "index.json");
            var indexBefore = await File.ReadAllBytesAsync(index, token);
            var stored = Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg");
            var bytes = corruptArchive ? new byte[] { 1, 2, 3 }
                : await File.ReadAllBytesAsync(new TestNupkg("b", "2.0.0").Save(packages.Root).FullName, token);
            await File.WriteAllBytesAsync(stored, bytes, token);

            var success = await RecreateCommand.RunAsync(settings, source, tmpPath: null, force, log);

            success.Should().BeFalse();
            log.GetMessages(NuGet.Common.LogLevel.Error).Should().Contain("a.1.0.0.nupkg");
            (await File.ReadAllBytesAsync(index, token)).Should().Equal(indexBefore);
            (await File.ReadAllBytesAsync(stored, token)).Should().Equal(bytes);
        }

        [Fact]
        public async Task GivenThatTheFeedHasMissingPackagesVerifyRecreateFails()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();

                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var root = new DirectoryInfo(target);
                foreach (var file in root.GetFiles("a.1.0.0*", SearchOption.AllDirectories))
                {
                    // Corrupt the feed
                    file.Delete();
                }

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("The feed can't be recreated:");
                errors.Should().Contain("1 packages in sleet.packageindex.json are missing their .nupkg files:");
                errors.Should().Contain("/flatcontainer/a/1.0.0/a.1.0.0.nupkg");

                // A blocked recreate keeps the nupkg folder
                Directory.Exists(outputFolder).Should().BeTrue();

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "b", "2.0.0-beta", "b.2.0.0-beta.nupkg")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasMissingPackagesVerifyRecreateSucceedsWithForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();

                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var root = new DirectoryInfo(target);
                foreach (var file in root.GetFiles("a.1.0.0*", SearchOption.AllDirectories))
                {
                    // Corrupt the feed
                    file.Delete();
                }

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, force: true, log: log);

                success.Should().BeTrue();
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().Contain("Removing 1 packages from the feed because their .nupkg files are missing.");

                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));

                var finalPackages = (await fileSystem3.GetFiles(log, CancellationToken.None))
                                    .Select(e => Path.GetFileName(e.EntityUri.LocalPath))
                                    .Where(e => e.EndsWith(".nupkg"))
                                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase);

                Directory.Exists(outputFolder).Should().BeTrue();
                Directory.EnumerateFileSystemEntries(outputFolder).Should().BeEmpty();

                log.GetMessages().Should().Contain("Feed recreation complete.");
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexIsMissingVerifyRecreateFailsWithoutForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                File.Delete(Path.Combine(target.Root, "sleet.packageindex.json"));

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("The feed can't be recreated:");
                errors.Should().Contain("sleet.packageindex.json is missing. Recreating the feed would delete the 2 .nupkg files in the feed without a backup:");
                errors.Should().Contain("/flatcontainer/a/1.0.0/a.1.0.0.nupkg");
                errors.Should().Contain("/flatcontainer/b/2.0.0-beta/b.2.0.0-beta.nupkg");

                // A blocked recreate keeps the nupkg folder
                Directory.Exists(outputFolder).Should().BeTrue();

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "b", "2.0.0-beta", "b.2.0.0-beta.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "index.json")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexIsMissingVerifyRecreateWithForceRemovesThePackages()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                File.Delete(Path.Combine(target.Root, "sleet.packageindex.json"));

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, true, log);

                success.Should().BeTrue();
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().Contain("Removing 2 .nupkg files that are not in sleet.packageindex.json.");

                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));

                var finalPackages = (await fileSystem3.GetFiles(log, TestContext.Current.CancellationToken))
                                    .Select(e => Path.GetFileName(e.EntityUri.LocalPath))
                                    .Where(e => e.EndsWith(".nupkg"));

                finalPackages.Should().BeEmpty();
                File.Exists(Path.Combine(target.Root, "sleet.packageindex.json")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasANupkgNotInThePackageIndexVerifyRecreateFailsWithoutForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var otherPackagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();

                // Files are reported by their baseURI path
                var baseUri = new Uri("https://example.org/feed/");
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root), baseUri);

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                packageA.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                // Add a nupkg without adding it to the package index, as an interrupted push would
                var packageC = new TestNupkg("c", "1.0").Save(otherPackagesFolder.Root);
                var unindexedNupkg = Path.Combine(target.Root, "flatcontainer", "c", "1.0.0", "c.1.0.0.nupkg");
                Directory.CreateDirectory(Path.GetDirectoryName(unindexedNupkg));
                packageC.CopyTo(unindexedNupkg);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root), baseUri);
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("The feed contains 1 .nupkg files that are not in sleet.packageindex.json.");
                errors.Should().Contain("https://example.org/feed/flatcontainer/c/1.0.0/c.1.0.0.nupkg");
                errors.Should().NotContain("a.1.0.0.nupkg");

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(unindexedNupkg).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenAFeedWithAnotherFeedInASubFolderVerifyRecreateKeepsTheOtherFeed()
        {
            using (var packagesFolder = new TestFolder())
            using (var nestedPackagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            using (var cache4 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var nestedRoot = Path.Combine(target.Root, "nested");
                Directory.CreateDirectory(nestedRoot);

                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var nestedFileSystem = new PhysicalFileSystem(cache2, UriUtility.CreateUri(nestedRoot));

                await InitCommand.RunAsync(settings, fileSystem, log);
                await InitCommand.RunAsync(settings, nestedFileSystem, log);

                new TestNupkg("a", "1.0").Save(packagesFolder.Root);
                new TestNupkg("b", "1.0").Save(nestedPackagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);
                await PushCommand.RunAsync(settings, nestedFileSystem, new List<string>() { nestedPackagesFolder }, false, false, log);

                // The nested feed's package isn't one of this feed's packages, so recreate doesn't need --force
                var success = await RecreateCommand.RunAsync(settings, new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root)), outputFolder, false, log);

                success.Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(nestedRoot, "flatcontainer", "b", "1.0.0", "b.1.0.0.nupkg")).Should().BeTrue();
                (await ValidateCommand.RunAsync(settings, new PhysicalFileSystem(cache4, UriUtility.CreateUri(nestedRoot)), log)).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexIsCorruptVerifyRecreateFailsWithoutForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var packageIndexPath = Path.Combine(target.Root, "sleet.packageindex.json");
                File.WriteAllText(packageIndexPath, "{ \"packages\": ");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("The feed can't be recreated:");
                errors.Should().Contain("- sleet.packageindex.json can't be read:");
                errors.Should().Contain("Recreating the feed would delete the 2 .nupkg files in the feed without a backup:");
                errors.Should().Contain("/flatcontainer/a/1.0.0/a.1.0.0.nupkg");
                errors.Should().Contain("/flatcontainer/b/2.0.0-beta/b.2.0.0-beta.nupkg");

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "b", "2.0.0-beta", "b.2.0.0-beta.nupkg")).Should().BeTrue();
                File.ReadAllText(packageIndexPath).Should().Be("{ \"packages\": ");
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexIsCorruptVerifyRecreateWithForceRemovesThePackages()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                File.WriteAllText(Path.Combine(target.Root, "sleet.packageindex.json"), "{ \"packages\": ");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, true, log);

                success.Should().BeTrue();
                var warnings = log.GetMessages(NuGet.Common.LogLevel.Warning);
                warnings.Should().Contain("sleet.packageindex.json can't be read:");
                warnings.Should().Contain("Removing 2 .nupkg files that are not in sleet.packageindex.json.");

                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));

                var finalPackages = (await fileSystem3.GetFiles(log, TestContext.Current.CancellationToken))
                                    .Select(e => Path.GetFileName(e.EntityUri.LocalPath))
                                    .Where(e => e.EndsWith(".nupkg"));

                var packageSets = await new PackageIndex(new SleetContext()
                {
                    Token = TestContext.Current.CancellationToken,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem3,
                    SourceSettings = await FeedSettingsUtility.GetSettingsOrDefault(fileSystem3, log, TestContext.Current.CancellationToken)
                }).GetPackageSetsAsync();

                finalPackages.Should().BeEmpty();
                packageSets.Packages.Index.Should().BeEmpty();
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexHasAnInvalidIdVerifyRecreateFailsWithoutForce()
        {
            using (var root = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var feedRoot = Path.Combine(root, "feed");
                var packagesRoot = Path.Combine(root, "packages");
                var nupkgsRoot = Path.Combine(root, "nupkgs");
                Directory.CreateDirectory(packagesRoot);

                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(feedRoot));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var nupkg = new TestNupkg("a", "1.0.0").Save(packagesRoot);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesRoot }, false, false, log);

                var feedNupkgPath = TestUtility.AddPackageWithInvalidId(feedRoot, nupkg);
                var packageIndexPath = Path.Combine(feedRoot, "sleet.packageindex.json");
                var packageIndexJson = File.ReadAllText(packageIndexPath);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(feedRoot));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, nupkgsRoot, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("Unable to download ../escape 1.0.0, the package id is not valid.");
                errors.Should().Contain("Unable to recreate the feed due to errors download packages. Use --force to skip this check.");
                File.Exists(Path.Combine(root, "escape", "escape.1.0.0.nupkg")).Should().BeFalse("files must not be written outside of the nupkg folder");

                // The feed is unchanged
                File.Exists(Path.Combine(feedRoot, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(feedNupkgPath).Should().BeTrue();
                File.ReadAllText(packageIndexPath).Should().Be(packageIndexJson);
            }
        }

        [Fact]
        public async Task GivenThatThePackageIndexHasAnInvalidIdVerifyRecreateWithForceRemovesThePackage()
        {
            using (var root = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var feedRoot = Path.Combine(root, "feed");
                var packagesRoot = Path.Combine(root, "packages");
                var nupkgsRoot = Path.Combine(root, "nupkgs");
                Directory.CreateDirectory(packagesRoot);

                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(feedRoot));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var nupkg = new TestNupkg("a", "1.0.0").Save(packagesRoot);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesRoot }, false, false, log);

                var feedNupkgPath = TestUtility.AddPackageWithInvalidId(feedRoot, nupkg);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(feedRoot));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, nupkgsRoot, true, log);

                success.Should().BeTrue();
                log.GetMessages().Should().Contain("Unable to download ../escape 1.0.0, the package id is not valid.");
                File.Exists(Path.Combine(root, "escape", "escape.1.0.0.nupkg")).Should().BeFalse("files must not be written outside of the nupkg folder");

                // Only the valid package is in the new feed
                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(feedRoot));

                var packageSets = await new PackageIndex(new SleetContext()
                {
                    Token = TestContext.Current.CancellationToken,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem3,
                    SourceSettings = await FeedSettingsUtility.GetSettingsOrDefault(fileSystem3, log, TestContext.Current.CancellationToken)
                }).GetPackageSetsAsync();

                packageSets.Packages.Index.Should().ContainSingle().Which.Id.Should().Be("a");
                File.Exists(Path.Combine(feedRoot, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(feedNupkgPath).Should().BeFalse();
            }
        }

        [Fact]
        public async Task GivenThatTheSettingsAreCorruptVerifyRecreateFailsWithoutForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");
                File.WriteAllText(settingsPath, "not json");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("The feed can't be recreated:");
                errors.Should().Contain("- sleet.settings.json can't be read:");

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.ReadAllText(settingsPath).Should().Be("not json");
            }
        }

        [Fact]
        public async Task GivenThatTheSettingsAreCorruptVerifyRecreateWithForceUsesTheDefaults()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");
                File.WriteAllText(settingsPath, "not json");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, true, new[] { "badgesenabled:true" }, log);

                success.Should().BeTrue();
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().Contain("sleet.settings.json can't be read, the new feed will use the default settings:");

                // The values passed in are applied to the default settings, and the package is pushed again with them
                var settingsJson = JObject.Parse(File.ReadAllText(settingsPath));
                FeedSettingsUtility.GetSettings(settingsJson).Should().Contain("badgesenabled", "true");
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "badges", "v", "a.json")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasSeveralProblemsVerifyRecreateReportsThemTogether()
        {
            using (var packagesFolder = new TestFolder())
            using (var otherPackagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                // Corrupt the feed files, remove an indexed nupkg and add a nupkg that is not indexed
                var feedIndexPath = Path.Combine(target.Root, "index.json");
                File.WriteAllText(feedIndexPath, "not json");
                File.WriteAllText(Path.Combine(target.Root, "sleet.settings.json"), "not json");
                File.Delete(Path.Combine(target.Root, "flatcontainer", "b", "2.0.0-beta", "b.2.0.0-beta.nupkg"));

                var packageC = new TestNupkg("c", "1.0").Save(otherPackagesFolder.Root);
                var unindexedNupkg = Path.Combine(target.Root, "flatcontainer", "c", "1.0.0", "c.1.0.0.nupkg");
                Directory.CreateDirectory(Path.GetDirectoryName(unindexedNupkg));
                packageC.CopyTo(unindexedNupkg);

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                var errors = log.GetMessages(NuGet.Common.LogLevel.Error);
                errors.Should().Contain("- index.json can't be read:");
                errors.Should().Contain("- sleet.settings.json can't be read:");
                errors.Should().Contain("- The feed contains 1 .nupkg files that are not in sleet.packageindex.json.");
                errors.Should().Contain("/flatcontainer/c/1.0.0/c.1.0.0.nupkg");
                errors.Should().Contain("- 1 packages in sleet.packageindex.json are missing their .nupkg files:");
                errors.Should().Contain("/flatcontainer/b/2.0.0-beta/b.2.0.0-beta.nupkg");

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(unindexedNupkg).Should().BeTrue();
                File.ReadAllText(feedIndexPath).Should().Be("not json");
            }
        }

        [Fact]
        public async Task GivenDestroyFailsVerifyRecreateReturnsFalseAndKeepsDownloadedNupkgs()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var faultingFileSystem = new FaultInjectingFileSystem(new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root)))
                {
                    DestroyAsync = (logger, token) => Task.FromResult(false)
                };

                var success = await RecreateCommand.RunAsync(settings, faultingFileSystem, outputFolder.Root, false, log);

                success.Should().BeFalse();
                Directory.GetFiles(outputFolder.Root, "*.nupkg", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain("Unable to completely remove the old feed before recreating. Use --force to skip this check.");
                log.GetMessages().Should().Contain($"Nupkgs have been saved to: {outputFolder.Root}");
            }
        }

        [Fact]
        public async Task GivenInitThrowsVerifyRecreateThrowsAndKeepsDownloadedNupkgs()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var inner = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var faultingFileSystem = new FaultInjectingFileSystem(inner)
                {
                    CommitAsync = async (count, logger, token) =>
                    {
                        // Commit 1 completes the destroy, commit 2 writes the new feed.
                        if (count == 2)
                        {
                            throw new IOException("Injected commit failure.");
                        }

                        return await inner.Commit(logger, token);
                    }
                };

                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, faultingFileSystem, outputFolder.Root, false, log);

                await action.Should().ThrowAsync<IOException>().WithMessage("Injected commit failure.");
                Directory.GetFiles(outputFolder.Root, "*.nupkg", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain($"Nupkgs have been saved to: {outputFolder.Root}");
            }
        }

        [Fact]
        public async Task GivenInitFailsVerifyRecreateReturnsFalseAndKeepsDownloadedNupkgs()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var inner = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var faultingFileSystem = new FaultInjectingFileSystem(inner)
                {
                    CommitAsync = async (count, logger, token) =>
                    {
                        var result = await inner.Commit(logger, token);
                        return count != 2 && result;
                    }
                };

                var success = await RecreateCommand.RunAsync(settings, faultingFileSystem, outputFolder.Root, false, log);

                success.Should().BeFalse();
                Directory.GetFiles(outputFolder.Root, "*.nupkg", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain("Unable to initialize the new feed. The feed is currently broken and must be repaired manually.");
                log.GetMessages().Should().Contain($"Nupkgs have been saved to: {outputFolder.Root}");
            }
        }

        [Fact]
        public async Task GivenValidateFailsVerifyRecreateReturnsFalseAndKeepsDownloadedNupkgs()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var inner = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var faultingFileSystem = new FaultInjectingFileSystem(inner)
                {
                    AfterCommit = count =>
                    {
                        if (count == 3)
                        {
                            File.Delete(Path.Combine(target.Root, "autocomplete", "query"));
                            inner.Reset();
                        }
                    }
                };

                var success = await RecreateCommand.RunAsync(settings, faultingFileSystem, outputFolder.Root, false, log);

                success.Should().BeFalse();
                Directory.GetFiles(outputFolder.Root, "*.nupkg", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain("Something went wrong when recreating the feed. Feed validation has failed.");
                log.GetMessages().Should().Contain($"Nupkgs have been saved to: {outputFolder.Root}");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasLegacySymbolsPackagesVerifyRecreateFailsWithoutForce()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                packageA.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                TestUtility.AddLegacySymbolsServer(target.Root);
                TestUtility.AddLegacySymbolsPackage(target.Root, packagesFolder.Root, "a", "1.0.0");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().BeFalse();
                log.GetMessages(NuGet.Common.LogLevel.Error).Should().Contain("The feed contains 1 symbols packages.");
                log.GetMessages(NuGet.Common.LogLevel.Error).Should().NotContain("not in sleet.packageindex.json");

                // A blocked recreate keeps the nupkg folder
                Directory.Exists(outputFolder).Should().BeTrue();

                // The feed is unchanged
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "symbols", "packages", "a", "1.0.0", "a.1.0.0.symbols.nupkg")).Should().BeTrue();
                File.ReadAllText(Path.Combine(target.Root, "index.json")).Should().Contain("SymbolsServer/1.0.0");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasLegacySymbolsPackagesVerifyRecreateWithForceRemovesThem()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                packageA.Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                TestUtility.AddLegacySymbolsServer(target.Root);
                TestUtility.AddLegacySymbolsPackage(target.Root, packagesFolder.Root, "a", "1.0.0");

                // Recreate
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder, true, log);

                success.Should().BeTrue();
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().Contain("Removing 1 symbols packages from the feed.");
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().NotContain("not in sleet.packageindex.json");

                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));

                var finalPackages = (await fileSystem3.GetFiles(log, TestContext.Current.CancellationToken))
                                    .Select(e => Path.GetFileName(e.EntityUri.LocalPath))
                                    .Where(e => e.EndsWith(".nupkg"));

                var packageSets = await new PackageIndex(new SleetContext()
                {
                    Token = TestContext.Current.CancellationToken,
                    LocalSettings = settings,
                    Log = log,
                    Source = fileSystem3,
                    SourceSettings = await FeedSettingsUtility.GetSettingsOrDefault(fileSystem3, log, TestContext.Current.CancellationToken)
                }).GetPackageSetsAsync();

                finalPackages.Should().BeEquivalentTo(new string[] { "a.1.0.0.nupkg" });
                packageSets.Symbols.Index.Should().BeEmpty();
                Directory.Exists(Path.Combine(target.Root, "symbols")).Should().BeFalse();
                File.ReadAllText(Path.Combine(target.Root, "sleet.settings.json")).Should().NotContain("symbolsfeedenabled");

                // The recreated feed no longer warns about the symbols server
                var log2 = new TestLogger();
                await UpgradeUtility.EnsureCompatibility(fileSystem3, log2, TestContext.Current.CancellationToken);

                log2.GetMessages(NuGet.Common.LogLevel.Warning).Should().BeEmpty();
            }
        }

        [Fact]
        public async Task GivenRecreateWithSettingsVerifyTheyAreAppliedToTheFeed()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeTrue();

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var setSettings = new[] { "galleryenabled:false", "catalogenabled:true", "badgesenabled:true" };

                // Act
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, setSettings, log);

                var settingsJson = JObject.Parse(File.ReadAllText(Path.Combine(target.Root, "sleet.settings.json")));
                var rootJson = JObject.Parse(File.ReadAllText(Path.Combine(target.Root, "index.json")));

                // Assert
                success.Should().BeTrue();

                FeedSettingsUtility.GetSettings(settingsJson).Should().BeEquivalentTo(new Dictionary<string, string>()
                {
                    { "badgesenabled", "true" },
                    { "catalogenabled", "true" },
                    { "catalogpagesize", "1024" },
                    { "galleryenabled", "false" }
                });

                // The package already on the feed is pushed again with the new settings
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "badges", "v", "a.json")).Should().BeTrue();
                Directory.GetFiles(Path.Combine(target.Root, "catalog", "data"), "*.json").Should().ContainSingle();

                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeFalse();
                rootJson.ToString().Should().NotContain("PackageDetailsUriTemplate");
            }
        }

        [Fact]
        public async Task GivenRecreateWithAnInvalidSettingVerifyTheFeedIsUnchanged()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");
                var settingsBefore = File.ReadAllText(settingsPath);

                // Existing content in the nupkg folder must survive a rejected recreate
                var existingFile = Path.Combine(outputFolder.Root, "backup.txt");
                File.WriteAllText(existingFile, "backup");

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));
                var setSettings = new[] { "galleryenabled:false", "galeryenabled:false" };

                // Act
                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, setSettings, log);

                // Assert
                await action.Should().ThrowAsync<ArgumentException>().WithMessage("Unknown feed setting 'galeryenabled'. Use one of: *");

                File.Exists(existingFile).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeTrue();
                File.ReadAllText(settingsPath).Should().Be(settingsBefore);
            }
        }

        [Fact]
        public async Task GivenAFeedFromBeforeTheGalleryVerifyRecreateAddsIt()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settingsPath = Path.Combine(target.Root, "sleet.settings.json");

                // Older versions of Sleet wrote neither the gallery nor its setting.
                await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, new[] { "galleryenabled:false" }, log, TestContext.Current.CancellationToken);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);
                await FeedSettingsCommand.RunAsync(
                    settings,
                    fileSystem,
                    unsetAll: false,
                    getAll: false,
                    getSettings: new string[] { },
                    unsetSettings: new[] { "galleryenabled" },
                    setSettings: new string[] { },
                    log: log,
                    token: TestContext.Current.CancellationToken);

                FeedSettingsUtility.GetSettings(JObject.Parse(File.ReadAllText(settingsPath))).Should().NotContainKey("galleryenabled");
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeFalse();

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                // Act
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                var settingsJson = JObject.Parse(File.ReadAllText(settingsPath));
                var rootJson = JObject.Parse(File.ReadAllText(Path.Combine(target.Root, "index.json")));

                // Assert
                success.Should().BeTrue();
                FeedSettingsUtility.GetSettings(settingsJson).Should().Contain("galleryenabled", "true");
                File.Exists(Path.Combine(target.Root, "index.html")).Should().BeTrue();
                rootJson.ToString().Should().Contain("PackageDetailsUriTemplate/5.1.0");
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenAFeedFromBeforeSleet220VerifyRecreateUpgradesIt()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                // Feeds created before Sleet 2.2.0 have no capabilities in index.json and must be upgraded.
                var indexJsonPath = Path.Combine(target.Root, "index.json");
                var json = JObject.Parse(File.ReadAllText(indexJsonPath));
                json["sleet:version"] = "2.0.0";
                json.Remove("sleet:capabilities");
                File.WriteAllText(indexJsonPath, json.ToString());

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                // Act
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                // Assert
                success.Should().BeTrue();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();

                // The recreated feed works with this version of Sleet
                var fileSystem3 = new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root));
                await UpgradeUtility.EnsureCompatibility(fileSystem3, log, TestContext.Current.CancellationToken);
            }
        }

        [Fact]
        public async Task GivenAFeedThatNeedsANewerClientVerifyRecreateFails()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var indexJsonPath = Path.Combine(target.Root, "index.json");
                var json = JObject.Parse(File.ReadAllText(indexJsonPath));
                json["sleet:capabilities"] = "schema:99999.0.0";
                File.WriteAllText(indexJsonPath, json.ToString());
                var indexJsonBefore = File.ReadAllText(indexJsonPath);

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                // Act
                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                // Assert
                await action.Should().ThrowAsync<InvalidOperationException>().WithMessage("*requires a newer version of Sleet. Upgrade your Sleet client to work with this feed.");

                File.ReadAllText(indexJsonPath).Should().Be(indexJsonBefore);
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
            }
        }

        [Fact]
        public async Task GivenANewNupkgFolderVerifyRecreateRemovesIt()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var root = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var nupkgPath = Path.Combine(root.Root, "nupkgs");
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                // Act
                var success = await RecreateCommand.RunAsync(settings, fileSystem2, nupkgPath, false, log);

                // Assert
                success.Should().BeTrue(log.GetMessages(NuGet.Common.LogLevel.Error));
                Directory.Exists(nupkgPath).Should().BeFalse();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
            }
        }

        [Theory]
        [InlineData("feed")]
        [InlineData("feed/backup")]
        [InlineData(".")]
        public async Task GivenANupkgPathInOrAroundTheFeedVerifyRecreateFailsAndKeepsTheFeed(string relativePath)
        {
            using (var root = new TestFolder())
            using (var packagesFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var feedRoot = Path.Combine(root.Root, "feed");
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(feedRoot));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                var nupkgPath = Path.GetFullPath(Path.Combine(root.Root, relativePath));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(feedRoot));

                // Act
                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, fileSystem2, nupkgPath, false, log);

                // Assert
                await action.Should().ThrowAsync<ArgumentException>().WithMessage($"--nupkg-path can't be in the feed folder or contain it: {nupkgPath}");
                File.Exists(Path.Combine(feedRoot, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                Directory.Exists(Path.Combine(feedRoot, "backup")).Should().BeFalse();
            }
        }

        [Fact]
        public async Task GivenANupkgPathThatIsNotEmptyVerifyRecreateFailsAndKeepsTheFiles()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var outputFolder = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var settings = new LocalSettings();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                await InitCommand.RunAsync(settings, fileSystem, log);
                new TestNupkg("a", "1.0.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder.Root }, false, false, log);

                // Files that are not from the feed, such as build output
                var otherNupkg = new TestNupkg("b", "1.0.0").Save(outputFolder.Root);
                var otherFile = Path.Combine(outputFolder.Root, "notes.txt");
                File.WriteAllText(otherFile, "notes");

                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                // Act
                Func<Task> action = async () => await RecreateCommand.RunAsync(settings, fileSystem2, outputFolder.Root, false, log);

                // Assert
                await action.Should().ThrowAsync<ArgumentException>().WithMessage($"--nupkg-path must be a new or empty folder, because recreate pushes every package in it to the new feed: {outputFolder.Root}");
                File.Exists(otherNupkg.FullName).Should().BeTrue();
                File.Exists(otherFile).Should().BeTrue();
                Directory.Exists(Path.Combine(target.Root, "flatcontainer", "b")).Should().BeFalse();
                File.Exists(Path.Combine(target.Root, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
            }
        }
    }
}

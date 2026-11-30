using System;
using System.Collections.Generic;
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
    public class DownloadTests
    {
        [Fact]
        public async Task GivenThatTheFeedIsNotInitializedVerifyCommandFails()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                Func<Task> action = async () => await DownloadCommand.RunAsync(settings, fileSystem, outputFolder, false, log);

                await action.Should().ThrowAsync<InvalidOperationException>("the feed is not initialized");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedIsEmptyVerifyDownloadCommandSucceeds()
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

                await InitCommand.RunAsync(settings, fileSystem, log);

                var success = await DownloadCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                success.Should().Be(true, "the feed is valid");

                Directory.GetFiles(outputFolder, "*.nupkg", SearchOption.AllDirectories).Length.Should().Be(0, "the feed is empty");

                log.GetMessages().Should().Contain("The feed does not contain any packages");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasPackagesVerifyDownloadCommandSucceeds()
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

                await InitCommand.RunAsync(settings, fileSystem, log);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var success = await DownloadCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                var fileNames = Directory.GetFiles(outputFolder, "*.nupkg", SearchOption.AllDirectories)
                    .Select(e => Path.GetFileName(e))
                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                success.Should().Be(true, "the feed is valid");

                fileNames.Should().BeEquivalentTo(new[] { "a.1.0.0.nupkg", "b.2.0.0-beta.nupkg" });

                log.GetMessages().Should().NotContain("The feed does not contain any packages");
                log.GetMessages().Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain("b.2.0.0-beta.nupkg");
            }
        }

        [Fact]
        public async Task GivenAMissingPackageIndexVerifyDownloadDoesNotReportAnEmptyBackup()
        {
            using var packages = new TestFolder();
            using var target = new TestFolder();
            using var backup = new TestFolder();
            using var cache = new LocalCache();
            var settings = new LocalSettings();
            var source = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
            var log = new TestLogger();

            var package = new TestNupkg("a", "1.0.0").Save(packages.Root);
            (await PushCommand.RunAsync(settings, source, [package.FullName], force: false, skipExisting: false, log)).Should().BeTrue();
            File.Delete(Path.Combine(target.Root, "sleet.packageindex.json"));

            (await DownloadCommand.RunAsync(settings, source, backup.Root, ignoreErrors: false, log)).Should().BeFalse();
            log.GetMessages(NuGet.Common.LogLevel.Error).Should().Contain("sleet.packageindex.json");
            Directory.EnumerateFileSystemEntries(backup.Root).Should().BeEmpty();
        }

        [Fact]
        public async Task GivenAnIncrementalBackupVerifyDownloadKeepsExistingPackagesAndAddsMissingOnes()
        {
            using var packages = new TestFolder();
            using var target = new TestFolder();
            using var backup = new TestFolder();
            using var cache = new LocalCache();
            var token = TestContext.Current.CancellationToken;
            var settings = new LocalSettings();
            var source = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
            var log = new TestLogger();

            var original = new TestNupkg("a", "1.0.0");
            var saved = original.Save(Directory.CreateDirectory(Path.Combine(backup.Root, "a")).FullName);
            var originalBytes = await File.ReadAllBytesAsync(saved.FullName, token);
            original.Nuspec.Description = "Replacement build of the same version";
            original.Save(packages.Root);
            var added = new TestNupkg("b", "2.0.0").Save(packages.Root);
            (await PushCommand.RunAsync(settings, source, [packages.Root], force: false, skipExisting: false, log)).Should().BeTrue();

            var success = await DownloadCommand.RunAsync(settings, source, backup.Root, ignoreErrors: false, noLock: false, skipExisting: true, log);

            success.Should().BeTrue();
            (await File.ReadAllBytesAsync(saved.FullName, token)).Should().Equal(originalBytes);
            (await File.ReadAllBytesAsync(Path.Combine(backup.Root, "b", "b.2.0.0.nupkg"), token))
                .Should().Equal(await File.ReadAllBytesAsync(added.FullName, token));
        }

        [Fact]
        public async Task GivenThatTheFeedHasMissingPackagesVerifyExistingPackagesAreDownloaded()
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

                await InitCommand.RunAsync(settings, fileSystem, log);

                var expected = new List<string>();

                for (var i = 0; i < 100; i++)
                {
                    var package = new TestNupkg("a", $"{i}.0.0");
                    package.Save(packagesFolder);

                    if (i != 50)
                    {
                        expected.Add($"a.{i}.0.0.nupkg");
                    }
                }

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var root = new DirectoryInfo(target);
                foreach (var file in root.GetFiles("a.50.0.0*", SearchOption.AllDirectories))
                {
                    // Corrupt the feed
                    file.Delete();
                }

                var success = await DownloadCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                var fileNames = Directory.GetFiles(outputFolder, "*.nupkg", SearchOption.AllDirectories)
                    .Select(e => Path.GetFileName(e))
                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                success.Should().Be(false, "the feed is not valid");

                fileNames.Should().BeEquivalentTo(expected, "all files but the deleted one");

                log.GetMessages().Should().NotContain("The feed does not contain any packages");
                log.GetMessages().Should().Contain("Failed to download all packages!");

                foreach (var file in expected)
                {
                    log.GetMessages().Should().Contain(file);
                }
            }
        }

        [Fact]
        public async Task GivenThatTheFeedHasLegacySymbolsPackagesVerifyDownloadCommandIncludesThem()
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

                var success = await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: TestContext.Current.CancellationToken);

                var packageA = new TestNupkg("a", "1.0.0");
                packageA.Save(packagesFolder.Root);

                success &= await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                TestUtility.AddLegacySymbolsServer(target.Root);
                TestUtility.AddLegacySymbolsPackage(target.Root, packagesFolder.Root, "a", "1.0.0");

                success &= await DownloadCommand.RunAsync(settings, fileSystem2, outputFolder, false, log);

                var fileNames = Directory.GetFiles(outputFolder, "*.nupkg", SearchOption.AllDirectories)
                    .Select(e => Path.GetFileName(e))
                    .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                success.Should().Be(true, "the feed is valid");

                fileNames.Should().BeEquivalentTo(new[] { "a.1.0.0.nupkg", "a.1.0.0.symbols.nupkg" });

                log.GetMessages().Should().NotContain("The feed does not contain any packages");
                log.GetMessages().Should().Contain("a.1.0.0.nupkg");
                log.GetMessages().Should().Contain("a.1.0.0.symbols.nupkg");
            }
        }

        [Fact]
        public async Task GivenThatTheFeedIndexHasAnInvalidIdVerifyNothingIsWrittenOutsideTheOutputFolder()
        {
            using (var root = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                var feedRoot = Path.Combine(root, "feed");
                var packagesRoot = Path.Combine(root, "packages");
                var outputRoot = Path.Combine(root, "output");
                Directory.CreateDirectory(packagesRoot);

                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(feedRoot));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(feedRoot));
                var settings = new LocalSettings();

                await InitCommand.RunAsync(settings, fileSystem, enableCatalog: false, log: log, token: TestContext.Current.CancellationToken);

                var nupkg = new TestNupkg("a", "1.0.0").Save(packagesRoot);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesRoot }, false, false, log);

                TestUtility.AddPackageWithInvalidId(feedRoot, nupkg);

                var success = await DownloadCommand.RunAsync(settings, fileSystem2, outputRoot, false, log);

                success.Should().BeFalse("the feed index contains an invalid package id");

                File.Exists(Path.Combine(root, "escape", "escape.1.0.0.nupkg")).Should().BeFalse("files must not be written outside of the output folder");
                File.Exists(Path.Combine(outputRoot, "a", "a.1.0.0.nupkg")).Should().BeTrue("valid packages are still downloaded");

                log.GetMessages().Should().Contain("Unable to download ../escape 1.0.0, the package id is not valid.");
                log.GetMessages().Should().Contain("Failed to download all packages!");
            }
        }
    }
}

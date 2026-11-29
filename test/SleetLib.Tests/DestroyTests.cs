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
    public class DestroyTests
    {
        [Fact]
        public async Task GivenThatIWantToDestroyAFeedVerifyAnEmptyFeedThrows()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var outputFolder = new TestFolder())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();

                Func<Task> task = async () => await DestroyCommand.RunAsync(settings, fileSystem, log);

                await task.Should().ThrowAsync<InvalidOperationException>();
            }
        }

        [Fact]
        public async Task GivenThatIWantToDestroyAFeedVerifyAFeedWithNupkgsSucceeds()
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
                var root = new DirectoryInfo(target);

                await InitCommand.RunAsync(settings, fileSystem, enableCatalog: true, log: log, token: CancellationToken.None);

                var packageA = new TestNupkg("a", "1.0");
                var packageB = new TestNupkg("b", "2.0.0-beta+blah");
                packageA.Save(packagesFolder.Root);
                packageB.Save(packagesFolder.Root);

                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);

                var success = await DestroyCommand.RunAsync(settings, fileSystem2, log);

                var files = root.GetFiles("*", SearchOption.AllDirectories);
                var dirs = root.GetDirectories();

                success.Should().Be(true, "the command should exit without errors");

                files.Length.Should().Be(0, "all files should be gone");
                dirs.Length.Should().Be(0, "all directories should be gone");
            }
        }

        [Fact]
        public async Task GivenAFeedWithAnotherFeedInASubFolderVerifyDestroyKeepsTheOtherFeed()
        {
            using (var packagesFolder = new TestFolder())
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            using (var cache2 = new LocalCache())
            using (var cache3 = new LocalCache())
            using (var cache4 = new LocalCache())
            {
                var log = new TestLogger();
                var settings = new LocalSettings();
                var nestedRoot = Path.Combine(target.Root, "team", "nested");
                Directory.CreateDirectory(nestedRoot);

                // Nested feeds are found by their path, which differs from the baseURI path here
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root), new Uri("https://example.org/feed/"));
                var nestedFileSystem = new PhysicalFileSystem(cache2, UriUtility.CreateUri(nestedRoot), new Uri("https://example.org/feed/team/nested/"));

                await InitCommand.RunAsync(settings, fileSystem, log);
                await InitCommand.RunAsync(settings, nestedFileSystem, log);

                new TestNupkg("a", "1.0").Save(packagesFolder.Root);
                await PushCommand.RunAsync(settings, fileSystem, new List<string>() { packagesFolder }, false, false, log);
                await PushCommand.RunAsync(settings, nestedFileSystem, new List<string>() { packagesFolder }, false, false, log);

                // A file with the name of a feed file, such as the badge of a package with the id sleet.settings, isn't a feed
                var badge = Path.Combine(target.Root, "badges", "v", "sleet.settings.json");
                Directory.CreateDirectory(Path.GetDirectoryName(badge));
                File.WriteAllText(badge, "{}");

                var success = await DestroyCommand.RunAsync(settings, new PhysicalFileSystem(cache3, UriUtility.CreateUri(target.Root), new Uri("https://example.org/feed/")), log);

                success.Should().BeTrue();
                log.GetMessages(NuGet.Common.LogLevel.Warning).Should().Contain($"Skipping {nestedRoot}{Path.DirectorySeparatorChar}, it contains another feed.");
                Directory.GetFiles(target.Root, "*", SearchOption.AllDirectories)
                    .Where(e => !e.StartsWith(nestedRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    .Should().BeEmpty();
                File.Exists(Path.Combine(nestedRoot, "flatcontainer", "a", "1.0.0", "a.1.0.0.nupkg")).Should().BeTrue();
                (await ValidateCommand.RunAsync(settings, new PhysicalFileSystem(cache4, UriUtility.CreateUri(nestedRoot), new Uri("https://example.org/feed/team/nested/")), log)).Should().BeTrue();
            }
        }
    }
}

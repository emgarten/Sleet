using Azure.Storage.Blobs;
using AwesomeAssertions;
using NuGet.Test.Helpers;

namespace Sleet.Azure.Tests
{
    public class SubFeedTests
    {
        [AzureFact]
        public async Task SubFeed_InitMultipleFeedsVerifyDestroyDoesNotModifyOthers()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            await using (var testContext2 = new AzureTestContext())
            {
                // Use a subfeed for the filesystem
                var subFeedName = "testSubFeedA";
                var subFeedName2 = "testSubFeedB";
                var root = UriUtility.GetPath(testContext.Uri, subFeedName);
                var root2 = UriUtility.GetPath(testContext.Uri, subFeedName2);
                testContext.FileSystem = new AzureFileSystem(testContext.LocalCache, root, root, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName);
                testContext2.FileSystem = new AzureFileSystem(testContext.LocalCache, root2, root2, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName2);

                await testContext.InitAsync();
                await testContext2.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext2.FileSystem,
                    enableCatalog: true,
                    log: testContext2.Logger,
                    token: CancellationToken.None);

                // Destroy feed2
                result &= await DestroyCommand.RunAsync(testContext.LocalSettings,
                    testContext2.FileSystem,
                    testContext2.Logger);

                // Validate feed1
                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);


                result.Should().BeTrue();

                await testContext.CleanupAsync();
                await testContext2.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task SubFeed_DestroyFeedInContainerRootVerifySubFeedIsKept()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                // The first feed is in the root of the container and the second feed is in a sub folder of it
                var subFeedName = "testSubFeed";
                var root = UriUtility.GetPath(testContext.Uri, subFeedName);
                var subFeedFileSystem = new AzureFileSystem(testContext.LocalCache, root, root, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName);

                await testContext.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await InitCommand.RunAsync(testContext.LocalSettings,
                    subFeedFileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    subFeedFileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                // Destroy the feed in the root of the container
                result &= await DestroyCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                // Validate the sub feed
                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    subFeedFileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                // Only the sub feed and the lock blob of the destroyed feed are left
                var files = await GetFiles(testContext.Container);
                files.Where(e => e.AbsoluteUri.StartsWith(subFeedFileSystem.Root.AbsoluteUri, StringComparison.Ordinal)).Should().NotBeEmpty();
                files.Where(e => !e.AbsoluteUri.StartsWith(subFeedFileSystem.Root.AbsoluteUri, StringComparison.Ordinal))
                    .Where(e => !e.AbsoluteUri.EndsWith("/" + AzureFileSystemLock.LockFile, StringComparison.Ordinal))
                    .Should().BeEmpty();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task SubFeed_PushAndVerifyNoFilesInRoot()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                // Use a subfeed for the filesystem
                var subFeedName = "testSubFeed";
                var root = UriUtility.GetPath(testContext.Uri, subFeedName);
                testContext.FileSystem = new AzureFileSystem(testContext.LocalCache, root, root, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName);

                await testContext.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                var files = await GetFiles(testContext.Container);

                files.Where(e => e.AbsoluteUri.IndexOf(subFeedName, StringComparison.OrdinalIgnoreCase) < 0).Should().BeEmpty();
                files.Where(e => e.AbsoluteUri.IndexOf(subFeedName, StringComparison.OrdinalIgnoreCase) > -1).Should().NotBeEmpty();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task SubFeed_PushAndVerifyWithNestedFeedsVerifySuccess()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            await using (var testContext2 = new AzureTestContext())
            {
                // Use a subfeed for the filesystem
                var subFeedName = "testSubFeed";
                var root = UriUtility.GetPath(testContext.Uri, subFeedName);
                testContext.FileSystem = new AzureFileSystem(testContext.LocalCache, root, root, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName);

                await testContext.InitAsync();
                await testContext2.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext2.FileSystem,
                    enableCatalog: true,
                    log: testContext2.Logger,
                    token: CancellationToken.None);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext2.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext2.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext2.FileSystem,
                    testContext2.Logger);

                result.Should().BeTrue();

                await testContext.CleanupAsync();
                await testContext2.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task SubFeed_GivenFeedSubPathAndBaseURIWithoutPathVerifyRecreateAndDestroy()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                // Without a sub folder in path the root is the container, only baseURI ends with the sub path
                var subFeedName = "testSubFeed";
                var baseUri = new Uri($"http://tempuri.org/{subFeedName}/");
                AzureFileSystem CreateFileSystem() => new AzureFileSystem(testContext.LocalCache, testContext.Uri, baseUri, testContext.StorageAccount, testContext.ContainerName, feedSubPath: subFeedName);

                await testContext.InitAsync();

                new TestNupkg("packageA", "1.0.0").Save(packagesFolder.Root);
                new TestNupkg("packageB", "1.0.0").Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    CreateFileSystem(),
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await PushCommand.RunAsync(testContext.LocalSettings,
                    CreateFileSystem(),
                    new List<string>() { packagesFolder.Root },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await RecreateCommand.RunAsync(testContext.LocalSettings,
                    CreateFileSystem(),
                    tmpPath: null,
                    force: false,
                    log: testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    CreateFileSystem(),
                    testContext.Logger);

                result.Should().BeTrue();

                var subFeedRoot = UriUtility.GetPath(testContext.Uri, subFeedName + "/").AbsoluteUri;
                var files = await GetFiles(testContext.Container);
                files.Select(e => e.AbsoluteUri).Should().Contain(subFeedRoot + "flatcontainer/packagea/1.0.0/packagea.1.0.0.nupkg");
                files.Select(e => e.AbsoluteUri).Should().Contain(subFeedRoot + "flatcontainer/packageb/1.0.0/packageb.1.0.0.nupkg");

                result = await DestroyCommand.RunAsync(testContext.LocalSettings,
                    CreateFileSystem(),
                    testContext.Logger);

                result.Should().BeTrue();

                // Only the lock blob is left
                files = await GetFiles(testContext.Container);
                files.Where(e => !e.AbsoluteUri.EndsWith("/" + AzureFileSystemLock.LockFile, StringComparison.Ordinal)).Should().BeEmpty();

                await testContext.CleanupAsync();
            }
        }

        /// <summary>
        /// Read all files from a container.
        /// </summary>
        private async Task<List<Uri>> GetFiles(BlobContainerClient container)
        {
            var results = container.GetBlobsAsync();
            var pages = results.AsPages();
            var blobs = new List<Uri>();

            await foreach (var page in pages)
            {
                // process page
                blobs.AddRange(
                    page.Values
                        .Select(item =>
                            new BlobUriBuilder(container.Uri) { BlobName = item.Name }.ToUri())
                        );
            }

            return blobs;
        }
    }
}

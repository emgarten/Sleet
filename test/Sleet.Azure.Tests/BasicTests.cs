using AwesomeAssertions;
using NuGet.Test.Helpers;
using Sleet.Test.Common;
using Xunit;

namespace Sleet.Azure.Tests
{
    /// <summary>
    /// Run these tests with functional-tests.ps1 or functional-tests.sh, or start local-env and run them from an IDE.
    /// </summary>
    public class BasicTests
    {
        [AzureFact]
        public async Task GivenAStorageAccountVerifyInitSucceeds()
        {
            await using (var testContext = new AzureTestContext())
            {
                await testContext.InitAsync();

                var result = await InitCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    enableCatalog: true,
                    log: testContext.Logger,
                    token: CancellationToken.None);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAStorageAccountVerifyPushSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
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

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task RecreateKeepsAnUnindexedBlobThatDiffersOnlyByCase()
        {
            using var packages = new TestFolder();
            await using var testContext = new AzureTestContext();
            var token = TestContext.Current.CancellationToken;
            await testContext.InitAsync();

            var package = new TestNupkg("PackageA", "1.0.0").Save(packages.Root);
            (await PushCommand.RunAsync(testContext.LocalSettings, testContext.FileSystem, [package.FullName],
                force: false, skipExisting: false, testContext.Logger)).Should().BeTrue();

            var indexed = testContext.Container.GetBlobClient("flatcontainer/packagea/1.0.0/packagea.1.0.0.nupkg");
            var unindexed = testContext.Container.GetBlobClient("flatcontainer/packagea/1.0.0/PackageA.1.0.0.nupkg");
            var otherPackage = new TestNupkg("PackageB", "1.0.0").Save(packages.Root);
            await unindexed.UploadAsync(otherPackage.FullName, cancellationToken: token);

            var success = await RecreateCommand.RunAsync(testContext.LocalSettings, testContext.FileSystem,
                tmpPath: null, force: false, testContext.Logger);

            success.Should().BeFalse("the backup includes only the indexed blob");
            (await indexed.ExistsAsync(token)).Value.Should().BeTrue();
            var remaining = await unindexed.DownloadContentAsync(token);
            remaining.Value.Content.ToArray().Should().Equal(await File.ReadAllBytesAsync(otherPackage.FullName, token));
        }

        [AzureFact]
        public async Task GivenAStorageAccountWithNoContainerVerifyPushSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                // Skip creation and allow it to be done during push.
                testContext.CreateContainerOnInit = false;

                await testContext.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                var result = await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAStorageAccountWithNoInitVerifyPushSucceeds()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                await testContext.InitAsync();

                var testPackage = new TestNupkg("packageA", "1.0.0");
                var zipFile = testPackage.Save(packagesFolder.Root);

                // Skip init
                var result = await PushCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    new List<string>() { zipFile.FullName },
                    force: false,
                    skipExisting: false,
                    log: testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAStorageAccountVerifyPushAndRemoveSucceed()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                await testContext.InitAsync();

                var testPackage = new TestNupkg()
                {
                    Nuspec = new TestNuspec()
                    {
                        Id = "packageA",
                        Version = "1.0.0",
                        Authors = "author",
                        Description = "desc",
                        IconUrl = "http://www.tempuri.org",
                        Icon = "images/icon.png",
                        Readme = "README.md",
                        Language = "en-us",
                        MinClientVersion = "1.0.0",
                        Title = "title",
                        Tags = "a b d",
                        Summary = "summary",
                        LicenseUrl = "http://www.tempuri.org/lic",
                        ProjectUrl = "http://www.tempuri.org/proj",
                        ReleaseNotes = "notes",
                        Owners = "owners",
                        Copyright = "copyright",
                        RequireLicenseAcceptance = "true"
                    },
                    Files = new List<TestNupkgFile>()
                    {
                        new("README.md"),
                        new("images/icon.png")
                    }
                };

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

                result &= await DeleteCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    "packageA",
                    "1.0.0",
                    "test",
                    force: true,
                    log: testContext.Logger);

                result &= await ValidateCommand.RunAsync(testContext.LocalSettings,
                    testContext.FileSystem,
                    testContext.Logger);

                result.Should().BeTrue();

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAStorageAccountVerifyPushWithBaseURI()
        {
            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                var baseUri = new Uri("http://tempuri.org/abc/");
                var fileSystem = new AzureFileSystem(testContext.LocalCache, testContext.Uri, baseUri, testContext.StorageAccount, testContext.ContainerName);
                testContext.FileSystem = fileSystem;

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

                // Check baseURIs
                await BaseURITestUtil.VerifyBaseUris(testContext.FileSystem.Files.Values, baseUri);

                await testContext.CleanupAsync();
            }
        }
    }
}

using AwesomeAssertions;
using Azure.Storage.Sas;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Protocol;
using NuGet.Protocol.Core.Types;
using NuGet.Test.Helpers;
using Xunit;

namespace Sleet.Azure.Tests
{
    /// <summary>
    /// Run these tests with functional-tests.ps1 or functional-tests.sh, or start local-env and run them from an IDE.
    /// </summary>
    public class SasTests
    {
        private const BlobContainerSasPermissions ContainerPermissions =
            BlobContainerSasPermissions.Read | BlobContainerSasPermissions.Write | BlobContainerSasPermissions.Delete | BlobContainerSasPermissions.List;

        [AzureFact]
        public async Task GivenAContainerSasVerifyFeedFilesAndLogsDoNotContainTheSas()
        {
            var token = TestContext.Current.CancellationToken;

            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            {
                await testContext.InitAsync();

                var log = new TestLogger();
                var sasUri = testContext.Container.GenerateSasUri(ContainerPermissions, DateTimeOffset.UtcNow.AddHours(1));
                var fileSystem = await CreateFileSystemAsync(testContext, sasUri, log);
                var zipFile = new TestNupkg("packageA", "1.0.0").Save(packagesFolder.Root);

                var result = await InitCommand.RunAsync(testContext.LocalSettings, fileSystem, enableCatalog: false, log: log, token: token);
                result &= await PushCommand.RunAsync(testContext.LocalSettings, fileSystem, new List<string> { zipFile.FullName }, force: false, skipExisting: false, log: log);
                result &= await ValidateCommand.RunAsync(testContext.LocalSettings, fileSystem, log);

                result.Should().BeTrue();
                fileSystem.Root.Should().Be(UriUtility.EnsureTrailingSlash(testContext.Uri));
                fileSystem.BaseURI.Should().Be(fileSystem.Root);
                log.GetMessages().Should().NotContain("sig=");

                // Read the feed with the account key to check what the SAS wrote
                var feedIndex = await testContext.FileSystem.Get("index.json").GetJson(NullLogger.Instance, token);
                feedIndex.ToString().Should().Contain(fileSystem.Root.AbsoluteUri).And.NotContain("sig=");

                var nupkgProperties = await testContext.Container.GetBlobClient("flatcontainer/packagea/1.0.0/packagea.1.0.0.nupkg").GetPropertiesAsync(cancellationToken: token);
                nupkgProperties.Value.ContentType.Should().Be("application/zip");

                var indexProperties = await testContext.Container.GetBlobClient("index.json").GetPropertiesAsync(cancellationToken: token);
                indexProperties.Value.ContentType.Should().Be("application/json");

                var htmlProperties = await testContext.Container.GetBlobClient("index.html").GetPropertiesAsync(cancellationToken: token);
                htmlProperties.Value.ContentType.Should().Be("text/html; charset=utf-8");
                htmlProperties.Value.ContentEncoding.Should().Be("gzip");

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAnAccountSasVerifyPushCreatesTheContainerAndNuGetCanRead()
        {
            var token = TestContext.Current.CancellationToken;

            using (var packagesFolder = new TestFolder())
            await using (var testContext = new AzureTestContext())
            using (var sourceContext = new SourceCacheContext())
            {
                testContext.CreateContainerOnInit = false;
                await testContext.InitAsync();

                // The minimum account SAS for a feed: blob service, container and object resource types, rwdl
                var sasUri = testContext.StorageAccount.GenerateAccountSasUri(
                    AccountSasPermissions.Read | AccountSasPermissions.Write | AccountSasPermissions.Delete | AccountSasPermissions.List,
                    DateTimeOffset.UtcNow.AddHours(1),
                    AccountSasResourceTypes.Container | AccountSasResourceTypes.Object);
                var fileSystem = await CreateFileSystemAsync(testContext, sasUri, testContext.Logger);
                var zipFile = new TestNupkg("packageA", "1.0.0").Save(packagesFolder.Root);

                var result = await PushCommand.RunAsync(testContext.LocalSettings, fileSystem, new List<string> { zipFile.FullName }, force: false, skipExisting: false, log: testContext.Logger);

                result.Should().BeTrue();

                // Read the feed with NuGet.Protocol
                var repo = Repository.Factory.GetCoreV3($"{fileSystem.Root.AbsoluteUri}index.json");
                var resource = await repo.GetResourceAsync<FindPackageByIdResource>(token);
                var versions = (await resource.GetAllVersionsAsync("packageA", sourceContext, NullLogger.Instance, token)).ToList();
                versions.Select(e => e.ToNormalizedString()).Should().Equal("1.0.0");

                await testContext.CleanupAsync();
            }
        }

        [AzureFact]
        public async Task GivenAContainerSasAndNoContainerVerifyInitFailsWithoutTheSas()
        {
            var token = TestContext.Current.CancellationToken;

            await using (var testContext = new AzureTestContext())
            {
                testContext.CreateContainerOnInit = false;
                await testContext.InitAsync();

                var sasUri = testContext.Container.GenerateSasUri(ContainerPermissions, DateTimeOffset.UtcNow.AddHours(1));
                var fileSystem = await CreateFileSystemAsync(testContext, sasUri, testContext.Logger);

                // A container SAS can't create its container
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => InitCommand.RunAsync(testContext.LocalSettings, fileSystem, enableCatalog: false, log: testContext.Logger, token: token));

                ex.Message.Should().StartWith("Unable to create container").And.NotContain("sig=");

                await testContext.CleanupAsync();
            }
        }

        private static async Task<AzureFileSystem> CreateFileSystemAsync(AzureTestContext testContext, Uri sasUri, ILogger log)
        {
            var connectionString = $"BlobEndpoint={testContext.StorageAccount.Uri.GetLeftPart(UriPartial.Path)};SharedAccessSignature={sasUri.Query.TrimStart('?')}";

            var settings = LocalSettings.Load(new JObject(
                new JProperty("sources",
                    new JArray(
                        new JObject(
                            new JProperty("name", "azure"),
                            new JProperty("type", "azure"),
                            new JProperty("container", testContext.ContainerName),
                            new JProperty("connectionString", connectionString))))));

            return Assert.IsType<AzureFileSystem>(await FileSystemFactory.CreateFileSystemAsync(settings, testContext.LocalCache, "azure", log));
        }
    }
}

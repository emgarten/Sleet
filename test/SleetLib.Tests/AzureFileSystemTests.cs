using System;
using System.Linq;
using System.Threading.Tasks;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using AwesomeAssertions;
using Moq;
using NuGet.Common;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class AzureFileSystemTests
    {
        [Fact]
        public void AzureFileSystem_Constructor_RejectsRootOutsideContainer()
        {
            using (var cache = new LocalCache())
            {
                var service = new Mock<BlobServiceClient>(MockBehavior.Loose);
                AzureUnitTestUtility.CreateContainer(service);

                var ex = Assert.Throws<ArgumentException>(() => new AzureFileSystem(
                    cache,
                    new Uri("https://account.blob.core.windows.net/other/"),
                    new Uri("https://account.blob.core.windows.net/other/"),
                    service.Object,
                    AzureUnitTestUtility.ContainerName));

                ex.Message.Should().Contain("Invalid feed path.");
            }
        }

        [Theory]
        [InlineData("https://account.blob.core.windows.net/feed?sv=2026-10-06&sr=c&sp=rwdl&sig=secret")]
        [InlineData("https://account.blob.core.windows.net/feed/?sv=2026-10-06&sr=c&sp=rwdl&sig=secret")]
        public void AzureFileSystem_Constructor_RejectsSasInRoot(string root)
        {
            using (var cache = new LocalCache())
            {
                var service = new Mock<BlobServiceClient>(MockBehavior.Loose);
                AzureUnitTestUtility.CreateContainer(service);

                var ex = Assert.Throws<ArgumentException>(() => new AzureFileSystem(
                    cache,
                    new Uri(root),
                    service.Object,
                    AzureUnitTestUtility.ContainerName));

                ex.Message.Should().StartWith("Invalid feed path. The root URI can't contain a query");
                ex.Message.Should().NotContain("secret");
            }
        }

        [Theory]
        [InlineData("https://account.blob.core.windows.net/feed/sub", null, "sub/")]
        [InlineData("https://account.blob.core.windows.net/feed/", "configured", "configured/")]
        [InlineData("https://account.blob.core.windows.net/feed/sub/", "ignored", "sub/")]
        public void AzureFileSystem_Constructor_NormalizesFeedSubPath(string root, string feedSubPath, string expected)
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(
                    cache,
                    root: root,
                    baseUri: root,
                    feedSubPath: feedSubPath);

                fileSystem.FeedSubPath.Should().Be(expected);
            }
        }

        [Fact]
        public async Task AzureFileSystem_WithSasInContainerUri_KeepsSasOutOfPathsAndLogs()
        {
            using (var cache = new LocalCache())
            {
                var service = new Mock<BlobServiceClient>(MockBehavior.Loose);
                var container = AzureUnitTestUtility.CreateContainer(service);
                container.SetupGet(c => c.Uri).Returns(new Uri("https://account.blob.core.windows.net/feed?sv=2026-10-06&sr=c&sp=rwdl&sig=secret"));
                container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ReturnsAsync(Response.FromValue(true, AzureUnitTestUtility.Response));
                var log = new TestLogger();

                var fileSystem = new AzureFileSystem(
                    cache,
                    new Uri("https://account.blob.core.windows.net/feed/sub/"),
                    new Uri("https://account.blob.core.windows.net/feed/sub/"),
                    service.Object,
                    AzureUnitTestUtility.ContainerName);

                fileSystem.FeedSubPath.Should().Be("sub/");
                (await fileSystem.Validate(log, TestContext.Current.CancellationToken)).Should().BeTrue();
                log.GetMessages().Should().Contain("Found https://account.blob.core.windows.net/feed");
                log.GetMessages().Should().NotContain("secret");
            }
        }

        [Fact]
        public void AzureFileSystem_Get_MapsBlobNamesWithFeedSubPath()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(
                    cache,
                    root: "https://account.blob.core.windows.net/feed/sub/",
                    baseUri: "https://account.blob.core.windows.net/feed/sub/");
                var blob = AzureUnitTestUtility.CreateBlob(fileSystem.Container, "sub/index.json");

                var file = fileSystem.Get("index.json");

                fileSystem.GetRelativePath(file.EntityUri).Should().Be("sub/index.json");
                file.EntityUri.AbsoluteUri.Should().Be("https://account.blob.core.windows.net/feed/sub/index.json");
                fileSystem.Container.Verify(c => c.GetBlobClient("sub/index.json"), Times.Once());
                blob.Object.Uri.AbsoluteUri.Should().EndWith("sub/index.json");
            }
        }

        [Fact]
        public void AzureFileSystem_Get_MapsBlobNamesWithoutFeedSubPath()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, "index.json");

                var file = fileSystem.Get("index.json");

                fileSystem.GetRelativePath(file.EntityUri).Should().Be("index.json");
                file.EntityUri.AbsoluteUri.Should().Be("https://account.blob.core.windows.net/feed/index.json");
                fileSystem.Container.Verify(c => c.GetBlobClient("index.json"), Times.Once());
            }
        }

        [Fact]
        public async Task AzureFileSystem_GetFiles_FiltersSubPathSkipsLocksAndReadsMultiplePages()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(
                    cache,
                    root: "https://account.blob.core.windows.net/feed/sub/",
                    baseUri: "https://account.blob.core.windows.net/feed/sub/");
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, "sub/index.json");
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, "sub/package/index.json");
                fileSystem.Container
                    .Setup(c => c.GetBlobsAsync(It.IsAny<GetBlobsOptions>(), It.IsAny<System.Threading.CancellationToken>()))
                    .Returns(AzureUnitTestUtility.Pages(
                        new[]
                        {
                            BlobsModelFactory.BlobItem(name: "sub/index.json"),
                            BlobsModelFactory.BlobItem(name: "other/index.json"),
                            BlobsModelFactory.BlobItem(name: "sub/" + AzureFileSystemLock.LockFile)
                        },
                        new[] { BlobsModelFactory.BlobItem(name: "sub/package/index.json") }));

                var files = await fileSystem.GetFiles(NullLogger.Instance, TestContext.Current.CancellationToken);

                files.Select(e => e.EntityUri.AbsoluteUri).Should().BeEquivalentTo(new[]
                {
                    "https://account.blob.core.windows.net/feed/sub/index.json",
                    "https://account.blob.core.windows.net/feed/sub/package/index.json"
                });
            }
        }

        [Fact]
        public async Task AzureFileSystem_GetFiles_KeepsBlobNamesWithAColonUnderTheRoot()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, "backup-2026-01-01T00:00:00Z.json");
                fileSystem.Container
                    .Setup(c => c.GetBlobsAsync(It.IsAny<GetBlobsOptions>(), It.IsAny<System.Threading.CancellationToken>()))
                    .Returns(AzureUnitTestUtility.Pages(
                        new[] { BlobsModelFactory.BlobItem(name: "backup-2026-01-01T00:00:00Z.json") }));

                var files = await fileSystem.GetFiles(NullLogger.Instance, TestContext.Current.CancellationToken);

                files.Select(e => e.EntityUri.AbsoluteUri).Should().BeEquivalentTo(new[]
                {
                    "https://account.blob.core.windows.net/feed/backup-2026-01-01T00:00:00Z.json"
                });
                fileSystem.Container.Verify(c => c.GetBlobClient("backup-2026-01-01T00:00:00Z.json"), Times.Once());
            }
        }

        [Fact]
        public async Task AzureFileSystem_Validate_ReturnsTrueWhenContainerExists()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                var log = new TestLogger();
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ReturnsAsync(Response.FromValue(true, AzureUnitTestUtility.Response));

                (await fileSystem.Validate(log, TestContext.Current.CancellationToken)).Should().BeTrue();
                log.GetMessages().Should().Contain("Found https://account.blob.core.windows.net/feed/");
            }
        }

        [Fact]
        public async Task AzureFileSystem_Validate_ReturnsFalseWhenContainerIsMissing()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                var log = new TestLogger();
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ReturnsAsync(Response.FromValue(false, AzureUnitTestUtility.Response));

                (await fileSystem.Validate(log, TestContext.Current.CancellationToken)).Should().BeFalse();
                log.GetMessages().Should().Contain("Unable to find https://account.blob.core.windows.net/feed/.");
            }
        }

        [Fact]
        public async Task AzureFileSystem_BucketOperations_UseContainerClient()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ReturnsAsync(Response.FromValue(true, AzureUnitTestUtility.Response));

                (await fileSystem.HasBucket(NullLogger.Instance, TestContext.Current.CancellationToken)).Should().BeTrue();
                await fileSystem.CreateBucket(NullLogger.Instance, TestContext.Current.CancellationToken);
                await fileSystem.DeleteBucket(NullLogger.Instance, TestContext.Current.CancellationToken);

                fileSystem.Container.Verify(
                    c => c.CreateIfNotExistsAsync(
                        PublicAccessType.BlobContainer,
                        null,
                        null,
                        TestContext.Current.CancellationToken),
                    Times.Once());
                fileSystem.Container.Verify(
                    c => c.DeleteIfExistsAsync(null, TestContext.Current.CancellationToken),
                    Times.Once());
            }
        }

        [Theory]
        [InlineData("BlobNotFound", true)]
        [InlineData("ContainerNotFound", false)]
        [InlineData(null, true)]
        public async Task AzureFileSystem_HasBucket_WhenContainerPropertiesAreForbidden_ChecksTheFeedIndex(string blobErrorCode, bool expected)
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(
                    cache,
                    root: "https://account.blob.core.windows.net/feed/sub/",
                    baseUri: "https://account.blob.core.windows.net/feed/sub/");
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ThrowsAsync(new RequestFailedException(403, "This request is not authorized to perform this operation using this permission.", "AuthorizationPermissionMismatch", null));
                var blob = AzureUnitTestUtility.CreateBlob(fileSystem.Container, "sub/index.json");

                if (blobErrorCode == null)
                {
                    blob.Setup(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<System.Threading.CancellationToken>()))
                        .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobProperties(), AzureUnitTestUtility.Response));
                }
                else
                {
                    blob.Setup(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<System.Threading.CancellationToken>()))
                        .ThrowsAsync(new RequestFailedException(404, "The specified resource does not exist.", blobErrorCode, null));
                }

                (await fileSystem.HasBucket(NullLogger.Instance, TestContext.Current.CancellationToken)).Should().Be(expected);
            }
        }

        [Fact]
        public async Task AzureFileSystem_HasBucket_WhenBlobsAreAlsoForbidden_ThrowsTheContainerError()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                var error = new RequestFailedException(403, "Server failed to authenticate the request.", "AuthorizationFailure", null);
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<System.Threading.CancellationToken>()))
                    .ThrowsAsync(error);
                var blob = AzureUnitTestUtility.CreateBlob(fileSystem.Container, "index.json");
                blob.Setup(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<System.Threading.CancellationToken>()))
                    .ThrowsAsync(new RequestFailedException(403, "Server failed to authenticate the request.", "AuthorizationFailure", null));

                var ex = await Assert.ThrowsAsync<RequestFailedException>(() => fileSystem.HasBucket(NullLogger.Instance, TestContext.Current.CancellationToken));

                ex.Should().BeSameAs(error);
            }
        }

        [Theory]
        [InlineData("https://account.blob.core.windows.net/feed")]
        [InlineData("https://account.blob.core.windows.net/feed?sv=2026-10-06&ss=b&srt=sco&sp=rwdlac&sig=secret")]
        public async Task AzureFileSystem_CreateBucket_WhenAnonymousAccessIsNotPermitted_ExplainsHowToFix(string containerUri)
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                fileSystem.Container.SetupGet(c => c.Uri).Returns(new Uri(containerUri));
                var error = new RequestFailedException(409, "Public access is not permitted on this storage account.", "PublicAccessNotPermitted", null);
                fileSystem.Container.Setup(c => c.CreateIfNotExistsAsync(
                        PublicAccessType.BlobContainer,
                        null,
                        null,
                        It.IsAny<System.Threading.CancellationToken>()))
                    .ThrowsAsync(error);

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => fileSystem.CreateBucket(NullLogger.Instance, TestContext.Current.CancellationToken));

                ex.Message.Should().StartWith("Unable to create container https://account.blob.core.windows.net/feed, the storage account doesn't allow anonymous access (PublicAccessNotPermitted).");
                ex.Message.Should().Contain("Set Allow Blob anonymous access to Enabled for the storage account, or create the container yourself to keep the feed private.");
                ex.Message.Should().NotContain("secret");
                ex.InnerException.Should().BeSameAs(error);
            }
        }

        [Fact]
        public async Task AzureFileSystem_CreateBucket_WhenCredentialsCantCreateContainers_ExplainsHowToFix()
        {
            using (var cache = new LocalCache())
            {
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                fileSystem.Container.SetupGet(c => c.Uri).Returns(new Uri("https://account.blob.core.windows.net/feed?sv=2026-10-06&sr=c&sp=rwdl&sig=secret"));
                var error = new RequestFailedException(403, "This request is not authorized to perform this operation using this permission.", "AuthorizationPermissionMismatch", null);
                fileSystem.Container.Setup(c => c.CreateIfNotExistsAsync(
                        PublicAccessType.BlobContainer,
                        null,
                        null,
                        It.IsAny<System.Threading.CancellationToken>()))
                    .ThrowsAsync(error);

                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => fileSystem.CreateBucket(NullLogger.Instance, TestContext.Current.CancellationToken));

                ex.Message.Should().StartWith("Unable to create container https://account.blob.core.windows.net/feed, the credentials don't have permission to create containers (AuthorizationPermissionMismatch).");
                ex.Message.Should().NotContain("secret");
                ex.InnerException.Should().BeSameAs(error);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Azure;
using AwesomeAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class UnlockCommandTests
    {
        private const string LockId = "0f8fad5b-d9cb-469f-a165-70867728950e";
        private const string LockDate = "2026-01-02T03:04:05.0000000Z";
        private const string NoLockId = "Lock id: none, the lock may have been created by an older version of Sleet";
        private const string RemovedMessage = "Removed the feed lock. If the client holding it stopped while it was updating the feed, run 'sleet validate' to check the feed.";
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 1, 3, 5, 30, 0, TimeSpan.Zero);

        [Fact]
        public async Task UnlockCommand_GivenNoLockReportsFeedIsNotLocked()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                (await RunAsync(fileSystem, lockId: null, olderThan: null, log)).Should().BeTrue();

                GetLogLines(log).Should().Contain("The feed is not locked.");
            }
        }

        // CI jobs run unlock before the first push creates the feed
        [Fact]
        public async Task UnlockCommand_GivenFeedDoesNotExistReportsFeedIsNotLocked()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var feedRoot = Path.Combine(target.Root, "feed");
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(feedRoot));

                (await RunAsync(fileSystem, lockId: null, TimeSpan.FromMinutes(120), log)).Should().BeTrue();

                GetLogLines(log).Should().Contain("The feed does not exist, so it is not locked.");
                log.GetMessages().Should().NotContain("does not exist. Create the folder");
                Directory.Exists(feedRoot).Should().BeFalse();
            }
        }

        // Sleet 7.x does not write a lock id
        [Theory]
        [InlineData(LockId, "Lock id: " + LockId)]
        [InlineData(null, NoLockId)]
        public async Task UnlockCommand_ShowsLockAndRemovesIt(string lockFileId, string lockIdLine)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var lockPath = WriteLock(fileSystem, CreateLockJson("push from build 123", lockFileId));

                (await RunAsync(fileSystem, lockId: null, olderThan: null, log)).Should().BeTrue();

                File.Exists(lockPath).Should().BeFalse();
                GetLogLines(log).Should().ContainInOrder(
                    $"Lock file: {lockPath}",
                    "Message: push from build 123",
                    "Created: 2026-01-02 03:04:05Z (1d 2h ago)",
                    lockIdLine,
                    RemovedMessage);
            }
        }

        [Theory]
        [InlineData(LockId, LockId, true)]
        [InlineData(LockId, "other-lock-id", false)]
        [InlineData(null, LockId, false)]
        public async Task UnlockCommand_WithLockIdOnlyRemovesMatchingLock(string lockFileId, string lockId, bool removed)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var content = CreateLockJson("holder", lockFileId);
                var lockPath = WriteLock(fileSystem, content);

                (await RunAsync(fileSystem, lockId, olderThan: null, log)).Should().BeTrue();

                var lines = GetLogLines(log);

                if (removed)
                {
                    File.Exists(lockPath).Should().BeFalse();
                    lines.Should().Contain(RemovedMessage);
                }
                else
                {
                    File.ReadAllText(lockPath).Should().Be(content);
                    lines.Should().Contain($"The lock id is not {lockId}, the lock was not removed.");
                }
            }
        }

        // The lock is 26h 25m old
        [Theory]
        [InlineData(26 * 60, true)]
        [InlineData(27 * 60, false)]
        public async Task UnlockCommand_WithOlderThanOnlyRemovesOlderLock(int olderThanMinutes, bool removed)
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var content = CreateLockJson("holder", LockId);
                var lockPath = WriteLock(fileSystem, content);

                (await RunAsync(fileSystem, lockId: null, TimeSpan.FromMinutes(olderThanMinutes), log)).Should().BeTrue();

                var lines = GetLogLines(log);

                if (removed)
                {
                    File.Exists(lockPath).Should().BeFalse();
                    lines.Should().Contain(RemovedMessage);
                }
                else
                {
                    File.ReadAllText(lockPath).Should().Be(content);
                    lines.Should().Contain("The lock is not older than 1d 3h, the lock was not removed.");
                }
            }
        }

        [Fact]
        public async Task UnlockCommand_WithOlderThanUsesFileTimeForLockWithoutDate()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var lockPath = WriteLock(fileSystem, "not json");
                File.SetLastWriteTimeUtc(lockPath, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

                (await RunAsync(fileSystem, lockId: null, TimeSpan.FromDays(2), log)).Should().BeTrue();

                File.Exists(lockPath).Should().BeFalse();
                GetLogLines(log).Should().ContainInOrder(
                    "Message: none",
                    "Created: 2026-01-01 00:00:00Z (2d 5h ago)",
                    NoLockId,
                    RemovedMessage);
            }
        }

        [Fact]
        public async Task UnlockCommand_WithOlderThanKeepsLockWithUnknownCreationTime()
        {
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var client = CreateS3Client();
                client.Setup(c => c.GetObjectAsync(AmazonS3TestUtility.BucketName, AmazonS3FileSystemLock.LockFile, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => CreateGetObjectResponse("{}", "\"1\""));

                (await RunAsync(CreateS3FileSystem(cache, client), lockId: null, TimeSpan.Zero, log)).Should().BeTrue();

                GetLogLines(log).Should().ContainInOrder(
                    $"Lock file: {AmazonS3TestUtility.BucketName}/{AmazonS3FileSystemLock.LockFile}",
                    "Message: none",
                    "Created: unknown",
                    NoLockId,
                    "The lock creation time is unknown, the lock was not removed.");
                client.Verify(c => c.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()), Times.Never());
            }
        }

        [Fact]
        public async Task UnlockCommand_GivenLockReplacedBeforeRemoveKeepsNewLock()
        {
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var client = CreateS3Client();
                client.SetupSequence(c => c.GetObjectAsync(AmazonS3TestUtility.BucketName, AmazonS3FileSystemLock.LockFile, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(CreateGetObjectResponse(CreateLockJson("first holder", LockId), "\"1\""))
                    .ReturnsAsync(CreateGetObjectResponse(CreateLockJson("second holder", "other-lock-id"), "\"2\""));
                client.Setup(c => c.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(AmazonS3TestUtility.S3Exception(HttpStatusCode.PreconditionFailed));

                (await RunAsync(CreateS3FileSystem(cache, client), lockId: null, olderThan: null, log)).Should().BeTrue();

                GetLogLines(log).Should().Contain("The feed lock changed and was not removed. Run 'sleet unlock' again to see the new lock.");
                client.Verify(c => c.DeleteObjectAsync(It.Is<DeleteObjectRequest>(r => r.IfMatch == "\"1\""), It.IsAny<CancellationToken>()), Times.Once());
                client.Verify(c => c.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()), Times.Once());
            }
        }

        [Fact]
        public async Task UnlockCommand_GivenAzureFeedExplainsLockExpires()
        {
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = AzureUnitTestUtility.CreateFileSystem(cache);
                fileSystem.Container.Setup(c => c.ExistsAsync(It.IsAny<CancellationToken>()))
                    .ReturnsAsync(Response.FromValue(true, AzureUnitTestUtility.Response));
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, AzureFileSystemLock.LockFile);
                AzureUnitTestUtility.CreateBlob(fileSystem.Container, AzureFileSystemLock.LockFileMessage);

                (await RunAsync(fileSystem, lockId: null, olderThan: null, log)).Should().BeTrue();

                GetLogLines(log).Should().Contain("This feed type does not have a lock file to remove. Azure feed locks expire a minute after the client holding them stops.");
            }
        }

        private static Task<bool> RunAsync(ISleetFileSystem fileSystem, string lockId, TimeSpan? olderThan, TestLogger log)
        {
            return UnlockCommand.RunAsync(fileSystem, lockId, olderThan, new FixedTimeProvider(Now), log, TestContext.Current.CancellationToken);
        }

        private static string CreateLockJson(string message, string lockId)
        {
            var json = new JObject(
                new JProperty("date", LockDate),
                new JProperty("message", message));

            if (lockId is not null)
            {
                json.Add(new JProperty("lockId", lockId));
            }

            return json.ToString();
        }

        private static string WriteLock(PhysicalFileSystem fileSystem, string content)
        {
            var lockPath = Path.Combine(fileSystem.LocalRoot, PhysicalFileSystemLock.LockFile);
            File.WriteAllText(lockPath, content);
            return lockPath;
        }

        private static Mock<IAmazonS3> CreateS3Client()
        {
            var client = AmazonS3TestUtility.CreateClient();
            client.Setup(c => c.HeadBucketAsync(It.IsAny<HeadBucketRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HeadBucketResponse());
            return client;
        }

        private static AmazonS3FileSystem CreateS3FileSystem(LocalCache cache, Mock<IAmazonS3> client)
        {
            return new AmazonS3FileSystem(cache, AmazonS3TestUtility.RootUri(), AmazonS3TestUtility.RootUri(), client.Object, AmazonS3TestUtility.BucketName, ServerSideEncryptionMethod.None);
        }

        private static GetObjectResponse CreateGetObjectResponse(string content, string etag)
        {
            return new GetObjectResponse { ETag = etag, ResponseStream = new MemoryStream(Encoding.UTF8.GetBytes(content)) };
        }

        private static List<string> GetLogLines(TestLogger log)
        {
            return log.GetMessages().Split('\n').Select(line => line.Trim()).ToList();
        }
    }
}

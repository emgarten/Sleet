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
using AwesomeAssertions;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class AmazonS3FileSystemLockTests
    {
        private const string LockLocation = "test-bucket/.feedlock";
        private const string ValidateAdvice = " Another client may have changed the feed at the same time, run 'sleet validate' to check the feed.";
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 1, 3, 5, 30, 0, TimeSpan.Zero);
        private static readonly string OtherLock = CreateLockJson("other holder", "2026-01-02T03:04:05Z", "other-lock-id");

        [Fact]
        public async Task AmazonS3FileSystemLock_GetLock_WhenAbsentCreatesLockWithIfNoneMatch()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = new AmazonS3TestLock(store.Client.Object, ServerSideEncryptionMethod.AES256, true, log))
            {
                var result = await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken);

                result.Should().BeTrue();
                feedLock.IsLocked.Should().BeTrue();
                var request = store.PutRequests.Should().ContainSingle().Subject;
                request.BucketName.Should().Be(AmazonS3TestUtility.BucketName);
                request.Key.Should().Be(AmazonS3FileSystemLock.LockFile);
                request.IfNoneMatch.Should().Be("*");
                request.Headers.CacheControl.Should().Be("no-store");
                request.ServerSideEncryptionMethod.Should().Be(ServerSideEncryptionMethod.AES256);
                request.DisablePayloadSigning.Should().BeTrue();
                var json = ParseLockJson(request.ContentBody);
                json["message"].Value<string>().Should().Be("holder");
                json["date"].Value<string>().Should().Be("2026-01-03T05:30:00.0000000Z");
                json["lockId"].Value<string>().Should().Be(feedLock.LockId);
            }
        }

        [Theory]
        [InlineData(null, "sleet unlock")]
        [InlineData("other-lock-id", "sleet unlock --lock-id other-lock-id")]
        public async Task AmazonS3FileSystemLock_GetLock_WhenLockedByAnotherClientLogsHolderAndUnlockCommand(string lockId, string unlockCommand)
        {
            var store = new LockObjectStore();
            store.Write(CreateLockJson("other holder", "2026-01-02T03:04:05Z", lockId));
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                var result = await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken);

                result.Should().BeFalse();
                feedLock.IsLocked.Should().BeFalse();
                store.PutRequests.Should().BeEmpty();
                var instructions = $"Run '{unlockCommand}' or delete {LockLocation} to forcibly unlock the feed.";
                log.GetMessages().Should().Contain(
                    $"Waiting to obtain feed lock. Feed is locked by: other holder since: 2026-01-02T03:04:05Z (1d 2h ago). {instructions}");
                log.GetMessages(LogLevel.Error).Should().Contain($"Unable to obtain a lock on the feed. Try again later. {instructions}");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_GetLock_WhenAnotherClientCreatesLockFirstKeepsTheirLock()
        {
            var store = new LockObjectStore();
            store.BeforePut = _ =>
            {
                store.Write(OtherLock);
                return null;
            };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                var result = await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken);

                result.Should().BeFalse();
                store.PutRequests.Should().ContainSingle().Which.IfNoneMatch.Should().Be("*");
                store.Content.Should().Be(OtherLock);
                store.DeleteRequests.Should().BeEmpty();
                log.GetMessages().Should().Contain("Feed is locked by: other holder since: 2026-01-02T03:04:05Z");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_GetLock_WhenCreateResponseIsLostFindsOwnLock()
        {
            var store = new LockObjectStore();
            store.BeforePut = request =>
            {
                // The lock is created but the client gets an error.
                store.Write(request.ContentBody);
                return HttpStatusCode.InternalServerError;
            };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                var result = await feedLock.GetLock(TimeSpan.FromMinutes(1), "holder", TestContext.Current.CancellationToken);

                result.Should().BeTrue();
                store.PutRequests.Should().ContainSingle();
                ParseLockJson(store.Content)["lockId"].Value<string>().Should().Be(feedLock.LockId);
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.BadRequest)]
        [InlineData(HttpStatusCode.NotImplemented)]
        public async Task AmazonS3FileSystemLock_GetLock_WhenConditionalWritesAreNotSupportedFallsBack(HttpStatusCode statusCode)
        {
            var store = new LockObjectStore { ConditionalWriteError = statusCode };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                store.PutRequests.Select(r => r.IfNoneMatch).Should().Equal(new[] { "*", null });
                store.DeleteRequests.Should().ContainSingle().Which.IfMatch.Should().BeNull();
                store.Content.Should().BeNull();
                log.GetMessages(LogLevel.Information).Should().Contain(
                    "test-bucket does not support conditional writes. Two clients that update the feed at the same time may both get the lock.");
                log.GetMessages(LogLevel.Warning).Should().BeEmpty();
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_GetLock_WhenConditionalWriteIsRejectedAfterAnotherClientCreatesLockKeepsTheirLock()
        {
            var store = new LockObjectStore { ConditionalWriteError = HttpStatusCode.BadRequest };
            store.BeforePut = _ =>
            {
                store.Write(OtherLock);
                return null;
            };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                var result = await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken);

                result.Should().BeFalse();
                store.PutRequests.Should().ContainSingle().Which.IfNoneMatch.Should().Be("*");
                store.Content.Should().Be(OtherLock);
                log.GetMessages().Should().Contain("Feed is locked by: other holder since: 2026-01-02T03:04:05Z");
                log.GetMessages().Should().NotContain("does not support conditional writes");
            }
        }

        [Theory]
        [InlineData("RequestTimeout")]
        [InlineData("ExpiredToken")]
        public async Task AmazonS3FileSystemLock_GetLock_WhenConditionalWriteFailsWithTransientErrorThrows(string errorCode)
        {
            var store = new LockObjectStore { ConditionalWriteError = HttpStatusCode.BadRequest, ConditionalWriteErrorCode = errorCode };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                var exception = await Assert.ThrowsAsync<AmazonS3Exception>(async () => await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken));

                exception.ErrorCode.Should().Be(errorCode);
                feedLock.IsLocked.Should().BeFalse();
                store.PutRequests.Should().ContainSingle().Which.IfNoneMatch.Should().Be("*");
                store.Content.Should().BeNull();
                log.GetMessages().Should().NotContain("does not support conditional writes");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_WithoutConditionalWrites_DoesNotSendConditions()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log, conditionalWrites: false))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                store.PutRequests.Should().ContainSingle().Which.IfNoneMatch.Should().BeNull();
                store.PutRequests[0].Headers.CacheControl.Should().Be("no-store");
                store.DeleteRequests.Should().ContainSingle().Which.IfMatch.Should().BeNull();
                store.Content.Should().BeNull();
            }
        }

        // Cloud Storage returns 404 when it deletes a file that doesn't exist, where Amazon S3 returns success.
        [Fact]
        public async Task AmazonS3FileSystemLock_RemoveLockAsync_WhenLockIsRemovedBeforeDeleteReturnsTrue()
        {
            var store = new LockObjectStore { DeleteMissingError = HttpStatusCode.NotFound };
            store.Write(OtherLock);
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log, conditionalWrites: false))
            {
                var info = await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken);
                store.BeforeDelete = store.Clear;

                (await feedLock.RemoveLockAsync(info, TestContext.Current.CancellationToken)).Should().BeTrue();
                store.DeleteRequests.Should().ContainSingle();
                store.Content.Should().BeNull();
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AmazonS3FileSystemLock_Release_DeletesOwnLockWithIfMatch(bool releaseAsync)
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                var etag = store.ETag;

                if (releaseAsync)
                {
                    await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);
                }
                else
                {
                    feedLock.Release();
                }

                feedLock.IsLocked.Should().BeFalse();
                store.Content.Should().BeNull();
                var request = store.DeleteRequests.Should().ContainSingle().Subject;
                request.BucketName.Should().Be(AmazonS3TestUtility.BucketName);
                request.Key.Should().Be(AmazonS3FileSystemLock.LockFile);
                request.IfMatch.Should().Be(etag);
                log.GetMessages(LogLevel.Warning).Should().BeEmpty();
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenLockWasRemovedWarns()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                store.Clear();

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                feedLock.IsLocked.Should().BeFalse();
                store.DeleteRequests.Should().BeEmpty();
                log.GetMessages(LogLevel.Warning).Should().Contain(
                    $"The feed lock {LockLocation} was removed while this client held it.{ValidateAdvice}");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenLockWasReplacedKeepsNewLock()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                store.Write(OtherLock);

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                feedLock.IsLocked.Should().BeFalse();
                store.Content.Should().Be(OtherLock);
                store.DeleteRequests.Should().BeEmpty();
                log.GetMessages(LogLevel.Warning).Should().Contain(
                    $"The feed lock {LockLocation} was replaced by another client while this client held it, the new lock was not removed.{ValidateAdvice}");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenLockIsReplacedBeforeDeleteKeepsNewLock()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                var etag = store.ETag;
                store.BeforeDelete = () => store.Write(OtherLock);

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                feedLock.IsLocked.Should().BeFalse();
                store.Content.Should().Be(OtherLock);
                store.DeleteRequests.Should().ContainSingle().Which.IfMatch.Should().Be(etag);
                log.GetMessages(LogLevel.Warning).Should().Contain(
                    $"The feed lock {LockLocation} was replaced by another client while this client held it, the new lock was not removed.{ValidateAdvice}");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenConditionalDeleteFailsDeletesUnchangedLock()
        {
            var store = new LockObjectStore { ConditionalDeleteError = HttpStatusCode.NotImplemented };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                var etag = store.ETag;

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                feedLock.IsLocked.Should().BeFalse();
                store.Content.Should().BeNull();
                store.DeleteRequests.Select(r => r.IfMatch).Should().Equal(new[] { etag, null });
                log.GetMessages(LogLevel.Warning).Should().BeEmpty();
            }
        }

        [Theory]
        [InlineData(HttpStatusCode.ServiceUnavailable)]
        [InlineData(HttpStatusCode.Conflict)]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenLockIsReplacedAfterTransientDeleteErrorKeepsNewLock(HttpStatusCode statusCode)
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                var etag = store.ETag;

                // The first delete fails, and another client replaces the lock before the next delete.
                store.BeforeDelete = () =>
                {
                    store.BeforeDelete = () => store.Write(OtherLock);
                    throw AmazonS3TestUtility.S3Exception(statusCode);
                };

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                feedLock.IsLocked.Should().BeFalse();
                store.Content.Should().Be(OtherLock);
                store.DeleteRequests.Select(r => r.IfMatch).Should().Equal(new[] { etag, etag });
                log.GetMessages(LogLevel.Warning).Should().Contain(
                    $"The feed lock {LockLocation} was replaced by another client while this client held it, the new lock was not removed.{ValidateAdvice}");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_ReleaseAsync_WhenConditionalDeleteFailsWithTransientErrorKeepsLock()
        {
            var store = new LockObjectStore { ConditionalDeleteError = HttpStatusCode.ServiceUnavailable };
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLock(TimeSpan.Zero, "holder", TestContext.Current.CancellationToken)).Should().BeTrue();
                var content = store.Content;
                var etag = store.ETag;

                await feedLock.ReleaseAsync(TestContext.Current.CancellationToken);

                store.Content.Should().Be(content);
                store.DeleteRequests.Select(r => r.IfMatch).Should().Equal(new[] { etag, etag });
                log.GetMessages(LogLevel.Warning).Should().Contain($"Unable to clean up lock: {LockLocation} due to: failed");
            }
        }

        [Fact]
        public async Task AmazonS3FileSystemLock_GetLockInfoAsync_ReturnsLockFileDetails()
        {
            var store = new LockObjectStore();
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log))
            {
                (await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken)).Should().BeNull();

                store.Write(OtherLock);
                var info = await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken);

                info.Location.Should().Be(LockLocation);
                info.LockId.Should().Be("other-lock-id");
                info.Message.Should().Be("other holder");
                info.Date.Should().Be("2026-01-02T03:04:05Z");
                info.Created.Should().Be(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

                // Without a date in the lock file the object time is used.
                store.Write("not json");
                info = await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken);

                info.LockId.Should().BeNull();
                info.Message.Should().BeNull();
                info.Created.Should().Be(new DateTimeOffset(store.LastModified));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task AmazonS3FileSystemLock_RemoveLockAsync_RemovesOnlyTheLockThatWasRead(bool conditionalWrites)
        {
            var store = new LockObjectStore();
            store.Write(OtherLock);
            var log = new TestLogger();
            using (var feedLock = CreateLock(store, log, conditionalWrites))
            {
                var info = await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken);
                var newLock = CreateLockJson("new holder", "2026-01-03T05:00:00Z", "new-lock-id");
                store.Write(newLock);

                (await feedLock.RemoveLockAsync(info, TestContext.Current.CancellationToken)).Should().BeFalse();
                store.Content.Should().Be(newLock);

                info = await feedLock.GetLockInfoAsync(TestContext.Current.CancellationToken);

                (await feedLock.RemoveLockAsync(info, TestContext.Current.CancellationToken)).Should().BeTrue();
                store.Content.Should().BeNull();
            }
        }

        private static AmazonS3TestLock CreateLock(LockObjectStore store, ILogger log, bool conditionalWrites = true)
        {
            return new AmazonS3TestLock(store.Client.Object, ServerSideEncryptionMethod.None, false, log, conditionalWrites);
        }

        private static string CreateLockJson(string message, string date, string lockId)
        {
            var json = new JObject
            {
                { "date", date },
                { "message", message }
            };

            if (lockId is not null)
            {
                json.Add("lockId", lockId);
            }

            return json.ToString();
        }

        private static JObject ParseLockJson(string text)
        {
            return JsonConvert.DeserializeObject<JObject>(text, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });
        }

        /// <summary>
        /// Mock S3 client that stores the lock object and applies If-None-Match and If-Match.
        /// </summary>
        private sealed class LockObjectStore
        {
            private int _version;

            public LockObjectStore()
            {
                Client = AmazonS3TestUtility.CreateClient();
                Client.Setup(c => c.ListObjectsV2Async(It.IsAny<ListObjectsV2Request>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(() => new ListObjectsV2Response
                    {
                        S3Objects = Content is null
                            ? new List<S3Object>()
                            : new List<S3Object> { new S3Object { Key = AmazonS3FileSystemLock.LockFile } }
                    });
                Client.Setup(c => c.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
                    .Returns((PutObjectRequest request, CancellationToken _) => PutAsync(request));
                Client.Setup(c => c.GetObjectAsync(AmazonS3TestUtility.BucketName, AmazonS3FileSystemLock.LockFile, It.IsAny<CancellationToken>()))
                    .Returns(() => GetAsync());
                Client.Setup(c => c.DeleteObjectAsync(It.IsAny<DeleteObjectRequest>(), It.IsAny<CancellationToken>()))
                    .Returns((DeleteObjectRequest request, CancellationToken _) => DeleteAsync(request));
            }

            public Mock<IAmazonS3> Client { get; }

            public string Content { get; private set; }

            public string ETag { get; private set; }

            public DateTime LastModified { get; } = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

            public List<PutObjectRequest> PutRequests { get; } = new List<PutObjectRequest>();

            public List<DeleteObjectRequest> DeleteRequests { get; } = new List<DeleteObjectRequest>();

            // Error for PUT requests with If-None-Match.
            public HttpStatusCode? ConditionalWriteError { get; set; }

            // S3 error code for ConditionalWriteError.
            public string ConditionalWriteErrorCode { get; set; }

            // Error for DELETE requests with If-Match.
            public HttpStatusCode? ConditionalDeleteError { get; set; }

            // Error for DELETE requests without If-Match when there is no lock.
            public HttpStatusCode? DeleteMissingError { get; set; }

            // Runs once before the next PUT, a returned status code fails the request.
            public Func<PutObjectRequest, HttpStatusCode?> BeforePut { get; set; }

            // Runs once before the next DELETE.
            public Action BeforeDelete { get; set; }

            public void Write(string content)
            {
                Content = content;
                ETag = $"\"{++_version}\"";
            }

            public void Clear()
            {
                Content = null;
                ETag = null;
            }

            private Task<PutObjectResponse> PutAsync(PutObjectRequest request)
            {
                PutRequests.Add(request);

                var beforePut = BeforePut;
                BeforePut = null;
                var error = beforePut?.Invoke(request);
                string errorCode = null;

                if (error is null && request.IfNoneMatch == "*")
                {
                    if (ConditionalWriteError.HasValue)
                    {
                        error = ConditionalWriteError;
                        errorCode = ConditionalWriteErrorCode;
                    }
                    else if (Content is not null)
                    {
                        error = HttpStatusCode.PreconditionFailed;
                    }
                }

                if (error.HasValue)
                {
                    return Task.FromException<PutObjectResponse>(AmazonS3TestUtility.S3Exception(error.Value, errorCode: errorCode));
                }

                Write(request.ContentBody);
                return Task.FromResult(new PutObjectResponse { ETag = ETag });
            }

            private Task<GetObjectResponse> GetAsync()
            {
                if (Content is null)
                {
                    return Task.FromException<GetObjectResponse>(AmazonS3TestUtility.S3Exception(HttpStatusCode.NotFound));
                }

                return Task.FromResult(new GetObjectResponse
                {
                    ETag = ETag,
                    LastModified = LastModified,
                    ResponseStream = new MemoryStream(Encoding.UTF8.GetBytes(Content))
                });
            }

            private Task<DeleteObjectResponse> DeleteAsync(DeleteObjectRequest request)
            {
                DeleteRequests.Add(request);

                var beforeDelete = BeforeDelete;
                BeforeDelete = null;
                beforeDelete?.Invoke();

                HttpStatusCode? error = null;

                if (!string.IsNullOrEmpty(request.IfMatch))
                {
                    if (ConditionalDeleteError.HasValue)
                    {
                        error = ConditionalDeleteError;
                    }
                    else if (Content is null)
                    {
                        error = HttpStatusCode.NotFound;
                    }
                    else if (request.IfMatch != ETag)
                    {
                        error = HttpStatusCode.PreconditionFailed;
                    }
                }
                else if (Content is null)
                {
                    error = DeleteMissingError;
                }

                if (error.HasValue)
                {
                    return Task.FromException<DeleteObjectResponse>(AmazonS3TestUtility.S3Exception(error.Value));
                }

                Clear();
                return Task.FromResult(new DeleteObjectResponse());
            }
        }

        private sealed class AmazonS3TestLock : AmazonS3FileSystemLock
        {
            public AmazonS3TestLock(IAmazonS3 client, ServerSideEncryptionMethod serverSideEncryptionMethod, bool disablePayloadSigning, ILogger log, bool conditionalWrites = true)
                : base(client, AmazonS3TestUtility.BucketName, serverSideEncryptionMethod, disablePayloadSigning, conditionalWrites, log)
            {
            }

            protected override TimeSpan WaitBetweenAttempts => TimeSpan.FromMilliseconds(1);

            protected override TimeProvider TimeProvider { get; } = new FixedTimeProvider(Now);
        }
    }
}

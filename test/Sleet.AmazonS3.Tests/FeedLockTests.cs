using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using AwesomeAssertions;
using NuGet.Common;
using NuGet.Test.Helpers;
using Xunit;

namespace Sleet.AmazonS3.Tests
{
    public class FeedLockTests
    {
        [AmazonS3Fact]
        public async Task GivenAnotherClientCreatesTheLockFirstVerifyTheConditionalWriteIsRejected()
        {
            Assert.SkipWhen(AmazonS3TestContext.IsGoogleCloudStorage, "Cloud Storage ignores If-None-Match on uploads, so the gcs provider can't create the lock atomically.");

            var token = TestContext.Current.CancellationToken;

            await using (var testContext = new AmazonS3TestContext())
            {
                await testContext.InitAsync();

                using (var firstClient = AmazonS3TestContext.CreateClient())
                using (var firstLock = new SingleAttemptLock(firstClient, testContext.BucketName, testContext.Logger))
                {
                    var firstResult = false;

                    // Both clients find no lock, then the first client creates it before the racing client writes it
                    using (var racingClient = new BeforeLockWriteClient(async () => firstResult = await firstLock.GetLock(TimeSpan.Zero, "first", token)))
                    using (var racingLock = new SingleAttemptLock(racingClient, testContext.BucketName, testContext.Logger))
                    {
                        (await racingLock.GetLock(TimeSpan.Zero, "racing", token)).Should().BeFalse();

                        firstResult.Should().BeTrue();

                        // Sleet also gives up if the service rejects the header and then finds the lock, so check the service's response
                        racingClient.WriteError.Should().NotBeNull("the service must reject the conditional write of an existing lock");
                        racingClient.WriteError.StatusCode.Should().BeOneOf(HttpStatusCode.PreconditionFailed, HttpStatusCode.Conflict);

                        (await racingLock.GetLockInfoAsync(token)).LockId.Should().Be(firstLock.LockId);
                    }

                    firstLock.Release();

                    (await firstLock.GetLockInfoAsync(token)).Should().BeNull();
                }

                await testContext.CleanupAsync();
            }
        }

        [AmazonS3Fact]
        public async Task GivenALockRemovedWithUnlockVerifyTheClientThatHeldItKeepsTheNewLock()
        {
            var token = TestContext.Current.CancellationToken;

            await using (var testContext = new AmazonS3TestContext())
            {
                await testContext.InitAsync();

                var fileSystem = testContext.FileSystem;
                var log = new TestLogger();

                using (var stuckLock = fileSystem.CreateLock(log))
                using (var newLock = fileSystem.CreateLock(log))
                {
                    (await stuckLock.GetLock(TimeSpan.Zero, "stuck push", token)).Should().BeTrue();
                    var stuckLockId = (await stuckLock.GetLockInfoAsync(token)).LockId;
                    stuckLockId.Should().NotBeNullOrEmpty();

                    (await UnlockCommand.RunAsync(fileSystem, "other-lock-id", olderThan: null, TimeProvider.System, log, token)).Should().BeTrue();

                    log.GetMessages().Should().Contain("The lock id is not other-lock-id, the lock was not removed.");
                    (await stuckLock.GetLockInfoAsync(token)).LockId.Should().Be(stuckLockId);

                    (await UnlockCommand.RunAsync(fileSystem, stuckLockId, olderThan: null, TimeProvider.System, log, token)).Should().BeTrue();

                    log.GetMessages().Should().Contain("Removed the feed lock.");
                    (await stuckLock.GetLockInfoAsync(token)).Should().BeNull();

                    (await newLock.GetLock(TimeSpan.Zero, "new push", token)).Should().BeTrue();

                    // The client that held the removed lock finishes, it must not remove the new lock
                    stuckLock.Release();

                    log.GetMessages().Should().Contain("was replaced by another client while this client held it, the new lock was not removed.");
                    (await newLock.GetLockInfoAsync(token)).Message.Should().Be("new push");

                    newLock.Release();

                    (await newLock.GetLockInfoAsync(token)).Should().BeNull();
                }

                await testContext.CleanupAsync();
            }
        }

        /// <summary>
        /// A feed lock that tries to create the lock once, instead of waiting 30 seconds before it gives up.
        /// </summary>
        private sealed class SingleAttemptLock : AmazonS3FileSystemLock
        {
            public SingleAttemptLock(IAmazonS3 client, string bucketName, ILogger log)
                : base(client, bucketName, ServerSideEncryptionMethod.None, AmazonS3TestContext.DisablePayloadSigning, conditionalWrites: true, log)
            {
            }

            protected override TimeSpan WaitBetweenAttempts => TimeSpan.Zero;
        }

        /// <summary>
        /// A client that runs an action after it checked that there is no lock, just before it sends its conditional write of the lock.
        /// </summary>
        private sealed class BeforeLockWriteClient : AmazonS3Client
        {
            private Func<Task> beforeLockWrite;

            public BeforeLockWriteClient(Func<Task> beforeLockWrite)
                : base(AmazonS3TestContext.AccessKeyId, AmazonS3TestContext.SecretAccessKey, AmazonS3TestContext.CreateConfig())
            {
                this.beforeLockWrite = beforeLockWrite;
            }

            /// <summary>
            /// The error the service returned for the conditional write of the lock.
            /// </summary>
            public AmazonS3Exception WriteError { get; private set; }

            public override async Task<PutObjectResponse> PutObjectAsync(PutObjectRequest request, CancellationToken cancellationToken = default)
            {
                var action = beforeLockWrite;

                if (action is null || request.Key != AmazonS3FileSystemLock.LockFile || request.IfNoneMatch != "*")
                {
                    return await base.PutObjectAsync(request, cancellationToken);
                }

                beforeLockWrite = null;
                await action();

                try
                {
                    return await base.PutObjectAsync(request, cancellationToken);
                }
                catch (AmazonS3Exception ex)
                {
                    WriteError = ex;
                    throw;
                }
            }
        }
    }
}

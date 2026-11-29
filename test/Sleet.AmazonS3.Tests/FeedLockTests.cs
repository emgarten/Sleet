using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Amazon.S3;
using AwesomeAssertions;
using NuGet.Common;
using NuGet.Test.Helpers;
using Xunit;

namespace Sleet.AmazonS3.Tests
{
    public class FeedLockTests
    {
        [AmazonS3Fact]
        public async Task GivenClientsRacingForTheFeedLockVerifyOnlyOneGetsIt()
        {
            Assert.SkipWhen(AmazonS3TestContext.IsGoogleCloudStorage, "Cloud Storage ignores If-None-Match on uploads, so the gcs provider can't create the lock atomically.");

            var token = TestContext.Current.CancellationToken;

            await using (var testContext = new AmazonS3TestContext())
            {
                await testContext.InitAsync();

                // Separate clients, like separate machines that push to the feed at the same time
                var clients = Enumerable.Range(0, 8).Select(_ => AmazonS3TestContext.CreateClient()).ToList();
                var locks = clients.Select(client => new SingleAttemptLock(client, testContext.BucketName, testContext.Logger)).ToList();

                try
                {
                    var winners = new List<SingleAttemptLock>();

                    // Amazon S3 can reject conditional writes that arrive at the same time with 409, so a round may end
                    // without a winner. Try again until a client gets the lock, the lock is never released in between.
                    for (var round = 0; round < 5 && winners.Count == 0; round++)
                    {
                        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        var attempts = locks.Select(async feedLock =>
                        {
                            await start.Task;
                            return await feedLock.GetLock(TimeSpan.Zero, "race", token);
                        }).ToList();

                        start.SetResult();
                        var results = await Task.WhenAll(attempts);

                        winners.AddRange(locks.Where((_, i) => results[i]));
                    }

                    winners.Should().ContainSingle("only one client can hold the feed lock");

                    var winner = winners[0];
                    (await winner.GetLockInfoAsync(token)).LockId.Should().Be(winner.LockId);

                    winner.Release();

                    (await winner.GetLockInfoAsync(token)).Should().BeNull();
                }
                finally
                {
                    locks.ForEach(feedLock => feedLock.Dispose());
                    clients.ForEach(client => client.Dispose());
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
    }
}

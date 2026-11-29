using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    // Some tests change the working directory to verify that it is not used for the lock.
    [Collection(WorkingDirectoryCollection.Name)]
    public class PhysicalFileSystemLockTests
    {
        [Fact]
        public async Task PhysicalFileSystemLock_WaitingClientShowsHolderMessage()
        {
            using (var target = new TestFolder())
            {
                var waiterLog = new TestLogger();
                var lockPath = Path.Combine(target.Root, PhysicalFileSystemLock.LockFile);

                using (var holder = new PhysicalFileSystemLock(lockPath, new TestLogger()))
                using (var waiter = new PhysicalFileSystemLock(lockPath, waiterLog))
                {
                    (await holder.GetLock(TimeSpan.FromSeconds(1), "holder message", TestContext.Current.CancellationToken)).Should().BeTrue();
                    (await waiter.GetLock(TimeSpan.Zero, "waiter message", TestContext.Current.CancellationToken)).Should().BeFalse();

                    var messages = waiterLog.GetMessages();
                    messages.Should().Contain("Feed is locked by: holder message since: ");
                    messages.Should().NotContain("waiter message");
                    messages.Should().Contain($"Run 'sleet unlock --lock-id {holder.LockId}' or delete {PhysicalFileSystemLock.LockFile} to forcibly unlock the feed.");
                    messages.Should().Contain("Unable to obtain a lock on the feed.");
                    waiter.IsLocked.Should().BeFalse();
                }
            }
        }

        [Fact]
        public async Task PhysicalFileSystemLock_LockFileInWorkingDirectoryDoesNotBlockFeed()
        {
            using (var workingDir = new TestFolder())
            using (var target = new TestFolder())
            {
                var unrelatedLock = new JObject(
                    new JProperty("date", DateTime.UtcNow.ToString("o")),
                    new JProperty("message", "unrelated feed"));
                File.WriteAllText(Path.Combine(workingDir.Root, PhysicalFileSystemLock.LockFile), unrelatedLock.ToString());

                var originalDir = Directory.GetCurrentDirectory();

                try
                {
                    Directory.SetCurrentDirectory(workingDir.Root);

                    using (var feedLock = new PhysicalFileSystemLock(Path.Combine(target.Root, PhysicalFileSystemLock.LockFile), new TestLogger()))
                    {
                        (await feedLock.GetLock(TimeSpan.FromSeconds(5), "message", TestContext.Current.CancellationToken)).Should().BeTrue();
                    }
                }
                finally
                {
                    Directory.SetCurrentDirectory(originalDir);
                }
            }
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("")]
        [InlineData("not json")]
        public async Task PhysicalFileSystemLock_LockFileWithoutMessageIsNotReplaced(string content)
        {
            using (var target = new TestFolder())
            {
                var log = new TestLogger();
                var lockPath = Path.Combine(target.Root, PhysicalFileSystemLock.LockFile);
                File.WriteAllText(lockPath, content);

                using (var feedLock = new PhysicalFileSystemLock(lockPath, log))
                {
                    (await feedLock.GetLock(TimeSpan.Zero, "message", TestContext.Current.CancellationToken)).Should().BeFalse();
                }

                log.GetMessages().Should().Contain("Client holding the lock did not provide a message");
                File.ReadAllText(lockPath).Should().Be(content);
            }
        }

        [Fact]
        public async Task PhysicalFileSystemLock_DisposeReleasesLock()
        {
            using (var target = new TestFolder())
            {
                // The lock directory is created if needed.
                var lockPath = Path.Combine(target.Root, "feed", PhysicalFileSystemLock.LockFile);
                var feedLock = new PhysicalFileSystemLock(lockPath, new TestLogger());

                (await feedLock.GetLock(TimeSpan.FromSeconds(1), "lock message", TestContext.Current.CancellationToken)).Should().BeTrue();
                feedLock.IsLocked.Should().BeTrue();

                var json = JObject.Parse(File.ReadAllText(lockPath));
                json["message"].ToString().Should().Be("lock message");
                json["pid"].ToObject<int>().Should().Be(Environment.ProcessId);
                json["lockId"].ToString().Should().Be(feedLock.LockId);

                feedLock.Dispose();

                feedLock.IsLocked.Should().BeFalse();
                File.Exists(lockPath).Should().BeFalse();
            }
        }

        [Fact]
        public async Task PhysicalFileSystemLock_ReleaseAfterLockFileWasRemovedWarnsAndReleasesLock()
        {
            using (var target = new TestFolder())
            {
                var log = new TestLogger();
                var lockPath = Path.Combine(target.Root, PhysicalFileSystemLock.LockFile);
                var feedLock = new PhysicalFileSystemLock(lockPath, log);

                (await feedLock.GetLock(TimeSpan.FromSeconds(1), "lock message", TestContext.Current.CancellationToken)).Should().BeTrue();

                // Simulate the feed being forcibly unlocked while the lock is held.
                File.Delete(lockPath);

                feedLock.Release();

                feedLock.IsLocked.Should().BeFalse();
                File.Exists(lockPath).Should().BeFalse();
                log.GetMessages(LogLevel.Warning).Should().Contain($"The feed lock {lockPath} was removed while this client held it. Another client may have changed the feed at the same time, run 'sleet validate' to check the feed.");
            }
        }

        [Fact]
        public async Task PhysicalFileSystemLock_ReleaseAfterLockFileWasReplacedKeepsNewLock()
        {
            using (var target = new TestFolder())
            {
                var log = new TestLogger();
                var lockPath = Path.Combine(target.Root, PhysicalFileSystemLock.LockFile);
                var feedLock = new PhysicalFileSystemLock(lockPath, log);

                (await feedLock.GetLock(TimeSpan.FromSeconds(1), "lock message", TestContext.Current.CancellationToken)).Should().BeTrue();

                // Simulate the feed being forcibly unlocked and then locked by another client.
                var otherLock = new JObject(
                    new JProperty("date", "2026-01-02T03:04:05Z"),
                    new JProperty("message", "other holder"),
                    new JProperty("lockId", "other-lock-id")).ToString();
                File.WriteAllText(lockPath, otherLock);

                feedLock.Release();

                feedLock.IsLocked.Should().BeFalse();
                File.ReadAllText(lockPath).Should().Be(otherLock);
                log.GetMessages(LogLevel.Warning).Should().Contain($"The feed lock {lockPath} was replaced by another client while this client held it, the new lock was not removed. Another client may have changed the feed at the same time, run 'sleet validate' to check the feed.");
            }
        }

        [Fact]
        public async Task PhysicalFileSystemLock_ReleaseRetriesWhileLockFileIsInUse()
        {
            using (var target = new TestFolder())
            {
                var token = TestContext.Current.CancellationToken;
                var log = new TestLogger();
                var lockPath = Path.Combine(target.Root, PhysicalFileSystemLock.LockFile);
                var feedLock = new PhysicalFileSystemLock(lockPath, log);

                (await feedLock.GetLock(TimeSpan.FromSeconds(1), "lock message", token)).Should().BeTrue();

                // A waiting client reads the lock file to show its message. On Windows this blocks the
                // delete until the file is closed, so the release has to retry instead of giving up.
                using (var waitingClientRead = File.OpenRead(lockPath))
                {
                    var closeRead = Task.Run(async () =>
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(500), token);
                        waitingClientRead.Dispose();
                    }, token);

                    feedLock.Release();
                    await closeRead;
                }

                feedLock.IsLocked.Should().BeFalse();
                File.Exists(lockPath).Should().BeFalse();
                log.GetMessages(LogLevel.Warning).Should().BeEmpty();
            }
        }
    }
}

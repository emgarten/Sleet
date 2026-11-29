using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    public class FileSystemLockTests
    {
        [Fact]
        public async Task FileSystemLock_VerifyMessageShownInLog()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var log2 = new TestLogger();
                var fileSystem1 = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                var lockMessage = Guid.NewGuid().ToString();

                await InitCommand.RunAsync(settings, fileSystem1, log);

                var lockObj1 = await SourceUtility.VerifyInitAndLock(settings, fileSystem1, lockMessage, log, CancellationToken.None);
                lockObj1.IsLocked.Should().BeTrue();

                var lockObj2Task = Task.Run(async () => await SourceUtility.VerifyInitAndLock(settings, fileSystem2, lockMessage, log2, CancellationToken.None));

                while (!log2.GetMessages().Contains($"Feed is locked by: {lockMessage}"))
                {
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                }

                lockObj1.Release();
                var lockObj2 = await lockObj2Task;

                while (!lockObj2.IsLocked)
                {
                    await Task.Delay(10, TestContext.Current.CancellationToken);
                }

                lockObj1.IsLocked.Should().BeFalse();
                lockObj2.IsLocked.Should().BeTrue();
            }
        }

        [Fact]
        public async Task FileSystemLock_VerifyMessage()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                var lockMessage = Guid.NewGuid().ToString();

                await InitCommand.RunAsync(settings, fileSystem, log);

                var lockObj = await SourceUtility.VerifyInitAndLock(settings, fileSystem, lockMessage, log, CancellationToken.None);
                lockObj.IsLocked.Should().BeTrue();

                var path = Path.Combine(target.Root, ".lock");
                var json = JObject.Parse(File.ReadAllText(path));

                json["message"].ToString().Should().Be(lockMessage);
                json["date"].ToString().Should().NotBeNullOrEmpty();
                json["pid"].ToString().Should().NotBeNullOrEmpty();
            }
        }

        [Fact]
        public async Task FileSystemLock_VerifyMessageFromSettings()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));
                var settings = new LocalSettings();
                settings.FeedLockMessage = "FROMSETTINGS!!";
                var lockMessage = Guid.NewGuid().ToString();

                await InitCommand.RunAsync(settings, fileSystem, log);

                var lockObj = await SourceUtility.VerifyInitAndLock(settings, fileSystem, lockMessage, log, CancellationToken.None);
                lockObj.IsLocked.Should().BeTrue();

                var path = Path.Combine(target.Root, ".lock");
                var json = JObject.Parse(File.ReadAllText(path));

                json["message"].ToString().Should().Be("FROMSETTINGS!!");
                json["date"].ToString().Should().NotBeNullOrEmpty();
                json["pid"].ToString().Should().NotBeNullOrEmpty();
            }
        }

        [Fact]
        public async Task FileSystemLock_SameFileSystemAsync()
        {
            using (var target = new TestFolder())
            using (var cache = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(target.Root));

                var lock1 = fileSystem.CreateLock(log);
                var lock2 = fileSystem.CreateLock(log);
                var lock3 = fileSystem.CreateLock(log);

                // Act
                var lock1Result = await lock1.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);
                var lock2Result = await lock2.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);
                var lock3Result = await lock3.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);

                // Assert
                Assert.True(lock1Result);
                Assert.False(lock2Result);
                Assert.False(lock2Result);

                // Act
                lock1.Release();

                lock2Result = await lock2.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);
                lock3Result = await lock3.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);

                // Assert
                Assert.True(lock2Result);
                Assert.False(lock3Result);
            }
        }

        [Fact]
        public async Task FileSystemLock_DifferentFileSystemsAsync()
        {
            using (var target = new TestFolder())
            using (var cache1 = new LocalCache())
            using (var cache2 = new LocalCache())
            {
                // Arrange
                var log = new TestLogger();
                var fileSystem1 = new PhysicalFileSystem(cache1, UriUtility.CreateUri(target.Root));
                var fileSystem2 = new PhysicalFileSystem(cache2, UriUtility.CreateUri(target.Root));

                var lock1 = fileSystem1.CreateLock(log);
                var lock2 = fileSystem2.CreateLock(log);

                // Act 1
                var lock1Result = await lock1.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);
                var lock2Result = await lock2.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);

                // Assert 1
                Assert.True(lock1Result);
                Assert.False(lock2Result);

                // Act 2
                lock1.Release();

                lock2Result = await lock2.GetLock(TimeSpan.FromSeconds(1), string.Empty, CancellationToken.None);

                // Assert 2
                Assert.True(lock2Result);
            }
        }

        [Fact]
        public async Task FileSystemLock_MultipleThreadsAsync()
        {
            using (var target = new TestFolder())
            {
                // Arrange
                var tasks = new List<Task<bool>>();
                var data = new ConcurrentDictionary<string, object>();

                // Act
                for (var i = 0; i < 100; i++)
                {
                    tasks.Add(Task.Run(async () => await ThreadWork(data, target.Root)));
                }

                // Assert
                foreach (var task in tasks)
                {
                    Assert.True(await task);
                }
            }
        }

        [Fact]
        public async Task FileSystemLock_GetLock_WhileWaitingLogsTheHolderEveryFiveMinutes()
        {
            var log = new TestLogger();

            using (var feedLock = new HeldByAnotherClientLock(log))
            {
                var result = await feedLock.GetLock(TimeSpan.FromMinutes(12), "waiter", TestContext.Current.CancellationToken);

                result.Should().BeFalse();
                feedLock.Attempts.Should().Be(12);
                log.Messages
                    .Select(entry => entry.Message)
                    .Where(message => message.StartsWith("Waiting to obtain feed lock.", StringComparison.Ordinal))
                    .Should().Equal(
                    "Waiting to obtain feed lock. Feed is locked by: attempt 1 since: 2026-01-03T05:30:00Z (1m ago).",
                    "Waiting to obtain feed lock. Feed is locked by: attempt 6 since: 2026-01-03T05:30:00Z (6m ago).",
                    "Waiting to obtain feed lock. Feed is locked by: attempt 11 since: 2026-01-03T05:30:00Z (11m ago).");
            }
        }

        private static async Task<bool> ThreadWork(ConcurrentDictionary<string, object> data, string root)
        {
            using (var cache = new LocalCache())
            {
                var log = new TestLogger();
                var fileSystem = new PhysicalFileSystem(cache, UriUtility.CreateUri(root));

                var lockData = fileSystem.CreateLock(log);

                var result = await lockData.GetLock(TimeSpan.FromMinutes(1), string.Empty, CancellationToken.None);

                try
                {
                    var obj = new object();
                    if (!data.TryAdd("test", obj)
                        || !data.TryRemove("test", out obj))
                    {
                        return false;
                    }
                }
                finally
                {
                    lockData.Release();
                }
            }

            return true;
        }

        /// <summary>
        /// A lock that another client never releases. Each attempt to get it takes a minute on the lock's clock.
        /// </summary>
        private sealed class HeldByAnotherClientLock : FileSystemLockBase
        {
            private readonly ManualTimeProvider _timeProvider = new ManualTimeProvider(new DateTimeOffset(2026, 1, 3, 5, 30, 0, TimeSpan.Zero));

            public HeldByAnotherClientLock(NuGet.Common.ILogger log)
                : base(log)
            {
            }

            public int Attempts { get; private set; }

            protected override TimeSpan WaitBetweenAttempts => TimeSpan.Zero;

            protected override TimeProvider TimeProvider => _timeProvider;

            protected override Task<Tuple<bool, JObject>> TryObtainLockAsync(string lockMessage, CancellationToken token)
            {
                Attempts++;
                _timeProvider.Advance(TimeSpan.FromMinutes(1));

                var holder = new JObject(
                    new JProperty("date", "2026-01-03T05:30:00Z"),
                    new JProperty("message", $"attempt {Attempts}"));

                return Task.FromResult(Tuple.Create(false, holder));
            }

            public override void Release()
            {
            }
        }

        /// <summary>
        /// A clock that only moves when the test advances it.
        /// </summary>
        private sealed class ManualTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            public ManualTimeProvider(DateTimeOffset now)
            {
                _now = now;
            }

            public override long TimestampFrequency => TimeSpan.TicksPerSecond;

            public void Advance(TimeSpan time)
            {
                _now += time;
            }

            public override DateTimeOffset GetUtcNow()
            {
                return _now;
            }

            public override long GetTimestamp()
            {
                return _now.UtcTicks;
            }
        }
    }
}
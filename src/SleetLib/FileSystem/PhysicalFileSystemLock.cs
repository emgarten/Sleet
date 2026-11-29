using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;

namespace Sleet
{
    public class PhysicalFileSystemLock : FileSystemLockBase
    {
        public const string LockFile = ".lock";

        public PhysicalFileSystemLock(string path, ILogger log)
            : base(log)
        {
            LockPath = path;
        }

        public string LockPath { get; }

        protected override TimeSpan WaitBetweenAttempts => TimeSpan.FromMilliseconds(200);

        protected override async Task<Tuple<bool, JObject>> TryObtainLockAsync(string lockMessage, CancellationToken token)
        {
            var result = false;
            var json = new JObject();

            try
            {
                // Read the file directly since the lock holder may remove it at any time.
                var existing = ReadLockText();

                if (existing is not null)
                {
                    json = FeedLockInfo.ParseJson(existing);
                }
                else
                {
                    // Obtain the lock
                    var lockDir = Path.GetDirectoryName(LockPath);
                    if (lockDir is not null)
                    {
                        Directory.CreateDirectory(lockDir);
                    }

                    var newLock = GetLockJson(lockMessage);
                    newLock.Add(new JProperty("pid", Environment.ProcessId));

                    using (var stream = new FileStream(LockPath, FileMode.CreateNew))
                    {
                        await JsonUtility.WriteJsonAsync(newLock, stream);
                    }

                    json = newLock;
                    result = true;
                }
            }
            catch (Exception ex)
            {
                // Ignore and retry
                ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Debug);
            }

            return Tuple.Create(result, json);
        }

        protected override string GetManualUnlockInstructions(string? lockId)
        {
            return $"Run '{GetUnlockCommand(lockId)}' or delete {LockFile} to forcibly unlock the feed.";
        }

        public override bool CanRemoveLock => true;

        public override Task<FeedLockInfo?> GetLockInfoAsync(CancellationToken token)
        {
            FeedLockInfo? lockInfo = null;
            var text = ReadLockText();

            if (text is not null)
            {
                var file = new FileInfo(LockPath);
                DateTimeOffset? lastWrite = file.Exists ? new DateTimeOffset(file.LastWriteTimeUtc) : null;
                lockInfo = new FeedLockInfo(FeedLockInfo.ParseJson(text), LockPath, text, lastWrite);
            }

            return Task.FromResult(lockInfo);
        }

        public override async Task<bool> RemoveLockAsync(FeedLockInfo lockInfo, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(lockInfo);

            var timer = Stopwatch.StartNew();
            var max = TimeSpan.FromMinutes(1);

            while (true)
            {
                try
                {
                    var text = ReadLockText();

                    if (text is null)
                    {
                        return true;
                    }

                    if (!StringComparer.Ordinal.Equals(text, lockInfo.Version))
                    {
                        return false;
                    }

                    File.Delete(LockPath);
                    return true;
                }
                catch (IOException) when (timer.Elapsed < max)
                {
                    // The file may be open by a client reading the lock, retry.
                    await Task.Delay(100, token);
                }
            }
        }

        public override void Release()
        {
            if (IsLocked)
            {
                var timer = Stopwatch.StartNew();
                var success = false;
                var max = new TimeSpan(0, 1, 0);
                var message = string.Empty;

                while (!success && timer.Elapsed < max)
                {
                    try
                    {
                        var text = ReadLockText();

                        if (text is null)
                        {
                            // The lock file was removed, for example to forcibly unlock the feed.
                            LogLockLost(LockPath, replaced: false);
                        }
                        else if (!IsOwnLock(FeedLockInfo.ParseJson(text)))
                        {
                            LogLockLost(LockPath, replaced: true);
                        }
                        else
                        {
                            // Other failures, such as unavailable storage or the file being open, throw and are retried.
                            File.Delete(LockPath);
                        }

                        success = true;
                        IsLocked = false;
                    }
                    catch (Exception ex)
                    {
                        message = $"Unable to clean up lock: {LockPath} due to: {ex.Message}";
                        Thread.Sleep(100);
                    }
                }

                if (!success && !string.IsNullOrEmpty(message))
                {
                    Log.LogWarning(message);
                }
            }
        }

        /// <summary>
        /// Returns null if the lock file does not exist.
        /// </summary>
        private string? ReadLockText()
        {
            try
            {
                return File.ReadAllText(LockPath);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }
    }
}

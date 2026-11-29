using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NuGet.Common;

namespace Sleet
{
    /// <summary>
    /// Show the feed lock and forcibly remove it.
    /// </summary>
    public static class UnlockCommand
    {
        public static Task<bool> RunAsync(ISleetFileSystem source, string? lockId, TimeSpan? olderThan, ILogger log)
        {
            return RunAsync(source, lockId, olderThan, TimeProvider.System, log, CancellationToken.None);
        }

        /// <summary>
        /// Remove the feed lock held by any client.
        /// </summary>
        /// <param name="lockId">Only remove the lock if it has this id.</param>
        /// <param name="olderThan">Only remove the lock if it was created more than this long ago.</param>
        public static async Task<bool> RunAsync(ISleetFileSystem source, string? lockId, TimeSpan? olderThan, TimeProvider timeProvider, ILogger log, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(timeProvider);
            ArgumentNullException.ThrowIfNull(log);

            SourceUtility.ValidateFileSystem(source);

            if (!await source.HasBucket(log, token))
            {
                log.LogMinimal("The feed does not exist, so it is not locked.");
                return true;
            }

            using (var feedLock = source.CreateLock(log))
            {
                if (!feedLock.CanRemoveLock)
                {
                    log.LogMinimal("This feed type does not have a lock file to remove. Azure feed locks expire a minute after the client holding them stops.");
                    return true;
                }

                var lockInfo = await feedLock.GetLockInfoAsync(token);

                if (lockInfo is null)
                {
                    log.LogMinimal("The feed is not locked.");
                    return true;
                }

                TimeSpan? age = lockInfo.Created.HasValue ? timeProvider.GetUtcNow() - lockInfo.Created.Value : null;

                log.LogMinimal($"Lock file: {lockInfo.Location}");
                log.LogMinimal($"Message: {(string.IsNullOrEmpty(lockInfo.Message) ? "none" : lockInfo.Message)}");
                log.LogMinimal($"Created: {FormatCreated(lockInfo.Created, age)}");
                log.LogMinimal($"Lock id: {lockInfo.LockId ?? "none, the lock may have been created by an older version of Sleet"}");

                if (lockId is not null && !StringComparer.Ordinal.Equals(lockId, lockInfo.LockId))
                {
                    log.LogMinimal($"The lock id is not {lockId}, the lock was not removed.");
                    return true;
                }

                if (olderThan.HasValue && !(age > olderThan.Value))
                {
                    log.LogMinimal(age.HasValue
                        ? $"The lock is not older than {FeedLockInfo.FormatAge(olderThan.Value)}, the lock was not removed."
                        : "The lock creation time is unknown, the lock was not removed.");

                    return true;
                }

                if (await feedLock.RemoveLockAsync(lockInfo, token))
                {
                    log.LogMinimal("Removed the feed lock. If the client holding it stopped while it was updating the feed, run 'sleet validate' to check the feed.");
                }
                else
                {
                    log.LogMinimal("The feed lock changed and was not removed. Run 'sleet unlock' again to see the new lock.");
                }

                return true;
            }
        }

        private static string FormatCreated(DateTimeOffset? created, TimeSpan? age)
        {
            if (!created.HasValue)
            {
                return "unknown";
            }

            var result = created.Value.ToString("u", CultureInfo.InvariantCulture);

            if (age >= TimeSpan.Zero)
            {
                result += $" ({FeedLockInfo.FormatAge(age.Value)} ago)";
            }

            return result;
        }
    }
}

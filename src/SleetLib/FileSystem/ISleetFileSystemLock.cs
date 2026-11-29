using System;
using System.Threading;
using System.Threading.Tasks;

namespace Sleet
{
    public interface ISleetFileSystemLock : IDisposable
    {
        /// <summary>
        /// Enter the lock. Returns true if successful.
        /// </summary>
        Task<bool> GetLock(TimeSpan wait, string lockMessage, CancellationToken token);

        /// <summary>
        /// True if locked.
        /// </summary>
        bool IsLocked { get; }

        /// <summary>
        /// Release lock.
        /// </summary>
        void Release();

        /// <summary>
        /// True if the feed lock is stored in a file that <see cref="RemoveLockAsync"/> can remove.
        /// </summary>
        bool CanRemoveLock { get; }

        /// <summary>
        /// Read the current feed lock. Returns null if the feed is not locked.
        /// </summary>
        Task<FeedLockInfo?> GetLockInfoAsync(CancellationToken token);

        /// <summary>
        /// Forcibly remove a feed lock held by any client. Returns false if the lock was replaced by a different lock,
        /// which is not removed.
        /// </summary>
        Task<bool> RemoveLockAsync(FeedLockInfo lockInfo, CancellationToken token);
    }
}
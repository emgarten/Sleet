using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NuGet.Common;

namespace Sleet
{
    /// <summary>
    /// Locks a feed/filesystem so that only a single client can update it.
    /// </summary>
    public abstract class FileSystemLockBase : ISleetFileSystemLock
    {
        private volatile bool _isLocked;

        protected ILogger Log { get; set; }

        public FileSystemLockBase(ILogger log)
        {
            Log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// Wait between displaying wait messages.
        /// </summary>
        protected virtual TimeSpan DelayBewteenMessages => TimeSpan.FromMinutes(5);

        /// <summary>
        /// Time to wait before trying to get the lock again.
        /// </summary>
        protected virtual TimeSpan WaitBetweenAttempts => TimeSpan.FromSeconds(30);

        public bool IsLocked
        {
            get => _isLocked;
            protected set => _isLocked = value;
        }

        /// <summary>
        /// Written to the lock file to identify the lock created by this instance.
        /// </summary>
        public string LockId { get; } = Guid.NewGuid().ToString();

        /// <summary>
        /// Clock used for lock dates and for waiting on the lock.
        /// </summary>
        protected virtual TimeProvider TimeProvider => TimeProvider.System;

        public virtual bool CanRemoveLock => false;

        public async Task<bool> GetLock(TimeSpan wait, string lockMessage, CancellationToken token)
        {
            var result = false;
            var timeProvider = TimeProvider;
            var start = timeProvider.GetTimestamp();
            var lastNotify = start;
            var notifyDelay = DelayBewteenMessages;
            var waitTime = WaitBetweenAttempts;
            var firstLoop = true;
            string? holderLockId = null;

            if (!_isLocked)
            {
                do
                {
                    var tryResult = await TryObtainLockAsync(lockMessage, token);
                    result = tryResult.Item1;

                    if (!result)
                    {
                        var messageJson = tryResult.Item2 ?? new JObject();

                        // Failed reads return an empty object, keep the last lock id that was found.
                        if (messageJson.HasValues)
                        {
                            holderLockId = GetLockId(messageJson);
                        }

                        if (timeProvider.GetElapsedTime(lastNotify) >= notifyDelay || firstLoop)
                        {
                            var message = $"Waiting to obtain feed lock.";

                            // Print out a message describing how currently has the feed locked.
                            if (messageJson.TryGetValue("date", out var dateValue) && messageJson.TryGetValue("message", out var messageValue))
                            {
                                message += $" Feed is locked by: {messageValue.ToObject<string>()} since: {dateValue.ToObject<string>()}";

                                var created = FeedLockInfo.ParseDate(dateValue);
                                if (created.HasValue)
                                {
                                    var age = timeProvider.GetUtcNow() - created.Value;
                                    if (age >= TimeSpan.Zero)
                                    {
                                        message += $" ({FeedLockInfo.FormatAge(age)} ago)";
                                    }
                                }

                                message += ".";
                            }
                            else
                            {
                                message += " Client holding the lock did not provide a message, it may be using an older version of Sleet.";
                            }

                            var instructions = GetManualUnlockInstructions(holderLockId);
                            if (!string.IsNullOrEmpty(instructions))
                            {
                                message += $" {instructions}";
                            }

                            Log.LogMinimal(message);
                            lastNotify = timeProvider.GetTimestamp();
                        }

                        firstLoop = false;
                        await Task.Delay(waitTime, timeProvider, token);
                    }
                }
                while (!result && timeProvider.GetElapsedTime(start) < wait);

                if (!result)
                {
                    var error = "Unable to obtain a lock on the feed. Try again later.";
                    var instructions = GetManualUnlockInstructions(holderLockId);
                    if (!string.IsNullOrEmpty(instructions))
                    {
                        error += $" {instructions}";
                    }

                    Log.LogError(error);
                }

                _isLocked = result;
            }

            return result;
        }

        /// <summary>
        /// Main lock/read message.
        /// </summary>
        protected abstract Task<Tuple<bool, JObject>> TryObtainLockAsync(string lockMessage, CancellationToken token);

        /// <summary>
        /// Additional instructions for manually unlocking the feed.
        /// </summary>
        /// <param name="lockId">Id of the lock that is held, if known.</param>
        protected virtual string GetManualUnlockInstructions(string? lockId)
        {
            return string.Empty;
        }

        /// <summary>
        /// Command that removes the lock.
        /// </summary>
        internal static string GetUnlockCommand(string? lockId)
        {
            return string.IsNullOrEmpty(lockId) ? "sleet unlock" : $"sleet unlock --lock-id {lockId}";
        }

        protected static JObject GetMessageJson(string lockMessage)
        {
            return new JObject(
                new JProperty("date", DateTime.UtcNow.ToString("o")),
                new JProperty("message", lockMessage ?? string.Empty));
        }

        /// <summary>
        /// Lock file contents for a new lock owned by this instance.
        /// </summary>
        protected JObject GetLockJson(string lockMessage)
        {
            return new JObject(
                new JProperty("date", TimeProvider.GetUtcNow().UtcDateTime.ToString("o", CultureInfo.InvariantCulture)),
                new JProperty("message", lockMessage ?? string.Empty),
                new JProperty("lockId", LockId));
        }

        /// <summary>
        /// True if the lock file contents were written by this instance.
        /// </summary>
        protected bool IsOwnLock(JObject? json)
        {
            return StringComparer.Ordinal.Equals(GetLockId(json), LockId);
        }

        internal static string? GetLockId(JObject? json)
        {
            return json?["lockId"] is JValue { Type: JTokenType.String } value ? value.Value as string : null;
        }

        /// <summary>
        /// Warn that the lock was removed or replaced while it was held.
        /// </summary>
        protected void LogLockLost(string location, bool replaced)
        {
            var message = replaced
                ? $"The feed lock {location} was replaced by another client while this client held it, the new lock was not removed."
                : $"The feed lock {location} was removed while this client held it.";

            Log.LogWarning(message + " Another client may have changed the feed at the same time, run 'sleet validate' to check the feed.");
        }

        public virtual Task<FeedLockInfo?> GetLockInfoAsync(CancellationToken token)
        {
            throw new NotSupportedException("This feed type does not support reading the feed lock.");
        }

        public virtual Task<bool> RemoveLockAsync(FeedLockInfo lockInfo, CancellationToken token)
        {
            throw new NotSupportedException("This feed type does not support removing the feed lock.");
        }

        public abstract void Release();

        public virtual void Dispose()
        {
            GC.SuppressFinalize(this);
            Release();
        }

    }
}

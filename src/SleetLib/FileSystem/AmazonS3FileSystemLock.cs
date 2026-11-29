using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using static Sleet.AmazonS3FileSystemAbstraction;

namespace Sleet
{
    public class AmazonS3FileSystemLock : FileSystemLockBase
    {
        public const string LockFile = ".feedlock";

        private readonly string bucketName;
        private readonly IAmazonS3 client;
        private readonly ServerSideEncryptionMethod serverSideEncryptionMethod;
        private readonly bool disablePayloadSigning;
        private bool conditionalWrites;

        public AmazonS3FileSystemLock(IAmazonS3 client, string bucketName, ServerSideEncryptionMethod serverSideEncryptionMethod, bool disablePayloadSigning, ILogger log)
            : this(client, bucketName, serverSideEncryptionMethod, disablePayloadSigning, conditionalWrites: true, log)
        {
        }

        /// <summary>
        /// Create a lock for an S3 feed.
        /// </summary>
        /// <param name="conditionalWrites">Use If-None-Match and If-Match headers so that only one client can create the lock,
        /// and only the lock that was read is removed.</param>
        public AmazonS3FileSystemLock(IAmazonS3 client, string bucketName, ServerSideEncryptionMethod serverSideEncryptionMethod, bool disablePayloadSigning, bool conditionalWrites, ILogger log)
            : base(log)
        {
            this.client = client;
            this.bucketName = bucketName;
            this.serverSideEncryptionMethod = serverSideEncryptionMethod;
            this.disablePayloadSigning = disablePayloadSigning;
            this.conditionalWrites = conditionalWrites;
        }

        public override bool CanRemoveLock => true;

        private string Location => $"{bucketName}/{LockFile}";

        protected override async Task<Tuple<bool, JObject>> TryObtainLockAsync(string lockMessage, CancellationToken token)
        {
            var result = false;
            var json = new JObject();

            try
            {
                FeedLockInfo? holder = null;

                if (await FileExistsAsync(client, bucketName, LockFile, token).ConfigureAwait(false))
                {
                    holder = await GetLockInfoAsync(token).ConfigureAwait(false);
                }

                if (holder is null)
                {
                    // Create a new lock
                    var newLock = GetLockJson(lockMessage);

                    if (await TryCreateLockAsync(newLock, token).ConfigureAwait(false))
                    {
                        json = newLock;
                        result = true;
                    }
                    else
                    {
                        // Another client created the lock first
                        holder = await GetLockInfoAsync(token).ConfigureAwait(false);
                    }
                }

                if (holder is not null)
                {
                    json = holder.Json;

                    // The lock was created by this instance if an earlier attempt or a retry of the request
                    // succeeded after the response was lost.
                    result = IsOwnLock(json);
                }
            }
            catch (AmazonS3Exception ex) when
                (ex.StatusCode != HttpStatusCode.Forbidden
                && ex.StatusCode != HttpStatusCode.Unauthorized
                && ex.StatusCode != HttpStatusCode.BadRequest)
            {
                // Ignore and retry, there may be a race case writing the lock file.
                ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);
            }

            return Tuple.Create(result, json);
        }

        /// <summary>
        /// Create the lock file. Returns false if it already exists.
        /// </summary>
        private async Task<bool> TryCreateLockAsync(JObject json, CancellationToken token)
        {
            var content = json.ToString();

            if (conditionalWrites)
            {
                try
                {
                    await client.PutObjectAsync(CreatePutRequest(content, ifNoneMatch: true), token).ConfigureAwait(false);
                    return true;
                }
                catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed || ex.StatusCode == HttpStatusCode.Conflict)
                {
                    // 412 if the lock exists, 409 if another client is creating it.
                    ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);
                    return false;
                }
                catch (AmazonS3Exception ex) when (IsConditionalWriteRejected(ex))
                {
                    // The service does not support If-None-Match. Another client may have created the lock while this request
                    // was sent, check for it again before writing the lock without the condition.
                    ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);

                    if (await FileExistsAsync(client, bucketName, LockFile, token).ConfigureAwait(false))
                    {
                        return false;
                    }

                    await client.PutObjectAsync(CreatePutRequest(content, ifNoneMatch: false), token).ConfigureAwait(false);

                    conditionalWrites = false;
                    Log.LogInformation($"{bucketName} does not support conditional writes. Two clients that update the feed at the same time may both get the lock.");
                    return true;
                }
            }

            await client.PutObjectAsync(CreatePutRequest(content, ifNoneMatch: false), token).ConfigureAwait(false);
            return true;
        }

        /// <summary>
        /// True if the service rejected the If-None-Match or If-Match header.
        /// </summary>
        private static bool IsConditionalWriteRejected(AmazonS3Exception ex)
        {
            if (ex.StatusCode == HttpStatusCode.NotImplemented)
            {
                return true;
            }

            // Amazon S3 also returns 400 for a request that was too slow or used expired credentials, these don't mean that the
            // service does not support the header.
            return ex.StatusCode == HttpStatusCode.BadRequest
                && ex.ErrorCode is not ("RequestTimeout" or "IncompleteBody" or "BadDigest" or "ExpiredToken" or "TokenRefreshRequired");
        }

        private PutObjectRequest CreatePutRequest(string content, bool ifNoneMatch)
        {
            var request = new PutObjectRequest
            {
                BucketName = bucketName,
                Key = LockFile,
                ContentBody = content,
                DisablePayloadSigning = disablePayloadSigning
            };

            // Clients read the lock to find its holder, so it must never come from a cache. Cloud Storage caches files
            // in a public bucket for up to an hour when they don't say otherwise.
            request.Headers.CacheControl = "no-store";

            if (serverSideEncryptionMethod != ServerSideEncryptionMethod.None)
            {
                request.ServerSideEncryptionMethod = serverSideEncryptionMethod;
            }

            if (ifNoneMatch)
            {
                request.IfNoneMatch = "*";
            }

            return request;
        }

        public override async Task<FeedLockInfo?> GetLockInfoAsync(CancellationToken token)
        {
            try
            {
                using (var response = await client.GetObjectAsync(bucketName, LockFile, token).ConfigureAwait(false))
                using (var reader = new StreamReader(response.ResponseStream))
                {
                    var text = await reader.ReadToEndAsync(token).ConfigureAwait(false);
                    var lastModified = response.LastModified is DateTime date ? FeedLockInfo.ToDateTimeOffset(date) : (DateTimeOffset?)null;

                    return new FeedLockInfo(FeedLockInfo.ParseJson(text), Location, response.ETag, lastModified);
                }
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }

        public override Task<bool> RemoveLockAsync(FeedLockInfo lockInfo, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(lockInfo);

            return DeleteLockAsync(lockInfo, token);
        }

        /// <summary>
        /// Delete the lock if it has not been replaced, false is returned if a different lock exists. With conditional writes
        /// the lock is deleted with If-Match, so that a lock created after it was read is not deleted.
        /// </summary>
        private async Task<bool> DeleteLockAsync(FeedLockInfo lockInfo, CancellationToken token)
        {
            if (conditionalWrites && !string.IsNullOrEmpty(lockInfo.Version))
            {
                for (var attempt = 1; ; attempt++)
                {
                    try
                    {
                        await client.DeleteObjectAsync(new DeleteObjectRequest
                        {
                            BucketName = bucketName,
                            Key = LockFile,
                            IfMatch = lockInfo.Version
                        }, token).ConfigureAwait(false);

                        return true;
                    }
                    catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed
                        || ex.StatusCode == HttpStatusCode.NotFound
                        || IsConditionalWriteRejected(ex))
                    {
                        // 412 if the lock changed and 404 if it was removed, or the service does not support If-Match on delete.
                        // Check the lock before deleting it without the condition.
                        ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);
                        break;
                    }
                    catch (AmazonS3Exception ex) when (attempt == 1)
                    {
                        // Retry other errors with the condition, deleting without it could remove a lock that another client
                        // created after this error.
                        ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);
                    }
                }
            }

            var current = await GetLockInfoAsync(token).ConfigureAwait(false);

            if (current is null)
            {
                return true;
            }

            if (!IsSameLock(lockInfo, current))
            {
                return false;
            }

            try
            {
                await client.DeleteObjectAsync(new DeleteObjectRequest
                {
                    BucketName = bucketName,
                    Key = LockFile
                }, token).ConfigureAwait(false);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // Removed since it was read. Cloud Storage returns 404 for this where Amazon S3 returns success.
                ExceptionUtilsSleetLib.LogException(ex, Log, LogLevel.Verbose);
            }

            return true;
        }

        private static bool IsSameLock(FeedLockInfo expected, FeedLockInfo actual)
        {
            if (!string.IsNullOrEmpty(expected.Version)
                && !string.IsNullOrEmpty(actual.Version)
                && !StringComparer.Ordinal.Equals(expected.Version, actual.Version))
            {
                return false;
            }

            return JToken.DeepEquals(expected.Json, actual.Json);
        }

        public override void Release()
        {
            ReleaseAsync(default(CancellationToken)).Wait();
        }

        protected override string GetManualUnlockInstructions(string? lockId)
        {
            return $"Run '{GetUnlockCommand(lockId)}' or delete {Location} to forcibly unlock the feed.";
        }

        public async Task ReleaseAsync(CancellationToken token)
        {
            if (IsLocked)
            {
                try
                {
                    var current = await GetLockInfoAsync(token).ConfigureAwait(false);

                    if (current is null)
                    {
                        LogLockLost(Location, replaced: false);
                    }
                    else if (!IsOwnLock(current.Json) || !await DeleteLockAsync(current, token).ConfigureAwait(false))
                    {
                        LogLockLost(Location, replaced: true);
                    }

                    IsLocked = false;
                }
                catch (Exception ex)
                {
                    Log.LogWarning($"Unable to clean up lock: {Location} due to: {ex.Message}");
                }
            }
        }
    }
}

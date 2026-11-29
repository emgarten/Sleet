using System;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Sleet
{
    /// <summary>
    /// A feed lock file and the client holding it.
    /// </summary>
    public sealed class FeedLockInfo
    {
        internal FeedLockInfo(JObject json, string location, string? version, DateTimeOffset? storedDate)
        {
            Json = json;
            Location = location;
            Version = version;
            Message = GetString(Json["message"]);
            Date = GetString(Json["date"]);
            LockId = GetString(Json["lockId"]);
            Created = ParseDate(Json["date"]) ?? storedDate;
        }

        /// <summary>
        /// Message from the client holding the lock.
        /// </summary>
        public string? Message { get; }

        /// <summary>
        /// Date written by the client holding the lock.
        /// </summary>
        public string? Date { get; }

        /// <summary>
        /// Id of the lock. Null for locks created by Sleet 7.x and earlier.
        /// </summary>
        public string? LockId { get; }

        /// <summary>
        /// Time the lock was created. If the lock file does not contain a date this is the time the file was written.
        /// </summary>
        public DateTimeOffset? Created { get; }

        /// <summary>
        /// Lock file path.
        /// </summary>
        public string Location { get; }

        /// <summary>
        /// Lock file contents. Empty if the file is not valid json.
        /// </summary>
        internal JObject Json { get; }

        /// <summary>
        /// Identifies this lock file, the ETag for S3 and the file contents for local feeds.
        /// </summary>
        internal string? Version { get; }

        /// <summary>
        /// Read lock file contents. Invalid json returns an empty object.
        /// </summary>
        internal static JObject ParseJson(string? text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using (var reader = new JsonTextReader(new StringReader(text)))
                    {
                        reader.DateParseHandling = DateParseHandling.None;
                        return JObject.Load(reader);
                    }
                }
                catch (JsonException)
                {
                    // Treat invalid lock files as a lock without a message.
                }
            }

            return new JObject();
        }

        /// <summary>
        /// Parse a lock date, dates without a time zone are UTC.
        /// </summary>
        internal static DateTimeOffset? ParseDate(JToken? token)
        {
            if (token is JValue value)
            {
                switch (value.Value)
                {
                    case DateTimeOffset date:
                        return date;
                    case DateTime date:
                        return ToDateTimeOffset(date);
                    case string s when DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date):
                        return date;
                }
            }

            return null;
        }

        internal static DateTimeOffset ToDateTimeOffset(DateTime date)
        {
            return date.Kind == DateTimeKind.Unspecified
                ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc))
                : new DateTimeOffset(date);
        }

        /// <summary>
        /// Short display format for the age of a lock, such as 2d 3h.
        /// </summary>
        internal static string FormatAge(TimeSpan age)
        {
            if (age.TotalDays >= 1)
            {
                return $"{(int)age.TotalDays}d {age.Hours}h";
            }

            if (age.TotalHours >= 1)
            {
                return $"{age.Hours}h {age.Minutes}m";
            }

            if (age.TotalMinutes >= 1)
            {
                return $"{age.Minutes}m";
            }

            return $"{age.Seconds}s";
        }

        private static string? GetString(JToken? token)
        {
            return token is JValue { Value: not null } value
                ? Convert.ToString(value.Value, CultureInfo.InvariantCulture)
                : null;
        }
    }
}

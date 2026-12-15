using Amazon.Runtime.CredentialManagement;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.SecurityToken.Model;
using Amazon.SecurityToken;
using Amazon;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using System.Net;
using NuGetUriUtility = NuGet.Common.UriUtility;

namespace Sleet
{

    public static class FileSystemFactory
    {
        /// <summary>
        /// Parses sleet.json to find the source and constructs it.
        /// </summary>
        public static async Task<ISleetFileSystem?> CreateFileSystemAsync(LocalSettings settings, LocalCache cache, string source, ILogger log)
        {
            ISleetFileSystem? result = null;

            var sources = settings.Json["sources"] as JArray;

            if (sources == null)
            {
                throw new ArgumentException("Invalid config. No sources found.");
            }

            // The SLEET_FEED_ environment variable source was named envirnoment_feed before Sleet 8.0.
            // Settings from environment variables have no file path.
            if (settings.Path == null
                && StringComparer.OrdinalIgnoreCase.Equals(source, SettingsUtility.LegacyEnvVarFeedName)
                && !sources.Select(e => (JObject)e).Any(e => StringComparer.OrdinalIgnoreCase.Equals(source, JsonUtility.GetValueCaseInsensitive(e, "name"))))
            {
                source = SettingsUtility.EnvVarFeedName;
            }

            foreach (var sourceEntry in sources.Select(e => (JObject)e))
            {
                var sourceName = JsonUtility.GetValueCaseInsensitive(sourceEntry, "name");

                if (source?.Equals(sourceName, StringComparison.OrdinalIgnoreCase) == true)
                {
                    var path = JsonUtility.GetValueCaseInsensitive(sourceEntry, "path");
                    var baseURIString = JsonUtility.GetValueCaseInsensitive(sourceEntry, "baseURI");
                    var feedSubPath = JsonUtility.GetValueCaseInsensitive(sourceEntry, "feedSubPath");
                    var type = JsonUtility.GetValueCaseInsensitive(sourceEntry, "type")?.ToLowerInvariant();

                    string? absolutePath;
                    if (path != null && type == "local")
                    {
                        if (settings.Path == null && !Path.IsPathRooted(NuGetUriUtility.GetLocalPath(path)))
                        {
                            throw new ArgumentException("Cannot use a relative 'path' without a sleet.json file.");
                        }

                        var nonEmptyPath = path == "" ? "." : path;

                        var absoluteSettingsPath = NuGetUriUtility.GetAbsolutePath(Directory.GetCurrentDirectory(), settings.Path);

                        var settingsDir = Path.GetDirectoryName(absoluteSettingsPath);
                        absolutePath = NuGetUriUtility.GetAbsolutePath(settingsDir, nonEmptyPath);
                    }
                    else
                    {
                        absolutePath = path;
                    }

                    var pathUri = absolutePath != null ? UriUtility.EnsureTrailingSlash(UriUtility.CreateUri(absolutePath)) : (Uri?)null;
                    var baseUri = baseURIString != null ? UriUtility.EnsureTrailingSlash(UriUtility.CreateUri(baseURIString)) : pathUri;

                    if (type == "local")
                    {
                        if (pathUri == null)
                        {
                            throw new ArgumentException("Missing path for account.");
                        }

                        result = new PhysicalFileSystem(cache, pathUri, baseUri ?? pathUri);
                    }
                    else if (type == "azure")
                    {
                        var connectionString = JsonUtility.GetValueCaseInsensitive(sourceEntry, "connectionString");
                        var container = JsonUtility.GetValueCaseInsensitive(sourceEntry, "container");
                        var immutableCacheControlValue = JsonUtility.GetValueCaseInsensitive(sourceEntry, "immutableCacheControl");
                        var mutableCacheControlValue = JsonUtility.GetValueCaseInsensitive(sourceEntry, "mutableCacheControl");
                        var immutableCacheControl = string.IsNullOrWhiteSpace(immutableCacheControlValue) ? "no-store" : immutableCacheControlValue;
                        var mutableCacheControl = string.IsNullOrWhiteSpace(mutableCacheControlValue) ? "no-store" : mutableCacheControlValue;

                        if (string.IsNullOrEmpty(container))
                        {
                            throw new ArgumentException("Missing container for azure account.");
                        }

                        // Sleet writes path into the feed files, and a query would also break the blob names.
                        // The message must not include the path, a SAS in it would be printed.
                        if (!string.IsNullOrEmpty(pathUri?.Query))
                        {
                            throw new ArgumentException(
                                "Invalid path for azure account. The path can't contain a query, such as a shared access signature (SAS). " +
                                "Set path to the container URL, and put the SAS in connectionString: BlobEndpoint=https://<account>.blob.core.windows.net/;SharedAccessSignature=<sas>");
                        }

                        var blobServiceClient = await GetBlobServiceClient(log, connectionString, pathUri, container);

                        if (pathUri == null)
                        {
                            // Get the default url from the container
                            pathUri = AzureUtility.GetContainerPath(blobServiceClient, container);
                        }

                        baseUri ??= pathUri;

                        result = new AzureFileSystem(cache, pathUri, baseUri, blobServiceClient, container, feedSubPath, immutableCacheControl, mutableCacheControl);
                    }
                    else if (type == "s3")
                    {
                        var provider = S3Provider.Get(JsonUtility.GetValueCaseInsensitive(sourceEntry, "provider"));
                        var profileName = JsonUtility.GetValueCaseInsensitive(sourceEntry, "profileName");
                        var accessKeyId = JsonUtility.GetValueCaseInsensitive(sourceEntry, "accessKeyId");
                        var secretAccessKey = JsonUtility.GetValueCaseInsensitive(sourceEntry, "secretAccessKey");
                        var bucketName = JsonUtility.GetValueCaseInsensitive(sourceEntry, "bucketName");
                        var regionSetting = JsonUtility.GetValueCaseInsensitive(sourceEntry, "region");
                        var region = string.IsNullOrEmpty(regionSetting) ? provider.Region : regionSetting;
                        var serviceURLSetting = JsonUtility.GetValueCaseInsensitive(sourceEntry, "serviceURL");
                        var serviceURL = string.IsNullOrEmpty(serviceURLSetting) ? provider.ServiceUrl : serviceURLSetting;
                        var serverSideEncryptionMethod = JsonUtility.GetValueCaseInsensitive(sourceEntry, "serverSideEncryptionMethod") ?? "None";
                        var compress = JsonUtility.GetBoolCaseInsensitive(sourceEntry, "compress", true);
                        var acl = JsonUtility.GetValueCaseInsensitive(sourceEntry, "acl");
                        var disablePayloadSigning = JsonUtility.GetBoolCaseInsensitive(sourceEntry, "disablePayloadSigning", provider.DisablePayloadSigning);
                        var forcePathStyle = JsonUtility.GetBoolCaseInsensitive(sourceEntry, "forcePathStyle", provider.ForcePathStyle);
                        var checksumMode = GetChecksumMode(sourceEntry) ?? provider.ChecksumMode;
                        var immutableCacheControl = JsonUtility.GetValueCaseInsensitive(sourceEntry, "immutableCacheControl");
                        if (string.IsNullOrWhiteSpace(immutableCacheControl))
                        {
                            immutableCacheControl = "no-store";
                        }
                        var mutableCacheControl = JsonUtility.GetValueCaseInsensitive(sourceEntry, "mutableCacheControl");
                        if (string.IsNullOrWhiteSpace(mutableCacheControl))
                        {
                            mutableCacheControl = "no-store";
                        }


                        if (string.IsNullOrEmpty(bucketName))
                        {
                            throw new ArgumentException($"Missing bucketName for {provider.DisplayName} account.");
                        }

                        // region alone selects an Amazon S3 endpoint
                        if (string.IsNullOrEmpty(serviceURL) && provider != S3Provider.Aws)
                        {
                            throw new ArgumentException($"Missing serviceURL for {provider.DisplayName} account.");
                        }

                        // The S3 API of these services is not public, clients must read the feed from baseURI
                        if (provider.RequiresBaseUri && string.IsNullOrEmpty(baseURIString))
                        {
                            throw new ArgumentException($"Missing baseURI for {provider.DisplayName} account. Set baseURI to the public url of the bucket: {provider.HelpUrl}");
                        }

                        if (string.IsNullOrEmpty(region) && string.IsNullOrEmpty(serviceURL))
                        {
                            throw new ArgumentException("Either 'region' or 'serviceURL' must be specified for an Amazon S3 account");
                        }

                        if (serverSideEncryptionMethod != "None" && serverSideEncryptionMethod != "AES256")
                        {
                            throw new ArgumentException("Only 'None' or 'AES256' are currently supported for serverSideEncryptionMethod");
                        }

                        S3CannedACL? resolvedAcl = null;
                        if (acl != null)
                        {
                            resolvedAcl = S3CannedACL.FindValue(acl);
                        }

                        // Use the SDK value
                        var serverSideEncryptionMethodValue = ServerSideEncryptionMethod.None;
                        if (serverSideEncryptionMethod == "AES256")
                        {
                            serverSideEncryptionMethodValue = ServerSideEncryptionMethod.AES256;
                        }

                        var config = new AmazonS3Config()
                        {
                            Timeout = TimeSpan.FromSeconds(100),
                            ProxyCredentials = CredentialCache.DefaultNetworkCredentials,
                            ForcePathStyle = forcePathStyle
                        };

                        if (checksumMode != null)
                        {
                            config.RequestChecksumCalculation = checksumMode.Value;
                            config.ResponseChecksumValidation = checksumMode == RequestChecksumCalculation.WHEN_REQUIRED
                                ? ResponseChecksumValidation.WHEN_REQUIRED
                                : ResponseChecksumValidation.WHEN_SUPPORTED;
                        }

                        if (!string.IsNullOrEmpty(serviceURL))
                        {
                            config.ServiceURL = serviceURL;

                            // RegionEndpoint cannot be used with ServiceURL, region is only used to sign requests
                            // Without it the AWS SDK signs with a region from the serviceURL host, AWS_REGION, or the AWS config file
                            if (!string.IsNullOrEmpty(region))
                            {
                                config.AuthenticationRegion = region;
                            }
                        }
                        else
                        {
                            config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
                        }

                        AmazonS3Client? amazonS3Client = null;

                        // Load credentials from the current profile
                        if (!string.IsNullOrWhiteSpace(profileName))
                        {
                            var credFile = new SharedCredentialsFile();
                            var chain = new CredentialProfileStoreChain();

                            if (credFile.TryGetProfile(profileName, out var profile))
                            {
                                // Successfully created the credentials using the profile
                                amazonS3Client = CreateS3Client(provider, profile.GetAWSCredentials(profileSource: null), config);
                            }
                            else if (chain.TryGetAWSCredentials(profileName, out var credentials))
                            {
                                // Successfully created the credentials using a profile with SSO
                                // This works for identities outside of AWS such as Azure AD and Okta
                                amazonS3Client = CreateS3Client(provider, credentials, config);
                            }
                            else
                            {
                                throw new ArgumentException($"The specified AWS profileName {profileName} could not be found. The feed must specify a valid profileName for an AWS credentials file. For help on credential files see: https://docs.aws.amazon.com/sdk-for-net/v4/developer-guide/creds-file.html");
                            }
                        }
                        // Load credentials explicitly with an accessKey and secretKey
                        else if (
                            !string.IsNullOrWhiteSpace(accessKeyId) &&
                            !string.IsNullOrWhiteSpace(secretAccessKey))
                        {
                            amazonS3Client = CreateS3Client(provider, new BasicAWSCredentials(accessKeyId, secretAccessKey), config);
                        }
                        // Load credentials from Environment Variables
                        else if (
                            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariablesAWSCredentials.ENVIRONMENT_VARIABLE_ACCESSKEY)) &&
                            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariablesAWSCredentials.ENVIRONMENT_VARIABLE_SECRETKEY)))
                        {
                            amazonS3Client = CreateS3Client(provider, new EnvironmentVariablesAWSCredentials(), config);
                        }
                        // Load credentials from an ECS docker container
                        // Check if the env var GenericContainerCredentials.RelativeURIEnvVariable exists
                        // Previously this used ECSTaskCredentials.RelativeURIEnvVariable but that was
                        // deprecated and the property is now internal on GenericContainerCredentials
                        else if (
                            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AWS_CONTAINER_CREDENTIALS_RELATIVE_URI")))
                        {
                            amazonS3Client = CreateS3Client(provider, new GenericContainerCredentials(), config);
                        }
                        // Assume IAM role
                        else
                        {
                            // STS is an Amazon service, other services use the default credentials directly
                            if (config.RegionEndpoint != null)
                            {
                                using (var client = new AmazonSecurityTokenServiceClient(config.RegionEndpoint))
                                {
                                    try
                                    {
                                        var identity = await client.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                                    }
                                    catch (Exception ex)
                                    {
                                        throw new ArgumentException(
                                            "Failed to determine AWS identity - ensure you have an IAM " +
                                            "role set, have set up default credentials or have specified a profile/key pair.", ex);
                                    }
                                }
                            }

                            amazonS3Client = CreateS3Client(provider, credentials: null, config);
                        }

                        if (pathUri == null)
                        {
                            // Find the default path
                            pathUri = config.RegionEndpoint != null
                                ? AmazonS3Utility.GetBucketPath(bucketName, config.RegionEndpoint.SystemName)
                                : UriUtility.EnsureTrailingSlash(UriUtility.CreateUri($"{serviceURL!.TrimEnd('/')}/{bucketName}"));
                        }

                        if (baseUri == null)
                        {
                            baseUri = pathUri;
                        }

                        result = new AmazonS3FileSystem(
                            cache,
                            pathUri,
                            baseUri,
                            amazonS3Client,
                            bucketName,
                            serverSideEncryptionMethodValue,
                            feedSubPath,
                            compress,
                            resolvedAcl,
                            disablePayloadSigning,
                            immutableCacheControl,
                            mutableCacheControl
                        )
                        {
                            Provider = provider
                        };
                    }
                }
            }

            return result;
        }

        // Null credentials use the default credentials of the AWS SDK
        private static AmazonS3Client CreateS3Client(S3Provider provider, AWSCredentials? credentials, AmazonS3Config config)
        {
            if (provider.AcceptGzip)
            {
                return credentials == null ? new AcceptGzipAmazonS3Client(config) : new AcceptGzipAmazonS3Client(credentials, config);
            }

            return credentials == null ? new AmazonS3Client(config) : new AmazonS3Client(credentials, config);
        }

        // Read checksumMode, null if it is not set
        private static RequestChecksumCalculation? GetChecksumMode(JObject sourceEntry)
        {
            var value = JsonUtility.GetValueCaseInsensitive(sourceEntry, "checksumMode");

            if (string.IsNullOrEmpty(value))
            {
                return null;
            }

            if (value.Equals("whenSupported", StringComparison.OrdinalIgnoreCase))
            {
                return RequestChecksumCalculation.WHEN_SUPPORTED;
            }

            if (value.Equals("whenRequired", StringComparison.OrdinalIgnoreCase))
            {
                return RequestChecksumCalculation.WHEN_REQUIRED;
            }

            throw new ArgumentException($"Invalid checksumMode '{value}'. Valid values are: whenSupported, whenRequired");
        }

        private static async Task<BlobServiceClient> GetBlobServiceClient(
            ILogger log,
            string? connectionString,
            Uri? pathUri,
            string? container)
        {
            // Path can be used with a connection string.
            // If the path is set and the connection string is not, use the default creds.
            if (pathUri is not null && connectionString is null)
            {
                return new BlobServiceClient(new Uri(pathUri.GetLeftPart(UriPartial.Authority)), new DefaultAzureCredential());
            }

            // Continue with connection string
            if (string.IsNullOrEmpty(connectionString))
            {
                throw new ArgumentException("Missing connectionString for azure account.");
            }

            if (connectionString.Equals(AzureFileSystem.AzureEmptyConnectionString, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Invalid connectionString for azure account.");
            }

            if (string.IsNullOrEmpty(container))
            {
                throw new ArgumentException("Missing container for azure account.");
            }

            var client = new BlobServiceClient(connectionString);
            var sas = client.Uri.Query.TrimStart('?');

            if (string.IsNullOrEmpty(sas))
            {
                await log.LogAsync(LogLevel.Verbose,
                    "connectionString (with access key) is not recommended for azure account. More information here: https://learn.microsoft.com/en-us/azure/storage/common/storage-account-keys-manage?tabs=azure-portal#protect-your-access-keys" + Environment.NewLine +
                    "Use path instead.");

                return client;
            }

            // With a SharedAccessSignature connection string the client URIs include the SAS, which would end up in
            // feed paths, file type checks, and logs. Pass the SAS as a credential to keep the URIs clean.
            return new BlobServiceClient(new Uri(client.Uri.GetLeftPart(UriPartial.Path)), new AzureSasCredential(sas));
        }
    }
}

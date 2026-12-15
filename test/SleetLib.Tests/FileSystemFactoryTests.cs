using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NuGet.Common;
using NuGet.Test.Helpers;
using Sleet;
using Xunit;

namespace SleetLib.Tests
{
    [Collection(EnvironmentVariableCollection.Name)]
    public class FileSystemFactoryTests
    {
        [Fact]
        public async Task CreateFileSystemAsync_WithNoSources_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject();
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "test", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Invalid config. No sources found.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithEmptySourcesArray_ReturnsNull()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray()
            };
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "nonexistent", NullLogger.Instance);

            result.Should().BeNull();
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithNonMatchingSourceName_ReturnsNull()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "differentName",
                        ["type"] = "local",
                        ["path"] = "/tmp/test"
                    }
                }
            };
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "targetName", NullLogger.Instance);

            result.Should().BeNull();
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithLocalType_WithoutPath_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "local",
                        ["type"] = "local"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "local", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Missing path for account.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithLocalType_WithRelativePathAndNoSettings_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "local",
                        ["type"] = "local",
                        ["path"] = "relative/path"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "local", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Cannot use a relative 'path' without a sleet.json file.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithoutConnectionString_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "azure",
                        ["type"] = "azure",
                        ["container"] = "test"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Missing connectionString for azure account.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithoutContainer_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "azure",
                        ["type"] = "azure",
                        ["connectionString"] = "DefaultEndpointsProtocol=https;AccountName=test;AccountKey=key;"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Missing container for azure account.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithEmptyConnectionString_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "azure",
                        ["type"] = "azure",
                        ["connectionString"] = AzureFileSystem.AzureEmptyConnectionString,
                        ["container"] = "test"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Invalid connectionString for azure account.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithoutBucketName_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "s3",
                        ["type"] = "s3",
                        ["region"] = "us-east-1"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Missing bucketName for Amazon S3 account.", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithoutRegionOrServiceURL_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "s3",
                        ["type"] = "s3",
                        ["bucketName"] = "test-bucket"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Either 'region' or 'serviceURL' must be specified for an Amazon S3 account", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithRegionAndServiceURL_UsesRegionToSignRequests()
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["region"] = "fr-par";
                source["serviceURL"] = "https://s3.fr-par.scw.cloud";
            });

            var config = GetS3Config(fileSystem);
            config.AuthenticationRegion.Should().Be("fr-par");
            config.RegionEndpoint.Should().BeNull();
            fileSystem.Root.AbsoluteUri.Should().Be("https://s3.fr-par.scw.cloud/test-bucket/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("https://s3.fr-par.scw.cloud/test-bucket/");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("aws")]
        [InlineData(" ")]
        public async Task CreateFileSystemAsync_WithS3Type_WithDefaultProvider_UsesAmazonS3Defaults(string provider)
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["region"] = "us-west-2";

                if (provider != null)
                {
                    source["provider"] = provider;
                }
            });

            var config = GetS3Config(fileSystem);
            config.RegionEndpoint.Should().Be(Amazon.RegionEndpoint.USWest2);
            config.ForcePathStyle.Should().BeFalse();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_SUPPORTED);
            GetDisablePayloadSigning(fileSystem).Should().BeFalse();
        }

        [Theory]
        [InlineData("r2", null)]
        [InlineData("R2", null)]
        [InlineData(" r2 ", null)]
        [InlineData("r2", "")]
        public async Task CreateFileSystemAsync_WithS3Type_WithCloudflareR2Provider_UsesR2Defaults(string provider, string region)
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = provider;
                source["serviceURL"] = "https://account.r2.cloudflarestorage.com";
                source["baseURI"] = "https://nuget.example.com/";

                if (region != null)
                {
                    source["region"] = region;
                }
            });

            var config = GetS3Config(fileSystem);
            config.AuthenticationRegion.Should().Be("auto");
            config.ForcePathStyle.Should().BeFalse();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_REQUIRED);
            config.ResponseChecksumValidation.Should().Be(ResponseChecksumValidation.WHEN_REQUIRED);
            GetDisablePayloadSigning(fileSystem).Should().BeTrue();
            fileSystem.Root.AbsoluteUri.Should().Be("https://account.r2.cloudflarestorage.com/test-bucket/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("https://nuget.example.com/");
        }

        [Theory]
        [InlineData("http://localhost:9000")]
        [InlineData("http://localhost:9000/")]
        public async Task CreateFileSystemAsync_WithS3Type_WithSelfHostedProvider_UsesPathStyle(string serviceURL)
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = "self-hosted";
                source["serviceURL"] = serviceURL;
            });

            var config = GetS3Config(fileSystem);
            config.ForcePathStyle.Should().BeTrue();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_SUPPORTED);
            GetDisablePayloadSigning(fileSystem).Should().BeFalse();
            fileSystem.Root.AbsoluteUri.Should().Be("http://localhost:9000/test-bucket/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("http://localhost:9000/test-bucket/");
        }

        [Theory]
        [InlineData("gcs")]
        [InlineData("GCS")]
        [InlineData(" gcs ")]
        public async Task CreateFileSystemAsync_WithS3Type_WithGoogleCloudStorageProvider_UsesGcsDefaults(string provider)
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = provider;
            });

            var config = GetS3Config(fileSystem);
            config.ServiceURL.Should().Be("https://storage.googleapis.com/");
            config.AuthenticationRegion.Should().Be("auto");
            config.RegionEndpoint.Should().BeNull();
            config.ForcePathStyle.Should().BeTrue();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_REQUIRED);
            config.ResponseChecksumValidation.Should().Be(ResponseChecksumValidation.WHEN_REQUIRED);
            GetDisablePayloadSigning(fileSystem).Should().BeTrue();

            // The XML API url of the bucket is also its public url, baseURI isn't needed
            fileSystem.Root.AbsoluteUri.Should().Be("https://storage.googleapis.com/test-bucket/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("https://storage.googleapis.com/test-bucket/");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithGoogleCloudStorageProviderAndServiceURL_UsesServiceURL()
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = "gcs";
                source["serviceURL"] = "https://storage-example.p.googleapis.com";
            });

            GetS3Config(fileSystem).ServiceURL.Should().Be("https://storage-example.p.googleapis.com/");
            fileSystem.Root.AbsoluteUri.Should().Be("https://storage-example.p.googleapis.com/test-bucket/");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithGoogleCloudStorageProvider_DownloadsGzipFilesAsStored()
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = "gcs";
            });

            using (var handler = new GoogleCloudStorageHandler())
            using (var stream = new MemoryStream())
            {
                var config = GetS3Config(fileSystem);
                config.HttpClientFactory = new StubHttpClientFactory(handler);

                // Sign the retry again, the header must not be signed on any attempt
                config.ResignRetries = true;

                var client = (IAmazonS3)GetPrivateField(fileSystem, "_client");
                var contentEncoding = await AmazonS3FileSystemAbstraction.DownloadFileAsync(client, "test-bucket", "index.json", stream, TestContext.Current.CancellationToken);

                contentEncoding.Should().Be("gzip");
                stream.ToArray().Should().Equal(handler.StoredFile);
                handler.Requests.Should().HaveCount(2);
                handler.Requests.Should().AllSatisfy(request =>
                {
                    request.AcceptEncoding.Should().Be("gzip");
                    request.Authorization.Should().Contain("SignedHeaders=").And.NotContain("accept-encoding");
                });
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithSettings_OverridesProviderDefaults()
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = "r2";
                source["serviceURL"] = "https://account.r2.cloudflarestorage.com";
                source["baseURI"] = "https://nuget.example.com/";
                source["region"] = "us-east-1";
                source["disablePayloadSigning"] = false;
                source["checksumMode"] = "whenSupported";
                source["forcePathStyle"] = true;
            });

            var config = GetS3Config(fileSystem);
            config.AuthenticationRegion.Should().Be("us-east-1");
            config.ForcePathStyle.Should().BeTrue();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_SUPPORTED);
            config.ResponseChecksumValidation.Should().Be(ResponseChecksumValidation.WHEN_SUPPORTED);
            GetDisablePayloadSigning(fileSystem).Should().BeFalse();
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithSelfHostedProviderAndForcePathStyleFalse_UsesVirtualHostStyle()
        {
            var fileSystem = await CreateS3FileSystemAsync(source =>
            {
                source["provider"] = "self-hosted";
                source["serviceURL"] = "https://s3.example.com";
                source["forcePathStyle"] = false;
                source["checksumMode"] = "WhenRequired";
            });

            var config = GetS3Config(fileSystem);
            config.ForcePathStyle.Should().BeFalse();
            config.RequestChecksumCalculation.Should().Be(RequestChecksumCalculation.WHEN_REQUIRED);
            config.ResponseChecksumValidation.Should().Be(ResponseChecksumValidation.WHEN_REQUIRED);
        }

        [Theory]
        [InlineData("r2", "Missing serviceURL for Cloudflare R2 account.")]
        [InlineData("self-hosted", "Missing serviceURL for self-hosted S3 account.")]
        public async Task CreateFileSystemAsync_WithS3Type_WithProviderAndWithoutServiceURL_ThrowsArgumentException(string provider, string message)
        {
            var settings = GetS3Settings(source =>
            {
                source["provider"] = provider;
                source["region"] = "us-east-1";
                source["baseURI"] = "https://nuget.example.com/";
            });

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, new LocalCache(), "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains(message, ex.Message);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("https://account.r2.cloudflarestorage.com/test-bucket/")]
        public async Task CreateFileSystemAsync_WithS3Type_WithCloudflareR2ProviderAndWithoutBaseURI_ThrowsArgumentException(string path)
        {
            var settings = GetS3Settings(source =>
            {
                source["provider"] = "r2";
                source["serviceURL"] = "https://account.r2.cloudflarestorage.com";

                if (path != null)
                {
                    source["path"] = path;
                }
            });

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, new LocalCache(), "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Missing baseURI for Cloudflare R2 account.", ex.Message);
        }

        [Theory]
        [InlineData("2")]
        [InlineData("default")]
        [InlineData("when_required")]
        public async Task CreateFileSystemAsync_WithS3Type_WithInvalidChecksumMode_ThrowsArgumentException(string checksumMode)
        {
            var settings = GetS3Settings(source =>
            {
                source["region"] = "us-east-1";
                source["checksumMode"] = checksumMode;
            });

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, new LocalCache(), "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains($"Invalid checksumMode '{checksumMode}'. Valid values are: whenSupported, whenRequired", ex.Message);
        }

        [Theory]
        [InlineData("b2")]
        [InlineData(" b2 ")]
        public async Task CreateFileSystemAsync_WithS3Type_WithUnknownProvider_ThrowsArgumentException(string provider)
        {
            var settings = GetS3Settings(source =>
            {
                source["provider"] = provider;
                source["serviceURL"] = "https://s3.us-west-004.backblazeb2.com";
            });

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, new LocalCache(), "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Unknown provider 'b2' for s3 source. Valid values are: aws, r2, self-hosted, gcs", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithInvalidServerSideEncryption_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "s3",
                        ["type"] = "s3",
                        ["bucketName"] = "test-bucket",
                        ["region"] = "us-east-1",
                        ["serverSideEncryptionMethod"] = "InvalidMethod"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("Only 'None' or 'AES256' are currently supported for serverSideEncryptionMethod", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithInvalidProfileName_ThrowsArgumentException()
        {
            var settings = new LocalSettings();
            settings.Json = new JObject
            {
                ["sources"] = new JArray
                {
                    new JObject
                    {
                        ["name"] = "s3",
                        ["type"] = "s3",
                        ["bucketName"] = "test-bucket",
                        ["region"] = "us-east-1",
                        ["profileName"] = "nonexistent-profile"
                    }
                }
            };
            var cache = new LocalCache();

            Func<Task> act = async () => await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var ex = await Assert.ThrowsAsync<ArgumentException>(act);
            Assert.Contains("The specified AWS profileName nonexistent-profile could not be found", ex.Message);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithValidLocalConfiguration_CreatesPhysicalFileSystem()
        {
            using (var testDir = new TestFolder())
            {
                var settings = new LocalSettings();
                settings.Path = Path.Combine(testDir.Root, "sleet.json");
                settings.Json = new JObject
                {
                    ["sources"] = new JArray
                    {
                        new JObject
                        {
                            ["name"] = "local",
                            ["type"] = "local",
                            ["path"] = testDir.Root,
                            ["baseURI"] = "https://example.com/feed/"
                        }
                    }
                };
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "local", NullLogger.Instance);

                result.Should().NotBeNull();
                result.Should().BeOfType<PhysicalFileSystem>();
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithLocalType_WithEmptyPath_UsesSettingsDirectory()
        {
            using (var testDir = new TestFolder())
            {
                var settings = CreateSettings("local", new JObject
                {
                    ["type"] = "local",
                    ["path"] = string.Empty,
                    ["baseURI"] = "https://example.test/feed/"
                });
                settings.Path = Path.Combine(testDir.Root, "sleet.json");
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "local", NullLogger.Instance);

                var fileSystem = Assert.IsType<PhysicalFileSystem>(result);
                fileSystem.Root.LocalPath.TrimEnd(Path.DirectorySeparatorChar).Should().Be(testDir.Root.TrimEnd(Path.DirectorySeparatorChar));
                fileSystem.BaseURI.AbsoluteUri.Should().Be("https://example.test/feed/");
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithLocalType_WithRelativePath_ResolvesAgainstSettingsDirectory()
        {
            using (var testDir = new TestFolder())
            {
                var feedPath = Path.Combine(testDir.Root, "relative-feed");
                var settings = CreateSettings("local", new JObject
                {
                    ["type"] = "local",
                    ["path"] = "relative-feed"
                });
                settings.Path = Path.Combine(testDir.Root, "sleet.json");
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "local", NullLogger.Instance);

                var fileSystem = Assert.IsType<PhysicalFileSystem>(result);
                fileSystem.Root.LocalPath.TrimEnd(Path.DirectorySeparatorChar).Should().Be(feedPath.TrimEnd(Path.DirectorySeparatorChar));
                fileSystem.BaseURI.Should().Be(fileSystem.Root);
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithEnvironmentFeed_AcceptsOldMisspelledName()
        {
            using (var testDir = new TestFolder())
            {
                var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["SLEET_FEED_TYPE"] = "local",
                    ["SLEET_FEED_PATH"] = testDir.Root
                };

                using (new EnvironmentVariableScope(("SLEET_FEED_TYPE", null), ("SLEET_FEED_PATH", null)))
                {
                    var settings = LocalSettings.Load("none", mappings);
                    var cache = new LocalCache();

                    var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "envirnoment_feed", NullLogger.Instance);

                    var fileSystem = Assert.IsType<PhysicalFileSystem>(result);
                    fileSystem.Root.LocalPath.TrimEnd(Path.DirectorySeparatorChar).Should().Be(testDir.Root.TrimEnd(Path.DirectorySeparatorChar));
                }
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithSettingsFileSourceNamedEnvironmentFeed_DoesNotAcceptOldMisspelledName()
        {
            using (var testDir = new TestFolder())
            {
                var settings = CreateSettings("environment_feed", new JObject
                {
                    ["type"] = "local",
                    ["path"] = testDir.Root
                });
                settings.Path = Path.Combine(testDir.Root, "sleet.json");
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "envirnoment_feed", NullLogger.Instance);

                result.Should().BeNull();
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithSourceNamedOldEnvironmentFeedName_UsesThatSource()
        {
            using (var testDir = new TestFolder())
            {
                var oldNamePath = Path.Combine(testDir.Root, "old-name");
                var settings = new LocalSettings
                {
                    Json = new JObject
                    {
                        ["sources"] = new JArray
                        {
                            new JObject
                            {
                                ["name"] = "environment_feed",
                                ["type"] = "local",
                                ["path"] = Path.Combine(testDir.Root, "new-name")
                            },
                            new JObject
                            {
                                ["name"] = "envirnoment_feed",
                                ["type"] = "local",
                                ["path"] = oldNamePath
                            }
                        }
                    }
                };
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "envirnoment_feed", NullLogger.Instance);

                var fileSystem = Assert.IsType<PhysicalFileSystem>(result);
                fileSystem.Root.LocalPath.TrimEnd(Path.DirectorySeparatorChar).Should().Be(oldNamePath);
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithPathOnly_CreatesAzureFileSystem()
        {
            var settings = CreateSettings("azure", new JObject
            {
                ["type"] = "azure",
                ["container"] = "feed",
                ["path"] = "https://account.blob.core.windows.net/feed/sub/",
                ["baseURI"] = "https://cdn.example.test/feed/sub/",
                ["feedSubPath"] = "ignored"
            });
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", NullLogger.Instance);

            var fileSystem = Assert.IsType<AzureFileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be("https://account.blob.core.windows.net/feed/sub/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("https://cdn.example.test/feed/sub/");
            fileSystem.FeedSubPath.Should().Be("sub/");
            fileSystem.GetRelativePath(fileSystem.GetPath("index.json")).Should().Be("sub/index.json");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithConnectionString_CreatesAzureFileSystemAndLogsWarning()
        {
            var log = new TestLogger();
            var settings = CreateSettings("azure", new JObject
            {
                ["type"] = "azure",
                ["container"] = "feed",
                ["connectionString"] = GetAzureConnectionString(),
                ["immutableCacheControl"] = "public, max-age=31536000",
                ["mutableCacheControl"] = "no-cache"
            });
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", log);

            var fileSystem = Assert.IsType<AzureFileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be("https://account.blob.core.windows.net/feed/");
            fileSystem.BaseURI.Should().Be(fileSystem.Root);
            log.GetMessages().Should().Contain("connectionString (with access key) is not recommended for azure account.");
        }

        [Theory]
        [InlineData("BlobEndpoint=https://account.blob.core.windows.net/;SharedAccessSignature=sv=2026-10-06&sr=c&sp=rwdl&sig=secret", null, "https://account.blob.core.windows.net/feed/")]
        [InlineData("BlobEndpoint=https://account.blob.core.windows.net/;SharedAccessSignature=?sv=2026-10-06&sr=c&sp=rwdl&sig=secret", "https://account.blob.core.windows.net/feed/sub/", "https://account.blob.core.windows.net/feed/sub/")]
        [InlineData("DefaultEndpointsProtocol=https;AccountName=account;SharedAccessSignature=sv=2026-10-06&ss=b&srt=co&sp=rwdl&sig=secret;EndpointSuffix=core.windows.net", null, "https://account.blob.core.windows.net/feed/")]
        public async Task CreateFileSystemAsync_WithAzureType_WithSasConnectionString_KeepsSasOutOfFeedUris(string connectionString, string path, string expectedRoot)
        {
            var log = new TestLogger();
            var source = new JObject
            {
                ["type"] = "azure",
                ["container"] = "feed",
                ["connectionString"] = connectionString
            };

            if (path != null)
            {
                source["path"] = path;
            }

            var settings = CreateSettings("azure", source);
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", log);

            var fileSystem = Assert.IsType<AzureFileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be(expectedRoot);
            fileSystem.BaseURI.Should().Be(fileSystem.Root);
            log.GetMessages().Should().NotContain("with access key");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithAzureType_WithSasInPath_ThrowsWithoutTheSas()
        {
            var settings = CreateSettings("azure", new JObject
            {
                ["type"] = "azure",
                ["container"] = "feed",
                ["path"] = "https://account.blob.core.windows.net/feed/?sv=2026-10-06&sr=c&sp=rwdl&sig=secret"
            });
            var cache = new LocalCache();

            var ex = await Assert.ThrowsAsync<ArgumentException>(() => FileSystemFactory.CreateFileSystemAsync(settings, cache, "azure", NullLogger.Instance));

            ex.Message.Should().StartWith("Invalid path for azure account. The path can't contain a query, such as a shared access signature (SAS).");
            ex.Message.Should().NotContain("secret");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithExplicitKeysAndRegion_CreatesAmazonS3FileSystem()
        {
            var settings = CreateSettings("s3", new JObject
            {
                ["type"] = "s3",
                ["bucketName"] = "test-bucket",
                ["region"] = "us-east-1",
                ["accessKeyId"] = "access-key",
                ["secretAccessKey"] = "secret-key"
            });
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be("https://s3.amazonaws.com/test-bucket/");
            fileSystem.BaseURI.Should().Be(fileSystem.Root);
            fileSystem.FeedSubPath.Should().BeNull();
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithPathBaseUriAndOptions_CreatesAmazonS3FileSystem()
        {
            var settings = CreateSettings("s3", new JObject
            {
                ["type"] = "s3",
                ["bucketName"] = "bucket-name",
                ["region"] = "us-west-2",
                ["accessKeyId"] = "access-key",
                ["secretAccessKey"] = "secret-key",
                ["path"] = "https://s3-us-west-2.amazonaws.com/bucket-name/feed/sub/",
                ["baseURI"] = "https://cdn.example.test/feed/sub/",
                ["feedSubPath"] = "feed/sub",
                ["serverSideEncryptionMethod"] = "AES256",
                ["compress"] = false,
                ["acl"] = "public-read",
                ["disablePayloadSigning"] = true,
                ["immutableCacheControl"] = "public, max-age=31536000",
                ["mutableCacheControl"] = "no-cache"
            });
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be("https://s3-us-west-2.amazonaws.com/bucket-name/feed/sub/");
            fileSystem.BaseURI.AbsoluteUri.Should().Be("https://cdn.example.test/feed/sub/");
            fileSystem.FeedSubPath.Should().Be("feed/sub/");
            fileSystem.GetRelativePath(fileSystem.GetPath("index.json")).Should().Be("feed/sub/index.json");
            fileSystem.Get("index.json").EntityUri.AbsoluteUri.Should().Be("https://cdn.example.test/feed/sub/index.json");
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithServiceUrlAndPath_CreatesAmazonS3FileSystem()
        {
            var settings = CreateSettings("s3", new JObject
            {
                ["type"] = "s3",
                ["bucketName"] = "bucket-name",
                ["serviceURL"] = "https://s3.example.test",
                ["accessKeyId"] = "access-key",
                ["secretAccessKey"] = "secret-key",
                ["path"] = "https://s3.example.test/bucket-name/"
            });
            var cache = new LocalCache();

            var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

            var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
            fileSystem.Root.AbsoluteUri.Should().Be("https://s3.example.test/bucket-name/");
            fileSystem.BaseURI.Should().Be(fileSystem.Root);
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithEnvironmentCredentials_CreatesAmazonS3FileSystem()
        {
            using (new EnvironmentVariableScope(
                ("AWS_ACCESS_KEY_ID", "environment-access-key"),
                ("AWS_SECRET_ACCESS_KEY", "environment-secret-key"),
                ("AWS_CONTAINER_CREDENTIALS_RELATIVE_URI", null)))
            {
                var settings = CreateSettings("s3", new JObject
                {
                    ["type"] = "s3",
                    ["bucketName"] = "test-bucket",
                    ["region"] = "us-east-2"
                });
                var cache = new LocalCache();

                var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

                var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
                fileSystem.Root.AbsoluteUri.Should().Be("https://s3-us-east-2.amazonaws.com/test-bucket/");
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithServiceURLAndDefaultCredentials_CreatesAmazonS3FileSystem()
        {
            using (var testDir = new TestFolder())
            {
                var credentialsFile = Path.Combine(testDir.Root, "credentials");
                var configFile = Path.Combine(testDir.Root, "config");
                File.WriteAllText(credentialsFile, @"
[default]
aws_access_key_id = default-access-key
aws_secret_access_key = default-secret-key
");
                File.WriteAllText(configFile, string.Empty);

                using (new EnvironmentVariableScope(
                    ("AWS_SHARED_CREDENTIALS_FILE", credentialsFile),
                    ("AWS_CONFIG_FILE", configFile),
                    ("AWS_EC2_METADATA_DISABLED", "true")))
                {
                    var settings = CreateSettings("s3", new JObject
                    {
                        ["type"] = "s3",
                        ["provider"] = "self-hosted",
                        ["bucketName"] = "test-bucket",
                        ["serviceURL"] = "http://localhost:9000"
                    });

                    // Fake credentials would fail an STS check, it must be skipped without a region endpoint
                    var result = await FileSystemFactory.CreateFileSystemAsync(settings, new LocalCache(), "s3", NullLogger.Instance);

                    var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
                    GetS3Config(fileSystem).RegionEndpoint.Should().BeNull();
                    fileSystem.Root.AbsoluteUri.Should().Be("http://localhost:9000/test-bucket/");
                }
            }
        }

        [Fact]
        public async Task CreateFileSystemAsync_WithS3Type_WithCredentialsProfile_CreatesAmazonS3FileSystem()
        {
            using (var testDir = new TestFolder())
            {
                var credentialsFile = Path.Combine(testDir.Root, "credentials");
                var configFile = Path.Combine(testDir.Root, "config");
                File.WriteAllText(credentialsFile, @"
[test-profile]
aws_access_key_id = profile-access-key
aws_secret_access_key = profile-secret-key
");
                File.WriteAllText(configFile, string.Empty);

                using (new EnvironmentVariableScope(
                    ("AWS_SHARED_CREDENTIALS_FILE", credentialsFile),
                    ("AWS_CONFIG_FILE", configFile),
                    ("AWS_ACCESS_KEY_ID", null),
                    ("AWS_SECRET_ACCESS_KEY", null),
                    ("AWS_CONTAINER_CREDENTIALS_RELATIVE_URI", null)))
                {
                    var originalProfileLocation = AWSConfigs.AWSProfilesLocation;
                    try
                    {
                        AWSConfigs.AWSProfilesLocation = credentialsFile;
                        var settings = CreateSettings("s3", new JObject
                        {
                            ["type"] = "s3",
                            ["bucketName"] = "profile-bucket",
                            ["region"] = "us-east-1",
                            ["profileName"] = "test-profile"
                        });
                        var cache = new LocalCache();

                        var result = await FileSystemFactory.CreateFileSystemAsync(settings, cache, "s3", NullLogger.Instance);

                        var fileSystem = Assert.IsType<AmazonS3FileSystem>(result);
                        fileSystem.Root.AbsoluteUri.Should().Be("https://s3.amazonaws.com/profile-bucket/");
                    }
                    finally
                    {
                        AWSConfigs.AWSProfilesLocation = originalProfileLocation;
                    }
                }
            }
        }

        private static LocalSettings CreateSettings(string name, JObject source)
        {
            if (!source.Properties().Any(e => StringComparer.OrdinalIgnoreCase.Equals(e.Name, "name")))
            {
                source.AddFirst(new JProperty("name", name));
            }

            return new LocalSettings
            {
                Json = new JObject
                {
                    ["sources"] = new JArray(source)
                }
            };
        }

        private static string GetAzureConnectionString()
        {
            return "DefaultEndpointsProtocol=https;AccountName=account;AccountKey=YWJjZA==;EndpointSuffix=core.windows.net";
        }

        internal static LocalSettings GetS3Settings(Action<JObject> configure)
        {
            var source = new JObject
            {
                ["type"] = "s3",
                ["bucketName"] = "test-bucket",
                ["accessKeyId"] = "key",
                ["secretAccessKey"] = "secret"
            };

            configure(source);

            return CreateSettings("s3", source);
        }

        internal static async Task<AmazonS3FileSystem> CreateS3FileSystemAsync(Action<JObject> configure)
        {
            var result = await FileSystemFactory.CreateFileSystemAsync(GetS3Settings(configure), new LocalCache(), "s3", NullLogger.Instance);

            return result.Should().BeOfType<AmazonS3FileSystem>().Subject;
        }

        private static AmazonS3Config GetS3Config(AmazonS3FileSystem fileSystem)
        {
            var client = (IAmazonS3)GetPrivateField(fileSystem, "_client");

            return (AmazonS3Config)client.Config;
        }

        private static bool GetDisablePayloadSigning(AmazonS3FileSystem fileSystem)
        {
            return (bool)GetPrivateField(fileSystem, "_disablePayloadSigning");
        }

        private static object GetPrivateField(AmazonS3FileSystem fileSystem, string name)
        {
            return typeof(AmazonS3FileSystem)
                .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
                .GetValue(fileSystem);
        }

        // Google Cloud Storage decompresses gzip files for clients that do not accept gzip and returns a weak ETag
        private sealed class GoogleCloudStorageHandler : HttpMessageHandler
        {
            private const string Json = "{\"version\":\"3.0.0\"}";

            public byte[] StoredFile { get; } = AmazonS3TestUtility.GzipUtf8(Json);

            public List<(string AcceptEncoding, string Authorization)> Requests { get; } = new();

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add((GetHeader(request, "Accept-Encoding"), GetHeader(request, "Authorization")));

                // Fail the first attempt to retry the request
                if (Requests.Count == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent("<Error><Code>InternalError</Code><Message>failed</Message></Error>", Encoding.UTF8, "application/xml")
                    });
                }

                var md5 = Convert.ToHexString(MD5.HashData(StoredFile)).ToLowerInvariant();
                var response = new HttpResponseMessage(HttpStatusCode.OK);

                if (request.Headers.AcceptEncoding.Any(e => e.Value == "gzip"))
                {
                    response.Content = new ByteArrayContent(StoredFile);
                    response.Content.Headers.ContentEncoding.Add("gzip");
                    response.Headers.TryAddWithoutValidation("ETag", $"\"{md5}\"");
                }
                else
                {
                    response.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(Json));
                    response.Headers.TryAddWithoutValidation("ETag", $"W/\"{md5}\"");
                }

                return Task.FromResult(response);
            }

            private static string GetHeader(HttpRequestMessage request, string name)
            {
                return request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
            }
        }

        private sealed class StubHttpClientFactory : HttpClientFactory
        {
            private readonly HttpMessageHandler _handler;

            public StubHttpClientFactory(HttpMessageHandler handler)
            {
                _handler = handler;
            }

            public override HttpClient CreateHttpClient(IClientConfig clientConfig)
            {
                return new HttpClient(_handler, disposeHandler: false);
            }

            public override bool UseSDKHttpClientCaching(IClientConfig clientConfig)
            {
                return false;
            }
        }
    }
}
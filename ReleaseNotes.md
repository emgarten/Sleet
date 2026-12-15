# Release Notes

## 8.1.0
* Added support for Azure shared access signatures (SAS) in `connectionString`, including user delegation, service, and account SAS. Sleet keeps the SAS out of feed files and logs, and rejects a SAS in `path`. See [Azure authentication](doc/auth-azure.md#shared-access-signatures) [Issue](https://github.com/emgarten/Sleet/issues/344)

## 8.0.0
* Added a [package gallery](doc/gallery.md) at the root of the feed with package search, version details, dependencies, and readmes
  * Run `sleet gallery update` to add it to an existing feed, or `sleet gallery remove` to remove it
* Removed .NET 8 and 9 support. Sleet and SleetLib now require .NET 10 or later
* Removed the symbol server, symbols APIs in SleetLib, and `sleet init --with-symbols`. Embed PDBs in your packages instead. See [symbol server migration](doc/symbol-server.md)
  * Existing feeds still work, but symbols are no longer updated. Back up symbols packages with `sleet download` before removing them with `sleet recreate --force`
* Upgrade all Sleet clients that share a feed to 8.0 to avoid older clients removing the gallery, conflicting with symbol server changes, or bypassing the improved S3 feed lock
* Added `--set key:value` to `sleet init` and `sleet recreate` for [feed settings](doc/feed-settings.md). `sleet feed-settings --set` now rejects unknown keys and invalid values
* `sleet init` no longer changes existing feeds. Use `sleet recreate --set` to change settings that require rebuilding the feed [Issue](https://github.com/emgarten/Sleet/issues/251)
* Added support for [Cloudflare R2](doc/feed-type-cloudflare.md), [Google Cloud Storage](doc/feed-type-gcs.md), and self-hosted S3 storage with the `provider` setting and `sleet create-config --provider`
* Improved S3 compatible storage configuration with `forcePathStyle`, `checksumMode`, and support for a signing `region` and default AWS credentials with `serviceURL`. `path` is no longer required with `serviceURL`
* Fixed S3 bucket creation and missing-package responses that caused restore failures and Visual Studio credential prompts. Newly created public AWS buckets also allow public listing; existing buckets are unchanged. See [S3 bucket permissions](doc/feed-type-s3.md#fix-403-responses-for-missing-packages)
* Fixed concurrent clients acquiring the same S3 feed lock on services that support conditional writes [Issue](https://github.com/emgarten/Sleet/issues/252)
* Added `sleet unlock` to inspect and remove stuck local and S3 feed locks, with `--lock-id` and `--older-than` safeguards. See [feed locking](doc/locking.md#remove-a-stuck-lock)
* `sleet recreate` now checks for problems before changing the feed, preventing loss of packages missing from the package index. `--force` bypasses these checks and can discard packages
* `sleet recreate --nupkg-path` now requires a new or empty folder outside the feed and preserves folders it did not create
* Fixed package loss when recreating local feeds with a separate `baseURI`, and preserved nested feeds during `destroy` and `recreate` [Issue](https://github.com/emgarten/Sleet/issues/257) [Issue](https://github.com/emgarten/Sleet/issues/256)
* Fixed `destroy` and `recreate` on Azure feeds using `feedSubPath` and S3 feeds with colons in file names
* Rejected invalid package ids that could overwrite feed files or write packages outside the download folder
* Updated System.Security.Cryptography.Pkcs to address advisories GHSA-2fmv-rv2c-59x7 and GHSA-846f-f764-76mx
* Fixed Sleet failing to start when installed with `dotnet tool install --allow-roll-forward` [Issue](https://github.com/emgarten/Sleet/issues/247)
* Fixed `sleet delete --reason` not saving the reason in the catalog [Issue](https://github.com/emgarten/Sleet/issues/255)
* Fixed relative paths and duplicate source properties in `.netconfig` files [Issue](https://github.com/emgarten/Sleet/issues/258) [Issue](https://github.com/emgarten/Sleet/issues/254)

## 7.2.0
* Added `--verbosity <level>` (`-V`) option to control console output
* Adjusted minimal verbosity to show the main actions and final result
* Update NuGet.* packages to 7.6.0 to address advisory GHSA-g4vj-cjjj-v7hg

## 7.1.1
* Update NuGet.* packages to 7.3.0

## 7.1.0
* Added `immutableCacheControl` and `mutableCacheControl` configuration options for Azure Storage and Amazon S3 feeds
  * `immutableCacheControl` - Controls caching for versioned immutable files (.nupkg, .nuspec, .xml, .dll, .pdb, icons, readmes). Default: `no-store`
  * `mutableCacheControl` - Controls caching for mutable feed metadata (.json, .svg). Default: `no-store`
  * Both settings support standard Cache-Control header values (e.g., `public, max-age=31536000, immutable`)

## 7.0.0
* Add net10.0 support, remove netstandard2.0, net6.0 support
* Update NuGet.* packages to 7.0.1

## 6.5.13
* Update Azure.Identity to 1.15.0

## 6.5.10
* Fixed json parsing error on push for S3 [PR](https://github.com/emgarten/Sleet/pull/221)
* Updated McMaster.CommandLineUtils to the 4.1.1 and made several improvements to command line error handling
* Misc bug fixes

## 6.5.0
* Added README support. Flatcontainer will now place the README alongside the icon and nuspec files. Visual Studio package search will display README files the same as it does for nuget.org.

## 6.4.0
* Added disablePayloadSigning option for S3 feeds [PR](https://github.com/emgarten/Sleet/pull/211)

## 6.3.0
* Added net9.0 support
* Updated NuGet.* packages to 6.12.1

## 6.2.0
* S3 support for setting an ACL on upload. Feeds using scaleway object storage can now make files public during push.

## 6.1.0
* Updated AWS SDK packages to improve support for non AWS S3 storage
* Updated Azure Storage and Azure Identity packages to fix vulnerability

## 6.0.2
* Fixed a bug where Azure feeds failed when path was not set to the full container URI [Issue](https://github.com/emgarten/Sleet/issues/197)

## 6.0.0
* Moved from Microsoft.Azure.Storage.Blob to Azure.Storage.Blobs [PR](https://github.com/emgarten/Sleet/pull/191)
* Added support for Managed Identity and DefaultAzureCredential with Azure storage accounts [PR](https://github.com/emgarten/Sleet/pull/195)

## 5.2.12
* Update NuGet.* packages to 6.9.1 to address CVE-2024-0057 [Issue](https://github.com/emgarten/Sleet/issues/189)

## 5.2.11
* AWS S3 feeds with sub paths are now fully removed during destroy.

## 5.2.6
* Updated all AWS SDKs to the latest

## 5.2.5
* Added net8.0 support, removed net7.0
* Updated NuGet.* packages to 6.8.0
* Updated AWS SDK
* Fixed AWS S3 bucket public policy for new bucket creation [PR](https://github.com/emgarten/Sleet/pull/181)

## 5.1.0
* Added net7.0 support
* Update AWS SDK
* Added AWS SSO profile support

## 5.0.6
* Updated NuGet.* packages to 6.2.1
* Fixed deleted AWS bucket handling [PR](https://github.com/emgarten/Sleet/pull/161)

## 5.0.0
* Added net6.0 for LTS support, removed net5.0
* Changed azure container default name to lowercase [PR](https://github.com/emgarten/Sleet/pull/156)

## 4.1.0
* Sleet.exe is now produced by dotnet publish as a standalone file instead of by ILMerge
* Removed net472 support from SleetLib

## 4.0.0
* Added net5.0 support
* Dropped netcoreapp2.1 and netcoreapp3.1 support
* Badges are now enabled by default
* SVG badges have been removed in favor of using shields.io via json files from the feed
* Added prune by release labels option to package retention
* Added package icon support. Icons will be added to flatcontainer
* Removed iconUrl support
* Added external search support and feed setting

## 3.2.1
* Added badge json for shields.io support [PR](https://github.com/emgarten/Sleet/pull/133)
* Removed gzip compression for badges

## 3.2.0
* dotnet config support [PR](https://github.com/emgarten/Sleet/pull/128)

## 3.1.26
* Version badge svg support
* DefaultWebProxy support for authenticated proxies
* Updated S3 SDK
* S3 error handling and encryption fixes

## 3.1.0
* Package retention commands have been added to support pruning feed packages by version. [PR](https://github.com/emgarten/Sleet/pull/110)
* Fixed bug in specifying S3 feed type through env vars [PR](https://github.com/emgarten/Sleet/pull/108)
* S3 compatible storage support [PR](https://github.com/emgarten/Sleet/pull/99)

## 3.0.24
* netcoreapp3.0 -> netcoreapp3.1
* PDBs are now embedded in the dlls
* Updated package dependencies on NuGet
* Updated nuspec properties

## 3.0.19
* Improve feed lock error logging

## 3.0.14
* netcoreapp3.0 tool support

## 3.0.8
* Support for AWS environment variables and docker environments

## 3.0.0
* Moved Sleet.exe from the package 'Sleet' to 'SleetExe' *breaking change*
* Init command will now automatically create a public bucket/container if it does not exist already. *breaking change*
* Push command will now automatically create a public bucket/container and initialize a feed using the default settings if it does not exist already. *breaking change*
* Removed client/feed version compat checks based on the minor version of sleet.
* Added capabilities for client/feed compat checks.
* Remove netstandard1.0 *breaking change*

## 2.3.75
* Added Download command options: --no-lock --skip-existing --ignore-errors
* Skip package SHA512 hashing when the catalog is disabled. Package details blobs will no longer write this extra property.
* ISleetFile.Link support
* Nupkgs are no longer copied to the temp cache during push. This improves perf and saves disk space for large pushes.
* Reduced default log output, http get/push calls will now only be shown on verbose mode.
* Performance summary displays where time was spent during push operations.
* Push batch support. Instead of pushing possibly hundreds of thousands of packages at once push will now load nupkgs in batches and process them to avoid running out of memory.
* Files are now ordered during upload. Index files will be pushed last to help avoid conflicts on the client when the feed is still incomplete.
* Increased the delay for obtaining a file lock on azure feeds. Cleaned up file lock logging.

## 2.3.36
* Path property in sleet.json can now be a relative path for local feeds

## 2.3.35
* Performance improvements, packages are added in batch to reduce the number of file read/writes.
* Add/removes within a service are done in parallel where possible.
* nupkg files are read in parallel before locking the feed to reduce the amount of time spent in the lock.

## 2.3.33
* Local feeds will contian baseURI by default when using createconfig.
* Local feeds will fail if path contains an http URI. baseURI should be used instead.

## 2.3.31
* Path property in sleet.json is now optional for azure and s3 feeds. If not provided it will be resolved from the container/bucket.
* Added support for tokenized sleet.json files
* Added --property support for passing in setting values
* Added SLEET_FEED_ env var support

## 2.3.0
* Added Amazon S3 support (skarllot)
* Fix for createconfig json formatting

## 2.2.0
* Fix for multiple catalog pages
* Sleet versions of the same semantic version patch will no longer require upgrading the feed to work together.

## 2.1.0
* Fix for race condition when reading symbols files
* Props path fix
* Improved exists check performance

## 2.0.0
* Improved console output progress display.
* Performance improvements, files are committed to the feed in parallel which cuts push time in half for some scenarios.
* Symbols feed support, symbols packages will be stored in the feed and dll and pdb files will be available for debuggers.
* Catalog is disabled by default, this improves perf for feeds which overwrite packages.
* Invalid command arguments now return a non-zero exit code.
* Adds package details from the catalog to the registration package details page when the catalog is disabled.
* Moved from netstandard1.3 to netstandard2.0

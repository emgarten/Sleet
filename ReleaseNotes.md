# Release Notes

## 8.0.0
* Added a package gallery written to `index.html` at the root of the feed
  * Browse and filter packages, then drill down to a package's versions and a single version's details, dependencies, and readme
  * Readmes render as markdown, including GitHub tables, task lists, and alerts. HTML and script links in a readme are not rendered
  * Readme images load only after selecting **Show images**, unless they're under the feed's URL or from the badge hosts that nuget.org allows
  * The page only runs its own scripts. CDN features that rewrite scripts, such as Cloudflare Rocket Loader, must be off for the feed
  * Every view is linkable, for example `index.html#package/Newtonsoft.Json/13.0.3`
  * Links to the gallery show a title and description in apps that preview links, such as Slack, Discord, and Teams
  * Dark mode by default, with a light mode toggle in the header
  * Visual Studio links packages to their gallery page on feeds served over https
  * Azure and S3 feeds store `index.html` gzipped, the same as JSON files. S3 feeds follow the `compress` setting
  * Run `sleet gallery update` to add the gallery to an existing feed, or to replace it with the gallery from the running version of Sleet, without recreating the feed
  * Run `sleet gallery remove` to remove the gallery from a feed, or create a new feed without it with `sleet init --set galleryenabled:false`. See [gallery docs](doc/gallery.md)
  * A custom `index.html` can be used instead. Creating the feed and pushing don't overwrite it, but `sleet gallery update` replaces it
* Added `--set key:value` to `sleet init` and `sleet recreate` to choose [feed settings](doc/feed-settings.md) when a feed is created or rebuilt. Can be repeated, and checks keys and values before changing the feed
* `sleet feed-settings --set` now only accepts the feed setting keys that Sleet uses, and checks their values, like `init` and `recreate`. Before, a misspelled key was saved and had no effect. `--unset` still removes any key [Issue](https://github.com/emgarten/Sleet/issues/260)
* `sleet feed-settings` only says to run `sleet recreate` when a change needs it, such as turning the catalog on or off, and names those settings. Turning the gallery on or off names the `sleet gallery` command to run instead [Issue](https://github.com/emgarten/Sleet/issues/267)
* `sleet init` no longer changes a feed that already exists. Before, it turned the catalog off and pointed search back to the static search files [Issue](https://github.com/emgarten/Sleet/issues/251)
  * With no settings, or only settings that the feed already has, it prints that the feed is already initialized and succeeds
  * With other settings it fails without changing the feed, and prints the `sleet recreate --set` command that changes them, with the `-c` and `-s` options passed to `init`
* `sleet destroy` and `sleet recreate` keep other feeds in sub folders of the feed. Before, they deleted them, for example the feeds in sub folders of a container or bucket that has a feed at its root [Issue](https://github.com/emgarten/Sleet/issues/256)
  * A sub folder is another feed when it has both `index.json` and `sleet.settings.json`. Sleet logs a warning for each one it skips
* A `badgesenabled` feed setting value other than `true` or `false` now leaves badges off instead of turning them on
* Removed net8.0 and net9.0 support because .NET 8 and 9 are out of support. Sleet and SleetLib now need .NET 10 or later
* Upgrade every Sleet client that uses a feed to 8.0. If some clients still use an older version:
  * `sleet recreate` with an older version removes the gallery. Run `sleet gallery update` to add it back
  * `sleet recreate` with an older version still leaves a local feed without its packages when the feed's `baseURI` is different from its `path` [Issue](https://github.com/emgarten/Sleet/issues/257)
  * On a feed that uses the symbol server, older versions report the feed as invalid after 8.0 removes a package that has symbols, and can't push that version's symbols package again. See [symbol server](doc/symbol-server.md#feeds-that-use-the-symbol-server)
* Updated NuGet.* packages to 8.0.0
* Removed the symbol server. Embed PDBs in your packages instead. See [symbol server](doc/symbol-server.md)
  * Removed `sleet init --with-symbols` and the `symbolsfeedenabled` feed setting
  * `sleet push` skips legacy `.symbols.nupkg` and `.snupkg` files with a warning. A regular package whose version ends in `.symbols`, such as `1.0.0-rc.symbols`, can still be pushed and recreated
  * Feeds that use the symbol server keep working and show a warning. Files under `symbols/` are no longer updated
  * `sleet recreate` removes the symbol server from a feed. If the feed has `.symbols.nupkg` files, back them up with `sleet download` and run `sleet recreate --force`
  * `sleet download` still downloads `.symbols.nupkg` files
  * Removed the symbols APIs from SleetLib. `InitCommand.RunAsync` no longer takes `enableSymbols`
  * SleetLib no longer depends on Microsoft.DiaSymReader.PortablePdb
* Updated System.Security.Cryptography.Pkcs to 11.0.0 to address advisories GHSA-2fmv-rv2c-59x7 and GHSA-846f-f764-76mx
* Fixed `sleet` failing to start when installed with `dotnet tool install --allow-roll-forward` [Issue](https://github.com/emgarten/Sleet/issues/247)
* Fixed `sleet delete --reason` not saving the reason in the catalog [Issue](https://github.com/emgarten/Sleet/issues/255)
* Fixed `sleet download --skip-existing` overwriting files in an incremental backup. `download` now fails instead of reporting an empty backup when `sleet.packageindex.json` is missing
* `sleet recreate` checks the feed before it changes anything
  * Stops if the feed has `.nupkg` files that aren't in `sleet.packageindex.json`, for example when that file is missing. On object storage, names that differ only by case are distinct files. Before, `recreate` could delete these packages without backing them up
  * Checks the ID and version inside each downloaded `.nupkg` before deleting the old feed. If the identity can't be read or doesn't match the index, `recreate` stops even with `--force`
  * With `--force`, recreates a feed whose `sleet.settings.json` or `sleet.packageindex.json` can't be read. Before, it failed on these files. The new feed uses the default settings if `sleet.settings.json` can't be read, and `recreate` deletes all packages if `sleet.packageindex.json` can't be read
* `sleet recreate` upgrades feeds made by Sleet versions older than 2.2.0. Before, it needed `--force` for these feeds, even though their error message said to run `sleet recreate` [Issue](https://github.com/emgarten/Sleet/issues/259)
* Fixed `sleet recreate` leaving a local feed without its packages when the feed's `baseURI` is different from its `path` [Issue](https://github.com/emgarten/Sleet/issues/257)
  * `sleet destroy` and `sleet recreate` no longer log `Failed to upload` retry warnings on Azure feeds that set `baseURI`
* `sleet recreate --nupkg-path` must now be a new or empty folder outside the feed, and `recreate` only deletes the folder if it created it. Before, a folder inside a local feed made `recreate` delete every package in the feed, and with a folder that had other files, `recreate` pushed the `.nupkg` files in it to the feed, then deleted the folder and everything in it
* Fixed `sleet recreate` failing, and `sleet destroy` deleting almost none of the feed's files, on Azure feeds that set the sub folder with `feedSubPath` instead of in `path`
* Fixed `sleet destroy` and `sleet recreate` failing on S3 feeds that have a file or folder at the root of the feed with a colon in its name, such as `backup-2026-01-01T00:00:00Z.json`
* Added a `provider` setting for `s3` feeds hosted on S3 compatible storage
  * `aws` (default), `r2` for Cloudflare R2, `gcs` for Google Cloud Storage, and `self-hosted` for S3 servers you run yourself, such as MinIO and RustFS
  * `sleet create-config --provider <name>` creates a config template for the service
  * Buckets that Sleet creates with `r2`, `gcs`, or `self-hosted` use the service's default location, instead of a region that the AWS SDK guesses from the bucket name or AWS settings
  * `r2` signs requests with the `auto` region when `region` isn't set, instead of the region from `AWS_REGION` or the AWS config file, which R2 rejects with `BadRequest`
  * Added a [Cloudflare R2 setup guide](doc/feed-type-cloudflare.md)
  * `gcs` uses the Cloud Storage XML API with an HMAC key, and doesn't need `serviceURL`, `region`, or `path` [Issue](https://github.com/emgarten/Sleet/issues/173)
  * Added a [Google Cloud Storage setup guide](doc/feed-type-gcs.md)
  * Keep `mutableCacheControl` as `no-store` on Cloud Storage. Cloud Storage caches public files, and a cached copy of a feed file makes a push remove packages
* Added `forcePathStyle` and `checksumMode` settings for S3 compatible storage
* `region` can now be used with `serviceURL` to set the signing region
* `path` is no longer required when using `serviceURL` [Issue](https://github.com/emgarten/Sleet/issues/253)
* Credentials from the default AWS credential chain can now be used with `serviceURL`
* Fixed `sleet init` failing when the S3 bucket doesn't exist
* Sleet no longer makes an S3 bucket public when it detects that something else created the bucket while Sleet was creating it, or when the bucket already contains files. Sleet logs a warning and leaves the bucket's access settings unchanged
  * If another AWS account owns the bucket name, Sleet fails with an error instead of trying to change the bucket's settings
* The public bucket policy that Sleet adds when it creates an S3 bucket now also lets anyone list the bucket, so Amazon S3 returns 404 instead of 403 for packages that aren't on the feed. The 403 made restore fail and Visual Studio ask for credentials [Issue](https://github.com/emgarten/Sleet/issues/250)
  * Existing buckets don't change. To fix one, see [fix 403 responses for missing packages](doc/feed-type-s3.md#fix-403-responses-for-missing-packages)
  * Use buckets that Sleet creates only for public feeds. To keep a bucket private, create it yourself before the first push. See [keep the bucket private with CloudFront](doc/feed-type-s3.md#keep-the-bucket-private-with-cloudfront)
* S3 feeds check that the bucket exists with `HeadBucket` instead of `GetBucketAcl`, which isn't supported by all S3 compatible services
* Creating a bucket on S3 compatible storage skips the Amazon S3 public access block and object ownership settings if the service does not support them
* S3 feeds retry creating or deleting a bucket when the service responds with `429 Too Many Requests`. Cloud Storage allows a project about one bucket create or delete every 2 seconds
* Fixed the file path shown in verbose S3 log messages
* Fixed two clients getting the Amazon S3 feed lock at the same time. Sleet creates `.feedlock` with a conditional write, so only one client gets it [Issue](https://github.com/emgarten/Sleet/issues/252)
  * If the service rejects conditional writes, Sleet writes the lock without one and logs a message. With `provider` set to `gcs`, Sleet doesn't use conditional writes, because Cloud Storage ignores them
  * Sleet writes `.feedlock` with `Cache-Control: no-store`, so services that cache public files, such as Cloud Storage, don't return an old lock
  * Sleet 7.x clients don't use conditional writes, so a 7.x client and an 8.0 client that start at the same time can still both get the lock
* Local and Amazon S3 feed locks now have a lock id, and a command only removes the lock it created. If the lock was removed or replaced while a command held it, Sleet warns and suggests running `sleet validate`
* Added `sleet unlock` to show and remove a stuck feed lock on local and Amazon S3 feeds. See [feed locking](doc/locking.md#remove-a-stuck-lock)
  * `--lock-id` only removes the lock if it has that id
  * `--older-than <minutes>` only removes the lock if it's older, for example to clean up after canceled CI jobs
  * Returns `0` when the feed doesn't exist yet, so CI jobs can run it before the first push
  * While it waits for a lock, Sleet shows how long ago the lock was taken, and the `sleet unlock` command that removes it
* Fixed Sleet showing the "Waiting to obtain feed lock" message on every attempt after it waited 5 minutes. It now shows the message every 5 minutes
* Creating an Azure container on a storage account that doesn't allow anonymous access now fails with an error that explains how to fix it, instead of `PublicAccessNotPermitted` [Issue](https://github.com/emgarten/Sleet/issues/264)
* Renamed `createconfig` to `create-config` so all commands use dashes
  * `createconfig` still works but is no longer shown in help
* `sleet create-config --azure` creates a template that signs in with Microsoft Entra ID, with a `path` instead of a placeholder `connectionString` [Issue](https://github.com/emgarten/Sleet/issues/266)
* `sleet create-config` no longer writes the unused `username` and `useremail` properties, and Sleet no longer reads them [Issue](https://github.com/emgarten/Sleet/issues/261)
* The feed that Sleet creates from `SLEET_FEED_` [environment variables](doc/environment-variables.md) is now named `environment_feed`. `--source` still accepts the old misspelled name `envirnoment_feed` [Issue](https://github.com/emgarten/Sleet/issues/263)
* Updated error messages that linked to the AWS SDK for .NET v2 credentials docs [Issue](https://github.com/emgarten/Sleet/issues/262), or told you to run `sleet.exe init` [Issue](https://github.com/emgarten/Sleet/issues/265)
* Renamed the `download` option `--output-path` to `--output`
  * `--output-path` still works but is no longer shown in help
* Fixed `sleet download` and `sleet recreate` writing packages outside of the output folder when the feed index has an invalid package id. Packages with an invalid id now fail to download
* Fixed `sleet push` accepting a package with an invalid id, such as one with `/` or `..`, which could replace another package or a feed file. These packages now fail to push
* Added `-o` as a short form of `create-config --output`
* Added `-?` as an alias for `--help`
* Fixed a relative `path` in a `.netconfig` file being resolved from the current folder instead of from the folder of the file that sets it [Issue](https://github.com/emgarten/Sleet/issues/258)
* Fixed Sleet failing with `Can not add property` when a source property is set more than once in `.netconfig` files, such as in a parent folder and in the current folder. Sleet uses the value from the first file in the [lookup order](doc/client-settings.md#where-sleet-looks-for-netconfig), and the first value in that file [Issue](https://github.com/emgarten/Sleet/issues/254)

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

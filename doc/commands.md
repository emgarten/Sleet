# Commands

This page lists every Sleet command and its options. Run `sleet --help` for the list of commands, and `sleet <command> --help` for the options of a single command.

## Common options

Every command except `create-config` works against a feed, and accepts these options.

| Option | Description |
| --- | --- |
| `-c`, `--config` | Path to a sleet.json or .netconfig file to read sources and settings from. Use `none` to skip loading files and configure the feed only with [environment variables](environment-variables.md). |
| `-s`, `--source` | Name of the source to use. Required when the settings contain more than one source. |
| `-p`, `--property` | A `key=value` pair. Used to fill in `$tokens$` in the settings, or in place of an environment variable. Can be repeated. |
| `-V`, `--verbosity` | Console output level: `quiet`, `minimal`, `normal`, `detailed`, or `diagnostic`. The default is `normal`. See [logging verbosity](#logging-verbosity). |
| `-?`, `-h`, `--help` | Show help for the command. |

When `--config` isn't set, Sleet searches for settings in this order: a sleet.json file in the current folder or any parent folder, then .netconfig files, then environment variables. For details see [how Sleet finds settings](client-settings.md#how-sleet-finds-settings).

To print the Sleet version, run `sleet --version`.

## Exit codes

| Code | Meaning |
| --- | --- |
| `0` | The command succeeded. |
| `1` | The command failed. The error is written to the console. Running `sleet` with no command, or with invalid options, also shows help and returns `1`. |

## Logging verbosity

`-V` or `--verbosity` controls how much output a command writes. Lower levels are useful for scripts that run Sleet many times.

| Level | Output |
| --- | --- |
| `quiet` | Warnings and errors only. |
| `minimal` | The main actions and the final result. |
| `normal` | The default output. |
| `detailed` | Additional messages. `--verbose` is a short alias for this level. |
| `diagnostic` | Full debug output. |

```bash
sleet push ./nupkgs --verbosity minimal
```

To get debug output from every command without changing the command line, set the environment variable `SLEET_DEBUG` to `1`. It overrides `--verbosity`. See [debug output](troubleshooting.md#debug-output).

## create-config

Creates a sleet.json template file that you then edit with your own feed details.

```text
sleet create-config [--azure | --s3 | --local] [--provider <name>] [--output <path>]
```

| Option | Description |
| --- | --- |
| `--azure` | Add a template source for an Azure Storage feed. |
| `--s3` | Add a template source for an Amazon S3 feed. |
| `--provider` | Add a template source for an S3 feed on the given service: `aws`, `r2` for Cloudflare R2, `gcs` for Google Cloud Storage, or `self-hosted` for S3 servers that you run yourself, such as MinIO and RustFS. The default is `aws`. Implies `--s3`, and can't be used with `--azure` or `--local`. See [S3-compatible storage](s3-compatible.md#provider-settings). |
| `--local` | Add a template source for a local folder feed. |
| `-o`, `--output` | Folder or file path to write. The default is sleet.json in the current folder. |
| `-V`, `--verbosity` | Console output level. |

The template contains one source. If you pass more than one type option, only one is used. If you pass none, the template has an empty `type` for you to fill in. The command fails if the output file already exists.

The Azure template uses `path`, so Sleet signs in with Microsoft Entra ID. See [Azure authentication](auth-azure.md).

```bash
sleet create-config --azure
```

## init

Initializes a new, empty feed.

```text
sleet init [options]
```

| Option | Description |
| --- | --- |
| `--with-catalog` | Enable the catalog, which records the history of every change to the feed. The same as `--set catalogenabled:true`. |
| `--set` | Set a [feed setting](feed-settings.md) on the new feed, in the form `{key}:{value}`. Can be repeated. |

The [common options](#common-options) are also supported.

You don't need to run `init` for most feeds, because `push` creates and initializes a new feed automatically. Use `init` when you want a new feed to start with different settings, such as the catalog on or the gallery off. Settings can also be changed later with [feed-settings](#feed-settings).

`--set` only accepts settings that Sleet knows, and checks every value before it changes the feed.

`init` creates the container, bucket, or folder if it doesn't exist.

`init` doesn't change a feed that already exists. If you pass no settings, or only settings that the feed already has, it prints that the feed is already initialized and succeeds, so scripts can run it every time. If you pass a setting that the feed doesn't have, it fails without changing the feed, and prints the [recreate](#recreate) command that changes the setting. To turn the gallery on or off, run [gallery update](#gallery-update) or [gallery remove](#gallery-remove) instead, which don't rebuild the feed. See [settings and init](feed-settings.md#settings-and-init).

```bash
sleet init --source feed --with-catalog
sleet init --source feed --set galleryenabled:false --set badgesenabled:true
```

## push

Adds packages to a feed.

```text
sleet push <path> [<path>...] [options]
```

| Option | Description |
| --- | --- |
| `<path>` | One or more `.nupkg` files or folders. Folders are searched recursively for `*.nupkg` files. |
| `-f`, `--force` | Replace packages that already exist on the feed. |
| `--skip-existing` | Skip packages that already exist on the feed. |

The [common options](#common-options) are also supported.

On the first push to a new feed, Sleet creates the container, bucket, or folder if needed and initializes the feed. Check what that means for [Azure](feed-type-azure.md) and [Amazon S3](feed-type-s3.md) before you push to a feed that should be private.

Pushing a version that is already on the feed fails with `Package already exists` unless you use `--skip-existing` or `--force`. If both are set, `--skip-existing` wins. Use `--skip-existing` in CI so a rerun of the same build doesn't fail.

Sleet doesn't expand wildcards such as `*.nupkg`. Pass a folder instead. Some shells expand wildcards before Sleet runs, which works, but a folder is portable across shells and operating systems.

Sleet skips legacy `.symbols.nupkg` and `.snupkg` files with a warning, because it no longer has a [symbol server](symbol-server.md). Embed PDBs in the main package instead. A regular package is not skipped when `.symbols` is part of its version, for example `MyPackage.1.0.0-rc.symbols.nupkg`.

If [retention](retention.md) is set up on the feed, push removes old versions of the package ids it pushed. It never removes the packages it just pushed.

Examples:

```bash
# Push a single package
sleet push ./nupkgs/MyPackage.1.0.0.nupkg

# Push every package under two folders to the source named "feed"
sleet push ./nupkgs ./more-nupkgs --source feed

# Rerun-safe push for CI
sleet push ./nupkgs --skip-existing --verbosity minimal
```

## delete

Removes a package version, or every version of a package id, from a feed.

```text
sleet delete --id <id> [--version <version>] [options]
```

| Option | Description |
| --- | --- |
| `-i`, `--id` | Package id to delete. Required. |
| `-v`, `--version` | Package version to delete. If you leave it out, all versions of the package are deleted. |
| `-f`, `--force` | Don't fail if the package isn't on the feed. |
| `-r`, `--reason` | Reason for deleting the package. Saved in the [catalog](feed-settings.md#catalogenabled) when the catalog is on. |

The [common options](#common-options) are also supported.

> [!WARNING]
> In this command lowercase `-v` means `--version`. Use uppercase `-V` for verbosity.

Deleted packages are removed from the feed. Consumers that depend on a deleted version can no longer restore it, unless NuGet already cached it on their machine. Sleet doesn't support unlisting, see [limitations](limitations.md#unlisting).

```bash
# Delete one version
sleet delete --id MyPackage --version 1.0.1-beta

# Delete all versions
sleet delete --id MyPackage
```

## stats

Shows the number of packages on a feed.

```text
sleet stats [options]
```

Only the [common options](#common-options) are supported. Like the other feed commands, `stats` locks the feed while it runs, so it needs write access. See [feed locking](locking.md).

## validate

Checks that every package listed in the feed index is present in all feed resources, such as the registration and flat container files. Run it when a package is missing, or when a package shows up that shouldn't.

```text
sleet validate [options]
```

Only the [common options](#common-options) are supported. If `validate` reports problems, [recreate](#recreate) rebuilds the feed from its packages.

## download

Downloads every package on a feed to a local folder, including `.symbols.nupkg` files on feeds that used the removed [symbol server](symbol-server.md).

```text
sleet download --output <folder> [options]
```

| Option | Description |
| --- | --- |
| `-o`, `--output` | Folder to write the packages to. Required. |
| `--skip-existing` | Skip packages that already exist in the output folder. |
| `--no-lock` | Don't lock the feed, and don't check that this Sleet version is compatible with the feed. |
| `--ignore-errors` | Continue when a package fails to download. |

The [common options](#common-options) are also supported.

Packages are written to `<folder>/<id>/<file>`, with the id in lowercase. Use `download` for [backups and migrations](backup-migration.md).

```bash
sleet download --output ./backup --skip-existing
```

## destroy

Deletes all files from a feed. This can't be undone.

```text
sleet destroy [options]
```

Only the [common options](#common-options) are supported.

> [!WARNING]
> `destroy` deletes every file under the feed root, not only the files Sleet created. If the feed doesn't use `feedSubPath`, that is every file in the Azure container or S3 bucket. For a local feed it also deletes every subfolder. Run [download](#download) first if you might need the packages.

`destroy` keeps other feeds in sub folders of the feed, such as feeds that use a sub path in the same container or bucket. A sub folder is another feed when it has both an `index.json` and a `sleet.settings.json` file. For each one, `destroy` logs `Skipping {folder}, it contains another feed.` A damaged feed that is missing one of these files is deleted.

## recreate

Rebuilds a feed from its own packages. Sleet downloads all packages, deletes the feed, and pushes the packages again. Use it to fix a broken feed, to upgrade a feed created by an old Sleet version, to [remove the symbol server](symbol-server.md#remove-the-symbol-server-from-a-feed), or to apply feed settings to packages that are already on the feed.

```text
sleet recreate [options]
```

| Option | Description |
| --- | --- |
| `--nupkg-path` | Folder to keep the downloaded packages in during the rebuild. By default a temporary folder is used. It must be a new or empty folder outside the feed, because every package in it is pushed to the new feed. When the command succeeds the downloaded packages are deleted, and so is the folder if `recreate` created it. They're kept as a backup if the command fails after the packages are downloaded. See [recreate safety](backup-migration.md#recreate-safety). |
| `-f`, `--force` | Continue past errors while recreating the feed, and skip the check that the feed was created by a compatible version of Sleet. Required to remove `.symbols.nupkg` files left by the [symbol server](symbol-server.md#remove-the-symbol-server-from-a-feed), and to recreate a feed that has other packages `recreate` can't back up, or feed files it can't read. `recreate` deletes those packages and replaces those files. See [recreate safety](backup-migration.md#recreate-safety). |
| `--set` | Change a [feed setting](feed-settings.md) on the recreated feed, in the form `{key}:{value}`. Can be repeated. The packages already on the feed are pushed with the new settings. |

The [common options](#common-options) are also supported.

`recreate` has the same scope as [destroy](#destroy). Use `--nupkg-path` for large feeds so you know where the backup is if the command fails.

`--set` checks every value the same way as [init](#init), before `recreate` downloads or deletes anything. It can't remove a setting. Remove it with [feed-settings](#feed-settings) `--unset` first.

```bash
sleet recreate --source feed --nupkg-path ./backup
sleet recreate --source feed --set galleryenabled:false --set catalogenabled:true
```

## unlock

Shows the [feed lock](locking.md) and removes it. Use it when a command stopped before it removed the lock, for example because the CI job was canceled, and the other commands now wait for the lock. Only remove the lock when no Sleet command is running against the feed.

```text
sleet unlock [--lock-id <id>] [--older-than <minutes>] [options]
```

| Option | Description |
| --- | --- |
| `--lock-id` | Only remove the lock if it has this id. Sleet shows the id when it waits for the lock. Locks taken by Sleet 7.x and earlier don't have an id. |
| `--older-than` | Only remove the lock if it was taken more than this many minutes ago. |

The [common options](#common-options) are also supported. With both options, `unlock` only removes the lock if it matches both. `unlock` doesn't take the feed lock itself. It returns `0` whether or not it removed the lock, and when the feed doesn't exist yet, so CI jobs can run it before the first push.

Azure feeds don't have a lock to remove, because their lock expires a minute after the client that holds it stops. On Azure, `unlock` only prints a message.

```bash
# Remove the lock that a waiting command reported
sleet unlock --lock-id 0f8fad5b-d9cb-469f-a165-70867728950e

# Remove the lock if it was taken more than 2 hours ago
sleet unlock --older-than 120
```

See [remove a stuck lock](locking.md#remove-a-stuck-lock).

## feed-settings

Reads or changes the settings stored in the feed's `sleet.settings.json` file. These settings apply to everyone who pushes to the feed. See [feed settings](feed-settings.md) for the list of keys.

```text
sleet feed-settings [--get <key>] [--get-all] [--set <key>:<value>] [--unset <key>] [--unset-all] [options]
```

| Option | Description |
| --- | --- |
| `--get` | Show a setting. Can be repeated. |
| `--get-all` | Show all settings. |
| `--set` | Add or change a setting, in the form `key:value`. The key must be one of the [feed settings](feed-settings.md#settings). Can be repeated. |
| `--unset` | Remove a setting. Takes any key, including one that Sleet doesn't use. Can be repeated. |
| `--unset-all` | Remove all settings. |

The [common options](#common-options) are also supported. You can't combine a get option with a set or unset option in the same command.

```bash
# Show all settings
sleet feed-settings --get-all

# Turn on badges
sleet feed-settings --set badgesenabled:true
```

If a `--set` key or value is wrong, the command stops without changing the feed. When a change only takes effect after `recreate`, such as turning on the catalog, the command ends with `Run 'recreate' to rebuild the feed with the new settings:` and the keys that need it. [Feed settings](feed-settings.md#settings) says when each setting takes effect. To change those settings and rebuild in one step, use [recreate](#recreate) `--set` instead. When a change turns the gallery on or off, the command ends with the [gallery update](#gallery-update) or [gallery remove](#gallery-remove) command that applies it.

## retention settings

Stores package retention limits in the feed. After this, every push removes old versions of the package ids it pushed. See [package retention](retention.md).

```text
sleet retention settings --stable <count> --prerelease <count> [--release-labels <count>] [options]
sleet retention settings --disable [options]
```

| Option | Description |
| --- | --- |
| `--stable` | Number of stable versions to keep per package id. Required unless `--disable` is set. |
| `--prerelease` | Number of prerelease versions to keep per package id. Required unless `--disable` is set. |
| `--release-labels` | Group prerelease versions by their first *n* release labels, and keep the `--prerelease` count in each group. Optional. |
| `--disable` | Turn off retention. Can't be combined with `--stable` or `--prerelease`. |

The [common options](#common-options) are also supported.

```bash
sleet retention settings --stable 5 --prerelease 2
```

## retention prune

Removes old package versions from the feed once.

```text
sleet retention prune [--stable <count>] [--prerelease <count>] [options]
```

| Option | Description |
| --- | --- |
| `--stable` | Number of stable versions to keep per package id. Defaults to the feed's retention settings. |
| `--prerelease` | Number of prerelease versions to keep per package id. Defaults to the feed's retention settings. |
| `--release-labels` | Group prerelease versions by their first *n* release labels. Optional. |
| `--package` | Only prune this package id. Can be repeated. |
| `--dry-run` | List the versions that would be deleted, without deleting them. |

The [common options](#common-options) are also supported. Both a stable and a prerelease limit greater than 0 are required, either from the options or from the feed settings.

```bash
# See what would be deleted
sleet retention prune --stable 5 --prerelease 2 --dry-run

# Prune two packages
sleet retention prune --package PackageA --package PackageB --stable 2 --prerelease 1
```

## gallery update

Writes the [package gallery](gallery.md) from the version of Sleet that you're running to the feed's `index.html`, and turns on the `galleryenabled` [feed setting](feed-settings.md#galleryenabled). Use it to update the gallery to a newer version of Sleet, or to add the gallery to an existing feed, without running [recreate](#recreate).

```text
sleet gallery update [options]
```

Only the [common options](#common-options) are supported.

`gallery update` replaces `index.html` even if it's a [custom page](gallery.md#use-a-custom-page). It also adds the resource that links packages to the gallery to `index.json` if it's missing. It doesn't change the packages on the feed, and it doesn't create a feed that doesn't exist.

```bash
sleet gallery update --source feed
```

## gallery remove

Deletes the [package gallery](gallery.md), `index.html`, from the feed, and turns off the `galleryenabled` [feed setting](feed-settings.md#galleryenabled), without running [recreate](#recreate).

```text
sleet gallery remove [options]
```

Only the [common options](#common-options) are supported.

`gallery remove` deletes `index.html` even if it's a [custom page](gallery.md#use-a-custom-page), and removes the resource that links packages to the gallery from `index.json`. Later pushes and `recreate` don't add the gallery back. If the feed has no gallery and `galleryenabled` is already `false`, it makes no changes and succeeds.

```bash
sleet gallery remove --source feed
```

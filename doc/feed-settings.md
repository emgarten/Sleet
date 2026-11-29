# Feed settings

Feed settings are stored in the feed, in a file named `sleet.settings.json`. They turn feed features on and off for everyone who writes to the feed. They're separate from the [configuration](client-settings.md) in `sleet.json`, which only says where the feed is and how to sign in.

## Manage settings

Use the [feed-settings](commands.md#feed-settings) command:

```bash
# Show all settings
sleet feed-settings --get-all

# Change a setting
sleet feed-settings --set badgesenabled:true

# Remove a setting, which restores its default
sleet feed-settings --unset badgesenabled
```

Keys aren't case-sensitive. `--set` only accepts the keys in the [settings](#settings) table, and checks each value. If a key or value is wrong, `feed-settings` stops without changing the feed. Older versions of Sleet saved any key, so `--get-all` can show a key that has no effect, such as a misspelled one. Remove it with `--unset`, which accepts any key.

Only some settings need `recreate`. The table below says when each one takes effect. When a change needs `recreate`, `feed-settings` ends with `Run 'recreate' to rebuild the feed with the new settings:` and the keys that need it. When a change turns the [gallery](#galleryenabled) on or off, it ends with the `sleet gallery` command that applies it, such as `Run 'sleet gallery remove' to remove the gallery from the feed.`

### Set settings with init and recreate

[init](commands.md#init) and [recreate](commands.md#recreate) also take settings, with `--set {key}:{value}`. Repeat `--set` for each setting:

- To give a new feed different settings from the start, pass them to `init` before the first push.
- To change a setting that needs `recreate` on an existing feed, pass it to `recreate`, which changes the setting and rebuilds the feed in one step.

```bash
# Create a feed with the catalog on and the package gallery off
sleet init --with-catalog --set galleryenabled:false

# Turn on badges, and add badges for the packages already on the feed
sleet recreate --set badgesenabled:true
```

Like `feed-settings`, `init` and `recreate` only accept the keys in the [settings](#settings) table, and check each value. If a key or value is wrong, they stop without changing the feed. `--set` can't remove a setting. Use `feed-settings --unset` for that.

## Settings

| Key | Default | When it takes effect |
| --- | --- | --- |
| [`catalogenabled`](#catalogenabled) | `false` | After `recreate`. |
| [`catalogpagesize`](#catalogpagesize) | `1024` | On the next push. |
| [`badgesenabled`](#badgesenabled) | `false` | On the next push. Run `recreate` to add badges for packages already on the feed. |
| [`galleryenabled`](#galleryenabled) | `true` | After `gallery update`, `gallery remove`, or `recreate`. |
| [`externalsearch`](#externalsearch) | Not set | Right away. |
| [`retentionmaxstableversions`](#retention-settings) | Not set | On the next push. |
| [`retentionmaxprereleaseversions`](#retention-settings) | Not set | On the next push. |
| [`retentiongroupbyfirstprereleaselabelcount`](#retention-settings) | Not set | On the next push. |

## catalogenabled

When `true`, Sleet keeps a catalog: a log of every package added to or removed from the feed, in the [NuGet catalog format](https://learn.microsoft.com/en-us/nuget/api/catalog-resource). Tools that copy or mirror feeds can read it. NuGet doesn't need it to restore packages, and it adds files to every push.

To turn it on for a new feed, run `sleet init --with-catalog` before the first push. For an existing feed, run `sleet recreate --set catalogenabled:true`. `recreate` adds the catalog to `index.json`, and adds the packages already on the feed to it. See [enable the catalog on an existing feed](backup-migration.md#enable-the-catalog-on-an-existing-feed).

## catalogpagesize

The number of entries in each catalog page. Sleet starts a new page when the latest one is full. Only used when the catalog is on.

## badgesenabled

When `true`, `push` and `delete` update the [version badge](badges.md) files under `badges/`. Badges are off on new feeds. To turn them on and create badges for the packages that are already on the feed, run `sleet recreate --set badgesenabled:true`.

## galleryenabled

When `true`, the feed has a [package gallery](gallery.md), a web page for browsing its packages. Sleet writes it to `index.html` at the root of the feed, and adds a resource to `index.json` that links packages to their page in the gallery. Feeds that don't have this setting, such as feeds created by older versions of Sleet, are treated as `true`.

Sleet applies the setting when it creates the feed, with `init`, the first push to a new feed, or `recreate`. Pushing to an existing feed never adds or removes the gallery. To change it on an existing feed, run [gallery remove](commands.md#gallery-remove) or [gallery update](commands.md#gallery-update), which remove or add the gallery right away and change this setting to match. To create a new feed without the gallery, run `sleet init --set galleryenabled:false` before the first push. See [enable or disable the gallery](gallery.md#enable-or-disable-the-gallery).

## externalsearch

The URL of an [external search](external-search.md) service. When you set it, Sleet points the search resource in `index.json` to that URL right away. Unset it to go back to the built-in static search:

```bash
sleet feed-settings --set externalsearch:https://search.example.com/query
sleet feed-settings --unset externalsearch
```

`recreate` keeps the external search URL. To create a new feed with external search, run `sleet init --set externalsearch:<url>`.

## Retention settings

These keys control [package retention](retention.md), which deletes old versions on each push:

| Key | Description |
| --- | --- |
| `retentionmaxstableversions` | The number of stable versions to keep for each package id. |
| `retentionmaxprereleaseversions` | The number of prerelease versions to keep for each package id. |
| `retentiongroupbyfirstprereleaselabelcount` | Groups prerelease versions by their first *n* release labels, and keeps `retentionmaxprereleaseversions` in each group. |

Retention only runs when both limits are set and greater than 0. Use the [retention settings](commands.md#retention-settings) command to change them, since it sets all three keys at once:

```bash
sleet retention settings --stable 5 --prerelease 2
```

## Removed settings

`symbolsfeedenabled` turned on the [symbol server](symbol-server.md), which Sleet 8.0 removed. Sleet ignores it, and `recreate` removes it from the feed.

## Settings and init

`init` writes `sleet.settings.json` when it creates a feed, with the values passed to `--set` applied. It doesn't change a feed that already exists:

- If you pass no settings, or only settings that the feed already has, `init` prints that the feed is already initialized and succeeds. Leaving out `--with-catalog` doesn't turn off the catalog.
- If you pass a setting that the feed doesn't have, or has with a different value, `init` fails without changing the feed. The error shows the `recreate` command that changes the settings.

To change settings on an existing feed, use `feed-settings` or `recreate --set`. The [settings](#settings) table shows which settings need `recreate`. To turn the gallery on or off, run [gallery update](commands.md#gallery-update) or [gallery remove](commands.md#gallery-remove) instead, which don't rebuild the feed.

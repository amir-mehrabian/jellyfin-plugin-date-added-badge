# Date Added Badge for Jellyfin

Shows the date an item was added to your library on its poster, for example `11/28/26`, how long it is, for example `2h 5m`, and how big the file is, for example `20.4 GiB`.

The badge is drawn by the server as the poster is sent, so it appears in clients that use server images, including the web client and the Android TV app, without changing those clients. Your poster files are never modified.

## Install

1. In Jellyfin, open **Dashboard > Plugins > Repositories** (or **Manage Repositories**) and add:

   `https://raw.githubusercontent.com/amir-mehrabian/jellyfin-plugin-date-added-badge/main/manifest.json`
2. Install **Date Added Badge** from the catalog.
3. Restart Jellyfin.

Requires Jellyfin 12.3. Built and tested against 12.3.0.

## Settings

| Setting | Default |
|---|---|
| Show badges | On. Turn off to serve every poster without a badge, no restart needed |
| Show duration | On. Adds a line such as `2h 5m` to movies, episodes and other videos |
| Show file size | On. Adds a line such as `20.4 GiB` to movies, episodes and other videos |
| Show on | Movies, shows, seasons (episodes and other videos are optional) |
| Date format | `11/28/26` (also `28/11/26` and `2026-11-28`) |
| Style | White with a black outline (also white on a dark box) |
| Placement | Smart: near the corner, moved away from text-like detail (also fixed) |
| Corner | Bottom left |
| Size | Medium |

## Good to know

- The date is Jellyfin's own **Date added**, shown in the server's time zone (in Docker, set `TZ`). Whether that is the file date or the scan date depends on your library settings.
- A show's date is the show's own date added, not its newest episode's. With file dates enabled, Jellyfin may move it when the folder changes.
- Items with a placeholder date (before 1971) get no date, only the duration and size if there are any.
- The duration is that of the item's main file. Shows and seasons have none.
- The size is also that of the main file, as Jellyfin stored it at its last scan, so a replaced file shows its old size until then. It is in units of 1024, like Radarr and Sonarr. Files under 1 MiB, such as `.strm` links, get none.
- The image tag changes with the badge, so clients fetch the new poster when the date or settings change. A screen that is already open may need a refresh.
- Badged copies are stored in Jellyfin's cache folder, which Jellyfin cleans up itself.
- Smart placement looks for busy detail. It does not read text or recognise faces, so it can occasionally miss or move for no reason.
- To hide the badges, turn off **Show badges**. To remove them for good, uninstall the plugin and restart.
- Images Jellyfin serves as GIF, AVIF or another format than JPEG, PNG or WebP, animated images, images over 20 megapixels, and unprocessed images with EXIF rotation get no badge.
- Clients that request images without an image tag may keep an old poster after you turn badges off or switch settings back.
- Views that crop the poster to a banner, or that use thumb images, may not show the badge.

## How it works

The plugin wraps Jellyfin's `IImageProcessor` service. It passes every call to the original, then draws on primary images and extends their cache tag. If drawing fails, the original image is served.

## Build

```
dotnet test Jellyfin.Plugin.DateAddedBadge.Tests
dotnet build Jellyfin.Plugin.DateAddedBadge -c Release
```

Pushing a tag such as `v1.0.0.0` builds the release and adds it to `manifest.json`.

## License

The source is [0BSD](LICENSE): use it for anything, with no conditions, not even attribution. Jellyfin's own libraries, which the plugin links to and does not include, are GPL-3.0; distributing a combined work may bring their terms with it.

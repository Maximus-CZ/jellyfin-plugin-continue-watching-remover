# Continue Watching Remover for Jellyfin

Adds an **✕** to the cards in the home screen's **Continue Watching** row. Clicking it removes the item from the row without playing it and seeking to the start or end.

- The resume position is reset to 0 for the current user, on every version of the item.
- The **watched / unwatched** status is not changed, and neither are the play count, favourite or last-played date.
- The ✕ appears when you hover over a card. On touch screens it is always visible.
- Only the Continue Watching row gets the ✕; Next Up and the other rows are left alone.

## Install

1. In Jellyfin go to **Dashboard → Plugins → Repositories** (gear icon) and add:

   ```
   https://raw.githubusercontent.com/Maximus-CZ/jellyfin-plugin-continue-watching-remover/main/manifest.json
   ```

2. Open **Plugins → Available**, install **Continue Watching Remover** and restart Jellyfin.
3. Reload the web client (Ctrl+F5).

## Compatibility

Jellyfin **12.1** or newer, with the official web client (browser and the desktop/mobile apps that use the web UI). Native apps such as Android TV, Swiftfin or Infuse do not show the ✕. Items removed anywhere disappear from Continue Watching in every client, though.

## How it works

- **Server:** the plugin adds `POST /ContinueWatchingRemover/Items/{itemId}/Forget`. It needs a logged-in user and only changes that user's data. It sets `PlaybackPositionTicks` to 0 through Jellyfin's user data manager. It also clears positions left in user data rows under older metadata keys, because those rows would otherwise keep the item in Continue Watching.
- **Web client:** the plugin adds one `<script>` tag to `index.html` as the page is served. The file on disk is not modified. The script works out which home section is Continue Watching from the user's home screen settings, then adds the ✕ to its cards.

## Build

Requires the .NET 10 SDK.

```powershell
./build.ps1
```

This writes `artifacts/continue-watching-remover_<version>.zip` and prints its MD5 checksum for `manifest.json`.

## License

GPL-3.0, as required for plugins that link against Jellyfin's libraries.

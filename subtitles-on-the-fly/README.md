# Subtitles On The Fly

A Jellyfin 12 plugin that adds a **Find subtitles** button to the web player. Search, download
and sync subtitles without leaving the video.

- Uses the subtitle providers already set up in Jellyfin (Open Subtitles, SubBuzz, ...).
- Results are sorted by how well they match the video's file name.
- The subtitle appears at once and is saved on the server: next to the video, or in Jellyfin's
  metadata folder when the media is read-only. The next time you play the video, it is in
  Jellyfin's own subtitle menu.
- Sync correction applies to the current playback only. The saved file is not changed.

Works in the web client, and only for users allowed to manage subtitles. Native apps have their
own player and are not affected. The plugin relies on the web player's markup, so a Jellyfin update
can make the button disappear until the plugin is updated.

## Tests

    node --test tests/core.test.js
    cd tests/e2e && npm install && npm test    # needs the dev pod

See the [main README](../README.md) for development, installation and translations.

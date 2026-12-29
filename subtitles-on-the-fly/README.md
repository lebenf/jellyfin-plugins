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

## Translations

Strings live in `src/Web/i18n/<language>.json`. To add a language, copy `en.json`, translate the
values and rebuild. Regional files (`pt-BR.json`) are supported, missing keys fall back to English,
and plurals use the `.one`/`.few`/`.many`/`.other` suffixes. The tests check keys and placeholders.

## Development

Needs podman, ffmpeg, Node 18+ and Google Chrome (browser tests only).

    dev/dev.sh up        # http://127.0.0.1:8097, user dev, password dev
    dev/dev.sh reload    # rebuild and restart after a change
    node --test tests/core.test.js
    cd tests/e2e && npm install && npm test
    dev/dev.sh down      # or "clean" to delete the data too

The pod includes a fake subtitle provider (`dev/FakeSubtitles`), so no account or quota is needed.

## Install

Copy `dist/plugin/Jellyfin.Plugin.SubtitlesOnTheFly.dll` to
`<config>/plugins/SubtitlesOnTheFly/` and restart Jellyfin.

# Jellyfin plugins

Plugins for Jellyfin 12, each in its own folder with its own README.

| Plugin | What it does |
|---|---|
| [Subtitles On The Fly](subtitles-on-the-fly/) | Search, download and sync subtitles from inside the web player |
| [Version Grouper](version-grouper/) | Group the copies of a movie or episode under one title, wherever the files are |

## Development

Needs podman, ffmpeg, Node 18+ and Google Chrome (browser tests only).

    dev/dev.sh up        # disposable Jellyfin on http://127.0.0.1:8097, user dev, password dev
    dev/dev.sh reload    # rebuild and restart after a change
    dev/dev.sh test      # .NET unit tests
    dev/dev.sh down      # or "clean" to delete the data too

Both plugins run in the same pod, with test videos and a fake subtitle provider: no account,
quota or network is needed. Browser tests are in each plugin's `tests/e2e` (`npm install && npm test`).

## Install

Run `dev/dev.sh build`, copy the plugin's DLL from `dist/<plugin>/` to `<config>/plugins/<name>/`
and restart Jellyfin.

## Translations

Each plugin keeps its strings in `src/Web/i18n/<language>.json`. To add a language, copy `en.json`,
translate the values and rebuild. Regional files (`pt-BR.json`) are supported, missing keys fall back
to English, and plurals use the `.one`/`.few`/`.many`/`.other` suffixes. The tests check keys and
placeholders.

## License

Copyright (C) 2026 Lorenzo Benfenati

The plugins in this repository are free software, released under the
[GNU General Public License, version 3](LICENSE). They come with no warranty.

# Version Grouper

A Jellyfin 12 plugin that groups the copies of a movie or episode under one title, even when they
are in different folders or on different disks of the same library. Jellyfin alone only groups files
that sit in the same folder.

Open **Dashboard → Version Grouper**. The page shows:

- **Safe to merge**: same id, and nothing in the files contradicts it. Merge them all at once, or let
  the plugin do it after each library scan (off by default).
- **To review**: something does not add up. You choose which files to merge, or ignore the group.
- **Merged**: every merge made by the plugin, each with its own undo.
- **Ignored**: groups you rejected. They come back only if a new file joins them.

The plugin only changes links in Jellyfin's database. It never moves, renames, edits or deletes files.

## What counts as safe

Metadata alone is not trusted, because a wrong match gives two different videos the same id. A group
needs a review when:

- file names look like parts (CD1, CD2) or extras (trailer, featurette);
- the year in a file name is not the movie's year;
- an episode's file name has no season and episode number, or a different one;
- running times differ by more than 15%, or are unknown;
- IMDb ids differ, or several files already have other versions in their folder.

Movies are matched by TMDB id (or IMDb), episodes by series, season and episode number. Videos without
these are left alone. Two movies wrongly matched to the same id, with similar length and no year in the
file name, can still pass as safe: look at the list before turning on automatic merging.

## Tests

    ../dev/dev.sh test
    cd tests/e2e && npm install && npm test    # needs the dev pod

See the [main README](../README.md) for development, installation and translations.

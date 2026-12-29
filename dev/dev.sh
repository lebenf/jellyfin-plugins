#!/usr/bin/env bash
# Development pod: a disposable Jellyfin on http://127.0.0.1:8097 (user dev, password dev).
#   dev/dev.sh build   compile the plugins into dist/
#   dev/dev.sh test    run the .NET unit tests
#   dev/dev.sh up      build, create the pod, set up the server and the test libraries
#   dev/dev.sh reload  build and restart Jellyfin with the new plugins
#   dev/dev.sh logs | down | clean   (clean also deletes dev/.data)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
data="$root/dev/.data"
pod=jellyfin-plugins-dev
container=$pod-jellyfin
url=http://127.0.0.1:8097
auth='MediaBrowser Client="dev", Device="dev.sh", DeviceId="dev.sh", Version="1"'

dotnet() { # shell command
    podman run --rm --security-opt label=disable \
        -v "$root:/work" -v jellyfin-plugins-nuget:/root/.nuget -w /work \
        -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
        mcr.microsoft.com/dotnet/sdk:10.0 bash -c "$1"
}

build() {
    dotnet '
        dotnet build subtitles-on-the-fly/src -c Release -v quiet -o dist/subtitles-on-the-fly &&
        dotnet build version-grouper/src -c Release -v quiet -o dist/version-grouper &&
        dotnet build dev/FakeSubtitles -c Release -v quiet -o dist/fake'
    install -D -m 644 -t "$data/config/plugins/SubtitlesOnTheFly" "$root/dist/subtitles-on-the-fly/Jellyfin.Plugin.SubtitlesOnTheFly.dll"
    install -D -m 644 -t "$data/config/plugins/VersionGrouper" "$root/dist/version-grouper/Jellyfin.Plugin.VersionGrouper.dll"
    install -D -m 644 -t "$data/config/plugins/FakeSubtitles" "$root/dist/fake/FakeSubtitles.dll"
}

make_video() { # path codec...
    local file="$data/media/$1"; shift
    [ -f "$file" ] && return
    mkdir -p "$(dirname "$file")"
    ffmpeg -v error -f lavfi -i testsrc2=s=1280x720:r=24:d=120 -f lavfi -i sine=d=120 -shortest "$@" "$file"
}

make_copy() { # path height nfo-root tags
    local file="$data/media/$1" base="$data/media/${1%.*}"
    mkdir -p "$(dirname "$file")"
    [ -f "$file" ] || ffmpeg -v error -f lavfi -i "testsrc2=s=$(($2 * 16 / 9 / 2 * 2))x$2:r=10:d=20" \
        -c:v libx264 -preset ultrafast -pix_fmt yuv420p "$file"
    echo "<$3>$4</$3>" > "$base.nfo"
}

# Copies of the same titles on two disks. Ids come from .nfo files: nothing is looked up online.
make_copies() {
    local fargo='<title>Fargo</title><year>1996</year><uniqueid type="tmdb">275</uniqueid>'
    local serpico='<title>Serpico</title><year>1973</year><uniqueid type="tmdb">9040</uniqueid>'
    local pilot='<title>Pilot</title><season>1</season><episode>1</episode>'
    make_copy "disk1/Films/Fargo - ENG.mkv" 360 movie "$fargo"
    make_copy "disk2/Films/Fargo (1996)/Fargo.1996.720p.mkv" 720 movie "$fargo"
    make_copy "disk1/Films/Serpico [ENG]/Serpico [CD1][ENG].mkv" 360 movie "$serpico"
    make_copy "disk1/Films/Serpico [ENG]/Serpico [CD2][ENG].mkv" 360 movie "$serpico"
    make_copy "disk1/Shows/Jericho/Season 1/Jericho - 1x01 - Pilot.mkv" 360 episodedetails "$pilot"
    make_copy "disk2/Shows/Jericho/Season 1/Jericho.S01E01.720p.mkv" 720 episodedetails "$pilot"
    local disk
    for disk in disk1 disk2; do
        echo '<tvshow><title>Jericho</title><uniqueid type="tvdb">79330</uniqueid></tvshow>' \
            > "$data/media/$disk/Shows/Jericho/tvshow.nfo"
    done
}

make_media() {
    make_video "Movies/Test Movie (2020)/Test.Movie.2020.720p.BluRay.x264.YIFY.mp4" \
        -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac &
    # Old-style file: the browser cannot play it, so the server transcodes it.
    make_video "Movies/Old Movie (1999)/Old.Movie.1999.DVDRip.XviD.avi" \
        -c:v mpeg4 -q:v 6 -c:a libmp3lame &
    wait
    printf '1\n00:00:00,000 --> 00:02:00,000\nNATIVE SUBTITLE\n' \
        > "$data/media/Movies/Old Movie (1999)/Old.Movie.1999.DVDRip.XviD.eng.srt"
}

wait_ready() {
    for _ in $(seq 60); do
        [ "$(curl -s -m 2 "$url/health" || true)" = Healthy ] && return
        sleep 1
    done
    echo "Jellyfin did not start, see: dev/dev.sh logs" >&2
    exit 1
}

post() { # path json [token]
    curl -sS --fail-with-body -X POST "$url/$1" -H 'Content-Type: application/json' \
        -H "Authorization: $auth${3:+, Token=\"$3\"}" -d "$2"
}

setup() {
    if ! curl -s "$url/System/Info/Public" | grep -q '"StartupWizardCompleted":true'; then
        post Startup/Configuration '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}'
        curl -sS -o /dev/null -H "Authorization: $auth" "$url/Startup/User"
        post Startup/User '{"Name":"dev","Password":"dev"}'
        post Startup/Complete '{}'
    fi
    token=$(post Users/AuthenticateByName '{"Username":"dev","Pw":"dev"}' | sed 's/.*"AccessToken":"\([^"]*\)".*/\1/')
    add_library Movies movies Movie /media/Movies
    add_library Copies movies Movie /media/disk1/Films /media/disk2/Films
    add_library Shows tvshows Series /media/disk1/Shows /media/disk2/Shows
    post Library/Refresh '{}' "$token"
}

add_library() { # name collection-type item-type path...
    local name=$1 collection=$2 type=$3 paths
    curl -sS -H "Authorization: $auth, Token=\"$token\"" "$url/Library/VirtualFolders" | grep -q "\"Name\":\"$name\"" && return
    paths=$(printf ',{"Path":"%s"}' "${@:4}")
    # Default subtitle setting: save next to the media, which is read-only here.
    post "Library/VirtualFolders?name=$name&collectionType=$collection&refreshLibrary=false" \
        "{\"LibraryOptions\":{\"PathInfos\":[${paths:1}],\"SaveSubtitlesWithMedia\":true,\"TypeOptions\":[{\"Type\":\"$type\",\"MetadataFetchers\":[],\"ImageFetchers\":[]}]}}" "$token"
}

case "${1:-}" in
    build) build ;;
    test) dotnet 'dotnet test version-grouper/tests/unit -v quiet' ;;
    up)
        build
        make_media
        make_copies
        mkdir -p "$data/cache"
        podman pod exists $pod || podman pod create --name $pod -p 127.0.0.1:8097:8096 >/dev/null
        podman container exists $container || podman create --pod $pod --name $container \
            --security-opt label=disable \
            -v "$data/config:/config" -v "$data/cache:/cache" -v "$data/media:/media:ro" \
            docker.io/jellyfin/jellyfin:12.4 >/dev/null
        podman pod start $pod >/dev/null
        wait_ready
        setup
        echo "Ready: $url (dev / dev)"
        ;;
    reload) build; podman restart -t 5 $container >/dev/null; wait_ready; echo "Reloaded: $url" ;;
    logs) podman logs "${@:2}" $container ;;
    down) podman pod rm -f $pod ;;
    clean) podman pod rm -f $pod 2>/dev/null || true; rm -rf "${data:?}" ;;
    *) sed -n '2,8p' "$0"; exit 1 ;;
esac

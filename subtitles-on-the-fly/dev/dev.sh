#!/usr/bin/env bash
# Development pod: a disposable Jellyfin on http://127.0.0.1:8097 (user dev, password dev).
#   dev/dev.sh build   compile the plugin into dist/
#   dev/dev.sh up      build, create the pod, set up the server and the test library
#   dev/dev.sh reload  build and restart Jellyfin with the new plugin
#   dev/dev.sh logs | down | clean   (clean also deletes dev/.data)
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
data="$root/dev/.data"
pod=jellyfin-plugins-dev
container=$pod-jellyfin
url=http://127.0.0.1:8097
auth='MediaBrowser Client="dev", Device="dev.sh", DeviceId="dev.sh", Version="1"'

build() {
    podman run --rm --security-opt label=disable \
        -v "$root:/work" -v jellyfin-plugins-nuget:/root/.nuget -w /work \
        -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 \
        mcr.microsoft.com/dotnet/sdk:10.0 bash -c '
            dotnet build src -c Release -v quiet -o dist/plugin &&
            dotnet build dev/FakeSubtitles -c Release -v quiet -o dist/fake'
    mkdir -p "$data"/config/plugins/{SubtitlesOnTheFly,FakeSubtitles}
    cp "$root/dist/plugin/Jellyfin.Plugin.SubtitlesOnTheFly.dll" "$data/config/plugins/SubtitlesOnTheFly/"
    cp "$root/dist/fake/FakeSubtitles.dll" "$data/config/plugins/FakeSubtitles/"
}

make_video() { # path codec...
    local file="$data/media/$1"; shift
    [ -f "$file" ] && return
    mkdir -p "$(dirname "$file")"
    ffmpeg -v error -f lavfi -i testsrc2=s=1280x720:r=24:d=120 -f lavfi -i sine=d=120 -shortest "$@" "$file"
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
    curl -s "$url/System/Info/Public" | grep -q '"StartupWizardCompleted":true' && return
    post Startup/Configuration '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}'
    curl -sS -o /dev/null -H "Authorization: $auth" "$url/Startup/User"
    post Startup/User '{"Name":"dev","Password":"dev"}'
    post Startup/Complete '{}'
    local token
    token=$(post Users/AuthenticateByName '{"Username":"dev","Pw":"dev"}' | sed 's/.*"AccessToken":"\([^"]*\)".*/\1/')
    # Same subtitle settings as a default library: save next to the media (which is read-only here).
    post 'Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=true' \
        '{"LibraryOptions":{"PathInfos":[{"Path":"/media/Movies"}],"SaveSubtitlesWithMedia":true,"TypeOptions":[{"Type":"Movie","MetadataFetchers":[],"ImageFetchers":[]}]}}' "$token"
}

case "${1:-}" in
    build) build ;;
    up)
        build
        make_media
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
    clean) podman pod rm -f $pod 2>/dev/null || true; rm -rf "$data" ;;
    *) sed -n '2,7p' "$0"; exit 1 ;;
esac

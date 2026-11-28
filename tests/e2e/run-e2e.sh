#!/usr/bin/env bash
# End-to-end test (IMPLEMENTATION_PLAN.md §10): builds the plugin, starts Jellyfin + a fake Ororo API,
# runs the setup wizard through the API, configures the plugin, syncs, and checks the results.
# Usage: tests/e2e/run-e2e.sh [--keep]   (needs docker, dotnet, curl, python3)
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
WORK="$HERE/.work"
JF_PORT="${JELLYFIN_PORT:-18096}"
FAKE_PORT="${FAKE_PORT:-18098}"
JF="http://127.0.0.1:$JF_PORT"
FAKE="http://127.0.0.1:$FAKE_PORT"
JELLYFIN_VERSION="${JELLYFIN_VERSION:-12.4}"
export JELLYFIN_PORT="$JF_PORT" FAKE_PORT JELLYFIN_VERSION
ORORO_USER="e2e@example.com"
ORORO_PASS="e2e-pass-DO-NOT-LOG"
ADMIN_PASS="e2e-admin-pass"
KEEP="${1:-}"
CLIENT_HDR='MediaBrowser Client="ororo-e2e", Device="e2e", DeviceId="ororo-e2e", Version="1.0"'
COMPOSE=(docker compose -f "$HERE/docker-compose.yml")

pass=0
fail=0
ok()   { echo "  PASS  $*"; pass=$((pass + 1)); }
bad()  { echo "  FAIL  $*"; fail=$((fail + 1)); }
info() { echo "  info  $*"; }
check() { if eval "$2"; then ok "$1"; else bad "$1"; fi; }
# Like has, but reads all of its input: has exits early and, with pipefail, the writer's broken pipe fails the check.
has() { grep "$@" >/dev/null; }

cleanup() {
  if [[ "$KEEP" != "--keep" ]]; then
    "${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true
  fi
}
trap cleanup EXIT

echo "== Build plugin"
"${COMPOSE[@]}" down -v --remove-orphans >/dev/null 2>&1 || true   # a kept container would hold stale bind mounts
rm -rf "$WORK"
mkdir -p "$WORK/media" "$WORK/cache" "$WORK/local/Owned Film (2002)" "$WORK/config/plugins/Ororo.tv_0.1.0.0"
dotnet publish "$ROOT/src/Jellyfin.Plugin.Ororo/Jellyfin.Plugin.Ororo.csproj" -c Release -o "$WORK/publish" --nologo -v quiet
cp "$WORK/publish/Jellyfin.Plugin.Ororo.dll" "$WORK/publish/Ororo.Client.dll" "$WORK/config/plugins/Ororo.tv_0.1.0.0/"
cat > "$WORK/config/plugins/Ororo.tv_0.1.0.0/meta.json" <<JSON
{"category":"General","changelog":"e2e","description":"e2e build","guid":"e60dfb0e-aca0-441c-a662-c202436bfd22",
 "name":"Ororo.tv (unofficial)","overview":"e2e","owner":"prathviraj080","targetAbi":"12.4.0.0",
 "timestamp":"2026-11-28T00:00:00.0000000Z","version":"0.1.0.0","status":"Active","autoUpdate":false,"imagePath":"","assemblies":[]}
JSON

echo "== Sample MP4 (H.264/AAC, 20 s) via jellyfin-ffmpeg"
docker run --rm --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg -v "$WORK/media:/out" "jellyfin/jellyfin:$JELLYFIN_VERSION" \
  -hide_banner -loglevel error -f lavfi -i "testsrc=duration=20:size=640x360:rate=24" -f lavfi -i "sine=frequency=440:duration=20" \
  -c:v libx264 -pix_fmt yuv420p -c:a aac -b:a 128k -movflags +faststart -shortest /out/sample.mp4
docker run --rm --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg -v "$WORK/media:/out" "jellyfin/jellyfin:$JELLYFIN_VERSION" \
  -hide_banner -loglevel error -f lavfi -i "testsrc=size=400x600:rate=1" -frames:v 1 /out/poster.jpg
docker run --rm --entrypoint /usr/lib/jellyfin-ffmpeg/ffmpeg -v "$WORK/media:/out" "jellyfin/jellyfin:$JELLYFIN_VERSION" \
  -hide_banner -loglevel error -f lavfi -i "smptebars=size=1920x1080:rate=1" -frames:v 1 /out/backdrop.jpg

# A "local" film the user already owns: same IMDb id as fake Ororo movie 2 (tt1000002), so it must be skipped.
cp "$WORK/media/sample.mp4" "$WORK/local/Owned Film (2002)/Owned Film (2002).mp4"
cat > "$WORK/local/Owned Film (2002)/Owned Film (2002).nfo" <<XML
<?xml version="1.0" encoding="utf-8"?>
<movie><title>Owned Film</title><year>2002</year><uniqueid type="imdb" default="true">tt1000002</uniqueid></movie>
XML

echo "== Start containers"
"${COMPOSE[@]}" up -d --build --quiet-pull >/dev/null
ready=0
for _ in $(seq 1 150); do
  if curl -fsS -m 5 "$JF/System/Info/Public" >/dev/null 2>&1 && curl -fsS -m 5 "$FAKE/health" >/dev/null 2>&1; then
    ready=$((ready + 1)); [[ "$ready" -ge 3 ]] && break
  else
    ready=0
  fi
  sleep 2
done
curl -fsS "$JF/System/Info/Public" >/dev/null || { echo "Jellyfin didn't start"; "${COMPOSE[@]}" logs jellyfin | tail -50; exit 1; }

echo "== Setup wizard"
curl -fsS -X POST "$JF/Startup/Configuration" -H 'Content-Type: application/json' \
  -d '{"UICulture":"en-US","MetadataCountryCode":"US","PreferredMetadataLanguage":"en"}' >/dev/null 2>&1 || true  # optional; 12.4 may reject the culture
curl -fsS "$JF/Startup/User" >/dev/null
curl -fsS -X POST "$JF/Startup/User" -H 'Content-Type: application/json' -d "{\"Name\":\"admin\",\"Password\":\"$ADMIN_PASS\"}" >/dev/null
curl -fsS -X POST "$JF/Startup/RemoteAccess" -H 'Content-Type: application/json' -d '{"EnableRemoteAccess":true}' >/dev/null || true
curl -fsS -X POST "$JF/Startup/Complete" >/dev/null
TOKEN="$(curl -fsS -X POST "$JF/Users/AuthenticateByName" -H 'Content-Type: application/json' -H "Authorization: $CLIENT_HDR" \
  -d "{\"Username\":\"admin\",\"Pw\":\"$ADMIN_PASS\"}" | python3 -c 'import sys,json;print(json.load(sys.stdin)["AccessToken"])')"
AUTH="Authorization: MediaBrowser Token=\"$TOKEN\""
api()  { curl -fsS -H "$AUTH" -H 'Content-Type: application/json' "$@"; }
json() { python3 -c "import sys,json;d=json.load(sys.stdin);print($1)"; }
USER_ID="$(api "$JF/Users/Me" | json 'd["Id"]')"
wait_sync() {
  local before="$1"
  for _ in $(seq 1 90); do
    local s; s="$(api "$JF/Ororo/Admin/Status")"
    local n; n="$(echo "$s" | json 'len(d["history"])')"
    local running; running="$(echo "$s" | json 'd["running"]')"
    if [[ "$n" -gt "$before" && "$running" == "False" ]]; then return 0; fi
    sleep 2
  done
  return 1
}
wait_items() {
  # wait_items <type> <count>
  for _ in $(seq 1 90); do
    local c; c="$(api "$JF/Items?Recursive=true&IncludeItemTypes=$1&Limit=0" | json 'd["TotalRecordCount"]')"
    if [[ "$c" -ge "$2" ]]; then echo "$c"; return 0; fi
    sleep 2
  done
  api "$JF/Items?Recursive=true&IncludeItemTypes=$1&Limit=0" | json 'd["TotalRecordCount"]'
  return 1
}


echo "== Checks"
check "plugin is loaded and active" \
  "api '$JF/Plugins' | json 'any(p[\"Id\"].replace(\"-\",\"\")==\"e60dfb0eaca0441ca662c202436bfd22\" and p[\"Status\"]==\"Active\" for p in d)' | has True"
check "settings page is served" "api '$JF/web/ConfigurationPage?name=Ororo' | has OroroConfigPage"
check "settings script is served" "api '$JF/web/ConfigurationPage?name=ororo.js' | has 'export default function'"
check "admin API refuses anonymous callers" "[[ \$(curl -s -o /dev/null -w '%{http_code}' '$JF/Ororo/Admin/Status') == 401 ]]"

api -X POST "$JF/Library/VirtualFolders?name=Local%20Movies&collectionType=movies&paths=%2Fmedia-local&refreshLibrary=true" -d '{"LibraryOptions":{}}' >/dev/null
owned_ready() {
  # Jellyfin's scan right after creating a library sometimes runs before the folder is registered and finds
  # nothing, so ask again every ~20 s.
  for i in $(seq 1 60); do
    if (( i % 10 == 1 )); then api -X POST "$JF/Library/Refresh" >/dev/null 2>&1 || true; fi
    api "$JF/Items?Recursive=true&IncludeItemTypes=Movie&Fields=ProviderIds" | json 'any(i.get("ProviderIds", {}).get("Imdb")=="tt1000002" for i in d["Items"])' | has True && return 0
    sleep 2
  done
  return 1
}
check "local library with an owned film is scanned (IMDb id read)" "owned_ready"
info "Auto base URL as detected from this request: $(api "$JF/Ororo/Admin/Status" | json 'd["autoBaseUrl"]')"
api "$JF/Ororo/Admin/Config" | python3 -c "
import sys, json
c = json.load(sys.stdin)
c.update(username='$ORORO_USER', password='$ORORO_PASS', baseUrlMode='Custom', customBaseUrl='http://localhost:8096')
print(json.dumps(c))" > "$WORK/config.json"
check "config saves" "api -X POST '$JF/Ororo/Admin/Config' --data @'$WORK/config.json' | json 'd[\"password\"]' | has -x '\*\*\*'"
check "config never echoes the password or secret" \
  "! api '$JF/Ororo/Admin/Config' | has -e '$ORORO_PASS' -e '\"signingSecret\":\"[A-Za-z0-9+/]'"
check "test login works" "api -X POST '$JF/Ororo/Admin/TestLogin' -d '{}' | json 'd[\"ok\"]' | has True"
check "wrong login is reported" \
  "api -X POST '$JF/Ororo/Admin/TestLogin' -d '{\"username\":\"$ORORO_USER\",\"password\":\"wrong\"}' | json 'd[\"status\"]' | has AuthFailed"
check "preview counts (one owned film skipped)" "api '$JF/Ororo/Admin/Preview' | json 'd[\"movies\"][\"selected\"]==11 and d[\"movies\"][\"owned\"]==1 and d[\"shows\"][\"selected\"]==3' | has True"
check "create libraries" "api -X POST '$JF/Ororo/Admin/CreateLibraries' | json 'len(d[\"created\"])' | has -x 2"

api -X POST "$JF/Ororo/Admin/SyncNow" >/dev/null
check "first sync completes" "wait_sync 0"
api "$JF/Ororo/Admin/Status" | json 'd["history"][0]' | sed 's/^/        /'
check "11 Ororo movies + 1 local movie in Jellyfin" "[[ \$(wait_items Movie 12) -eq 12 ]]"
check "the owned film was not synced from Ororo" "[[ ! -e \$(ls -d '$WORK'/config/data/ororo/Movies/'E2E Movie 2 '* 2>/dev/null || echo /nonexistent) ]]"
check "3 shows in Jellyfin" "[[ \$(wait_items Series 3) -eq 3 ]]"
check "9 episodes in Jellyfin" "[[ \$(wait_items Episode 9) -eq 9 ]]"

check "no subtitles downloaded during the scan" "[[ \$(find '$WORK/config' -name '*.vtt' -o -name '*.srt' | wc -l | tr -d ' ') -eq 0 ]]"
check "Ororo libraries: no scan-time subtitle downloads, no Jellyfin NFO saving" \
  "api '$JF/Library/VirtualFolders' | json 'all(not f[\"LibraryOptions\"].get(\"SubtitleDownloadLanguages\") and not f[\"LibraryOptions\"].get(\"MetadataSavers\") for f in d if f[\"Name\"].startswith(\"Ororo\"))' | has True"

MOVIE_ID="$(api "$JF/Items?Recursive=true&IncludeItemTypes=Movie&SearchTerm=E2E%20Movie%203&Fields=ProviderIds,Path" | json 'd["Items"][0]["Id"]')"
MOVIE="$(api "$JF/Users/$USER_ID/Items/$MOVIE_ID")"
check "NFO uniqueid becomes the Ororo provider id (P0.6)" "echo '$MOVIE' | json '{k.lower(): v for k, v in d[\"ProviderIds\"].items()}.get(\"ororo\")' | has -x 'movie-1003'"
check "IMDb id imported from NFO" "echo '$MOVIE' | json 'd[\"ProviderIds\"].get(\"Imdb\")' | has -x 'tt1000003'"
marked() {
  for _ in $(seq 1 30); do
    api "$JF/Users/$USER_ID/Items/$MOVIE_ID" | json '[s["Name"] for s in d.get("Studios", [])][:1]==["Ororo.tv"] and "Ororo.tv" in d.get("Tags", [])' | has True && return 0
    sleep 2
  done
  return 1
}
check "Ororo titles carry the Ororo.tv studio (first) and tag" "marked"

STRM="$(find "$WORK/config/data/ororo/Movies" -name '*.strm' | head -1)"
PLAY_URL="$(cat "$STRM")"
HOST_URL="${PLAY_URL/http:\/\/localhost:8096/$JF}"
UNSIGNED="${HOST_URL%%&sig=*}"
check "unsigned play URL is 403" "[[ \$(curl -s -o /dev/null -w '%{http_code}' '$UNSIGNED') == 403 ]]"
check "tampered play URL is 403" "[[ \$(curl -s -o /dev/null -w '%{http_code}' '${HOST_URL/movie\//episode/}') == 403 ]]"
check "signed play URL streams the MP4 through Jellyfin (proxy, default on http)" \
  "curl -s -o /dev/null -D - '$HOST_URL' | tr -d '\r' | has -iE '^content-type: video/mp4'"
check "proxy honours Range (206 + Content-Range)" \
  "curl -s -o /dev/null -D - -H 'Range: bytes=100-199' '$HOST_URL' | tr -d '\r' | has -E '^(HTTP/1.1 206|content-range: bytes 100-199/)'"
check "proxy HEAD works" "[[ \$(curl -s -o /dev/null -I -w '%{http_code}' '$HOST_URL') == 200 ]]"
check "proxy never redirects the player" "[[ \$(curl -s -o /dev/null -w '%{http_code}' '$HOST_URL') =~ ^20 ]]"
python3 - "$WORK/config.json" Redirect <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["delivery"] = sys.argv[2]; json.dump(c, open(p, "w"))
PY
api -X POST "$JF/Ororo/Admin/Config" --data @"$WORK/config.json" >/dev/null
check "redirect mode: 302 to the MP4" \
  "curl -s -o /dev/null -D - '$HOST_URL' | tr -d '\r' | has -iE '^location: http://fake-ororo:8080/media/movie/[0-9]+/video_1080p.mp4'"
python3 - "$WORK/config.json" Auto <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["delivery"] = sys.argv[2]; json.dump(c, open(p, "w"))
PY
api -X POST "$JF/Ororo/Admin/Config" --data @"$WORK/config.json" >/dev/null

PB="$(api -X POST "$JF/Items/$MOVIE_ID/PlaybackInfo?UserId=$USER_ID" -d '{}')"
info "PlaybackInfo: $(echo "$PB" | json '{k: d["MediaSources"][0].get(k) for k in ["Protocol","IsRemote","SupportsDirectPlay","SupportsDirectStream","SupportsTranscoding","Container","Path"]}' | sed -E 's/sig=[^&"'"'"']+/sig=***/')"
info "Streams after PlaybackInfo: $(echo "$PB" | json '[(s["Type"], s.get("Codec")) for s in d["MediaSources"][0].get("MediaStreams", [])]')"
RANGE_CODE="$(curl -s -o /dev/null -w '%{http_code}' -H 'Range: bytes=1000-1999' -H "$AUTH" "$JF/Videos/$MOVIE_ID/stream?static=true")"
info "Jellyfin pass-through /Videos/{id}/stream?static=true with Range → HTTP $RANGE_CODE"
check "Jellyfin streams the movie through the redirect" "[[ '$RANGE_CODE' == 200 || '$RANGE_CODE' == 206 ]]"

SUBS="$(api "$JF/Items/$MOVIE_ID/RemoteSearch/Subtitles/eng")"
check "subtitle search returns Ororo tracks" "echo '$SUBS' | json 'any(s[\"ProviderName\"]==\"Ororo.tv\" for s in d)' | has True"
SUB_ID="$(echo "$SUBS" | json '[s["Id"] for s in d if s["ProviderName"]=="Ororo.tv"][0]')"
check "subtitle download works" "api -X POST '$JF/Items/$MOVIE_ID/RemoteSearch/Subtitles/$SUB_ID' -o /dev/null -w '%{http_code}' | has -E '^20'"

api "$JF/Users/Me" | python3 -c "
import sys, json
c = json.load(sys.stdin)['Configuration']
c.update(SubtitleLanguagePreference='eng', SubtitleMode='Always')
print(json.dumps(c))" > "$WORK/userconfig.json"
api -X POST "$JF/Users/Configuration?userId=$USER_ID" --data @"$WORK/userconfig.json" >/dev/null
PREFETCH_ID="$(api "$JF/Items?Recursive=true&IncludeItemTypes=Movie&SearchTerm=E2E%20Movie%207" | json 'd["Items"][0]["Id"]')"
api "$JF/Users/$USER_ID/Items/$PREFETCH_ID" >/dev/null   # opening the detail page
prefetched() {
  for _ in $(seq 1 15); do
    api "$JF/Users/$USER_ID/Items/$PREFETCH_ID" | json 'any(s["Type"]=="Subtitle" and s.get("Language")=="eng" for s in d.get("MediaStreams", []))' | has True && return 0
    sleep 1
  done
  return 1
}
check "opening a detail page prefetches the subtitle (before any PlaybackInfo)" "prefetched"
for _ in 1 2 3; do api "$JF/Users/$USER_ID/Items/$PREFETCH_ID" >/dev/null; done; sleep 2
check "repeated detail-page loads fetch it only once" "[[ \$(find '$WORK/config/metadata' -name 'E2E Movie 7*.vtt' | wc -l | tr -d ' ') -eq 1 ]]"
AUTO_ID="$(api "$JF/Items?Recursive=true&IncludeItemTypes=Movie&SearchTerm=E2E%20Movie%205" | json 'd["Items"][0]["Id"]')"
check "subtitle is added at playback start (first PlaybackInfo)" \
  "api -X POST '$JF/Items/$AUTO_ID/PlaybackInfo?UserId=$USER_ID' -d '{}' | json 'any(s[\"Type\"]==\"Subtitle\" and s.get(\"Language\")==\"eng\" for s in d[\"MediaSources\"][0][\"MediaStreams\"])' | has True"
check "second play fetches nothing new" \
  "[[ \$(api -X POST '$JF/Items/$AUTO_ID/PlaybackInfo?UserId=$USER_ID' -d '{}' | json 'sum(1 for s in d[\"MediaSources\"][0][\"MediaStreams\"] if s[\"Type\"]==\"Subtitle\")') -eq 1 ]]"

python3 - "$WORK/config.json" <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["posterBadgeText"] = "ORORO"; json.dump(c, open(p, "w"))
PY
api -X POST "$JF/Ororo/Admin/Config" --data @"$WORK/config.json" >/dev/null
primary_path() { api "$JF/Items/$MOVIE_ID/Images" | json '[i.get("Path","") for i in d if i["ImageType"]=="Primary"][:1]'; }
badged() {
  for _ in $(seq 1 30); do primary_path | has "/badges/" && return 0; sleep 2; done
  info "primary image: $(primary_path)"; return 1
}
check "poster badge is applied to Ororo posters" "badged"
thumb_path() { api "$JF/Items/$MOVIE_ID/Images" | json '[i.get("Path","") for i in d if i["ImageType"]=="Thumb"][:1]'; }
thumbed() { for _ in $(seq 1 30); do thumb_path | has -- "-thumb.jpg" && return 0; sleep 2; done; info "thumb: $(thumb_path)"; return 1; }
check "a badged Thumb is made from the backdrop (landscape cards)" "thumbed"
check "the backdrop itself stays clean" "! api '$JF/Items/$MOVIE_ID/Images' | json '[i.get(\"Path\",\"\") for i in d if i[\"ImageType\"]==\"Backdrop\"]' | has /badges/"
check "clients get the badged poster from the image API" \
  "[[ \$(curl -s -o '$WORK/badged.jpg' -w '%{http_code} %{content_type}' '$JF/Items/$MOVIE_ID/Images/Primary?maxWidth=300&tag=badge-check') =~ ^200\ image/ ]]"
python3 - "$WORK/config.json" <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["posterBadgeText"] = ""; json.dump(c, open(p, "w"))
PY
api -X POST "$JF/Ororo/Admin/Config" --data @"$WORK/config.json" >/dev/null
unbadged() { for _ in $(seq 1 30); do primary_path | has -v "/badges/" && return 0; sleep 2; done; return 1; }
check "switching the badge off restores the original poster" "unbadged"
nothumb() { for _ in $(seq 1 30); do [[ $(curl -s -o /dev/null -w '%{http_code}' "$JF/Items/$MOVIE_ID/Images/Thumb") == 404 ]] && return 0; sleep 2; done; return 1; }
check "…and removes the Thumb it created" "nothumb"

check "favourites work on Ororo items" "api -X POST '$JF/UserFavoriteItems/$MOVIE_ID?userId=$USER_ID' | json 'd[\"IsFavorite\"]' | has True"

api -X POST "$JF/Ororo/Admin/SyncNow" >/dev/null
check "second sync completes" "wait_sync 1"
check "second sync writes 0 files" "api '$JF/Ororo/Admin/Status' | json 'd[\"history\"][0][\"filesWritten\"]' | has -x 0"

curl -fsS -X POST "$FAKE/control/shrink?percent=50" >/dev/null
python3 - "$WORK/config.json" <<'PY'
import json, sys
p = sys.argv[1]; c = json.load(open(p)); c["removalGraceDays"] = 0; json.dump(c, open(p, "w"))
PY
api -X POST "$JF/Ororo/Admin/Config" --data @"$WORK/config.json" >/dev/null
api -X POST "$JF/Ororo/Admin/SyncNow" >/dev/null
check "third sync completes" "wait_sync 2"
check "50% smaller catalogue is blocked by the guard" \
  "api '$JF/Ororo/Admin/Status' | json 'd[\"history\"][0][\"removed\"]==0 and \"shrank\" in (d[\"history\"][0][\"guardBlock\"] or \"\")' | has True"
check "files are still there" "[[ \$(find '$WORK/config/data/ororo/Movies' -name '*.strm' | wc -l | tr -d ' ') -eq 11 ]]"

"${COMPOSE[@]}" logs jellyfin > "$WORK/jellyfin-stdout.log" 2>&1
cat "$WORK/config/log/"*.log >> "$WORK/jellyfin-stdout.log" 2>/dev/null || true
check "logs contain no Ororo password" "! has '$ORORO_PASS' '$WORK/jellyfin-stdout.log'"
check "logs contain no Ororo stream token" "! has -e 'RkFLRS1UT0tFTi1ET05PVC1MT0c' -e 'wmsAuthSign=[A-Za-z0-9]' '$WORK/jellyfin-stdout.log'"
check "logs contain no Basic auth header" "! has 'ZTJlQGV4YW1wbGUuY29t' '$WORK/jellyfin-stdout.log'"
check "plugin logged its run summary" "has 'Ororo sync: +' '$WORK/jellyfin-stdout.log'"
if grep -E '\[(ERR|FTL)\]' "$WORK/jellyfin-stdout.log" | has -i ororo; then
  bad "no Ororo errors in the log"; grep -E '\[(ERR|FTL)\]' "$WORK/jellyfin-stdout.log" | grep -i ororo | head -10 | sed 's/^/        /'
else
  ok "no Ororo errors in the log"
fi

echo
echo "== $pass passed, $fail failed"
[[ "$fail" -eq 0 ]]

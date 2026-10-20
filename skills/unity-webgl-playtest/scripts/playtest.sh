#!/bin/bash
# unity-webgl-playtest: save as Tools/playtest_web.sh; set GAME and PORT (one distinct pair per game, e.g. 8780 and 8790).
# webgl-playtest (user's option C, 2026-10-08): serve ONE WebGL build folder on 127.0.0.1 and expose it with a
# cloudflared quick tunnel (https://<random>.trycloudflare.com). Anyone with the link can open it while the Mac is on.
#   playtest.sh start [build-dir] [hours]   default build-dir = newest ~/.cache/<GAME>-webgl/20*/ (Tools/build_webgl.sh output), hours = 8 (then both stop)
#   playtest.sh swap <build-dir>   serve another build; tunnel (and its URL) keeps running
#   playtest.sh stop | status
# Logs + pids: ~/.game-studio/webgl-playtest/ (server.log, tunnel.log, url.txt) — outside the served folder.
set -u
GAME=mygame      # <-- EDIT: lowercase game name (run dir + ~/.cache/<GAME>-webgl/)
PORT=8790         # <-- EDIT: distinct per game
RUN="${GAME_STUDIO_HOME:-$HOME/.game-studio}/webgl-playtest/$GAME"; mkdir -p "$RUN"

stop() {
  for p in tunnel server timer; do
    [ -f "$RUN/$p.pid" ] && kill "$(cat "$RUN/$p.pid")" 2>/dev/null
    rm -f "$RUN/$p.pid"
  done
  rm -f "$RUN/url.txt"; echo "stopped"
}

case "${1:-}" in
  start)
    DIR="${2:-$(ls -d "$HOME"/.cache/$GAME-webgl/20*/ 2>/dev/null | sort | tail -1)}"; HOURS="${3:-8}"
    [ -f "$DIR/index.html" ] || { echo "no index.html in '$DIR'"; exit 1; }
    stop >/dev/null
    # http.server never serves outside --directory; .wasm -> application/wasm, the rest octet-stream, and the
    # build's Decompression Fallback means no Content-Encoding header is needed
    python3 -m http.server "$PORT" --bind 127.0.0.1 --directory "$DIR" >"$RUN/server.log" 2>&1 &
    echo $! >"$RUN/server.pid"
    cloudflared tunnel --no-autoupdate --url "http://127.0.0.1:$PORT" >"$RUN/tunnel.log" 2>&1 &
    echo $! >"$RUN/tunnel.pid"
    (sleep $((HOURS * 3600)); "$0" stop >/dev/null) >/dev/null 2>&1 &
    echo $! >"$RUN/timer.pid"
    for _ in $(seq 1 30); do
      url=$(grep -ao 'https://[a-z0-9-]*\.trycloudflare\.com' "$RUN/tunnel.log" | head -1)
      [ -n "$url" ] && break; sleep 1
    done
    [ -n "${url:-}" ] || { echo "tunnel gave no URL in 30 s, see $RUN/tunnel.log"; stop; exit 1; }
    echo "$url" | tee "$RUN/url.txt"; echo "serving $DIR for ${HOURS} h (stop: $0 stop)" ;;
  swap)
    DIR="${2:-}"; [ -f "$DIR/index.html" ] || { echo "no index.html in '$DIR'"; exit 1; }
    [ -f "$RUN/server.pid" ] && kill "$(cat "$RUN/server.pid")" 2>/dev/null; sleep 1
    python3 -m http.server "$PORT" --bind 127.0.0.1 --directory "$DIR" >"$RUN/server.log" 2>&1 &
    echo $! >"$RUN/server.pid"; echo "serving $DIR at $(cat "$RUN/url.txt" 2>/dev/null)" ;;
  stop) stop ;;
  status)
    for p in server tunnel timer; do
      if kill -0 "$(cat "$RUN/$p.pid" 2>/dev/null)" 2>/dev/null; then echo "$p up"; else echo "$p down"; fi
    done
    cat "$RUN/url.txt" 2>/dev/null ;;
  *) sed -n 4,9p "$0"; exit 2 ;;
esac

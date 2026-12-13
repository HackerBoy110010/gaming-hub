#!/usr/bin/env bash
set -euo pipefail

runtime_dir="$(mktemp -d)"
chmod 700 "$runtime_dir"
dbus-uuidgen --ensure=/etc/machine-id
export XDG_RUNTIME_DIR="$runtime_dir"
export XDG_SESSION_TYPE=wayland
export WAYLAND_DISPLAY=gaming-hub-test
export GDK_BACKEND=wayland
export XDG_DATA_HOME="$runtime_dir/data"
export XDG_CONFIG_HOME="$runtime_dir/config"

WAYLAND_DEBUG=server weston --backend=headless --socket="$WAYLAND_DISPLAY" --idle-time=0 --width=1360 --height=900 --no-config --log="$runtime_dir/weston.log" 2>"$runtime_dir/server-protocol.log" &
weston_pid=$!
cleanup() {
  kill "$weston_pid" 2>/dev/null || true
  wait "$weston_pid" 2>/dev/null || true
  rm -rf "$runtime_dir"
}
trap cleanup EXIT

for _ in $(seq 1 60); do
  [[ -S "$XDG_RUNTIME_DIR/$WAYLAND_DISPLAY" ]] && break
  sleep 0.1
done
if [[ ! -S "$XDG_RUNTIME_DIR/$WAYLAND_DISPLAY" ]]; then
  cat "$runtime_dir/weston.log"
  echo "Weston did not create the Wayland socket" >&2
  exit 1
fi

if python linux/tests/gtk_smoke.py >"$runtime_dir/app.log" 2>&1; then
  cat "$runtime_dir/app.log"
else
  status=$?
  WAYLAND_DEBUG=client python linux/tests/gtk_smoke.py >"$runtime_dir/protocol.log" 2>&1 || true
  cat "$runtime_dir/app.log"
  cat "$runtime_dir/weston.log"
  app_summary="$(tail -c 1200 "$runtime_dir/protocol.log" | tr '\n' ' ')"
  weston_summary="$(tail -c 700 "$runtime_dir/weston.log" | tr '\n' ' ')"
  server_summary="$(grep -Ei 'error|invalid|protocol error|set_maximized|set_minimized' "$runtime_dir/server-protocol.log" | tail -n 8 | tr '\n' ' ' | cut -c1-1000)"
  echo "::error title=Wayland GTK smoke failed::exit=$status app=[$app_summary] weston=[$weston_summary] server=[$server_summary]"
  exit "$status"
fi

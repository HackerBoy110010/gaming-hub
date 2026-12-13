#!/usr/bin/env bash
set -euo pipefail

runtime_dir="$(mktemp -d)"
chmod 700 "$runtime_dir"
export XDG_RUNTIME_DIR="$runtime_dir"
export XDG_SESSION_TYPE=wayland
export WAYLAND_DISPLAY=gaming-hub-test
export GDK_BACKEND=wayland
export XDG_DATA_HOME="$runtime_dir/data"
export XDG_CONFIG_HOME="$runtime_dir/config"

weston --backend=headless --socket="$WAYLAND_DISPLAY" --idle-time=0 --width=1360 --height=900 --no-config --log="$runtime_dir/weston.log" &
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
  cat "$runtime_dir/app.log"
  cat "$runtime_dir/weston.log"
  app_summary="$(tr '\n' ' ' <"$runtime_dir/app.log" | cut -c1-900)"
  weston_summary="$(tr '\n' ' ' <"$runtime_dir/weston.log" | cut -c1-900)"
  echo "::error title=Wayland GTK smoke failed::exit=$status app=[$app_summary] weston=[$weston_summary]"
  exit "$status"
fi

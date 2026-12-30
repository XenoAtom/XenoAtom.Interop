#!/bin/sh
# Runs a command with an X server and a Wayland compositor that need no screen: Xvfb and Weston.
# Usage: run-with-displays.sh <command> [arguments...]
set -eu

# Weston puts its socket there, and wants a folder that only this user can read
folder="$(mktemp -d)"
export XDG_RUNTIME_DIR="$folder"

Xvfb :99 -screen 0 1280x800x24 > "$folder/xvfb.log" 2>&1 &
xvfb=$!
weston --backend=headless-backend.so --width=1280 --height=800 --socket=wayland-99 --idle-time=0 > "$folder/weston.log" 2>&1 &
weston=$!
trap 'kill $xvfb $weston 2>/dev/null || true; rm -rf "$folder"' EXIT

count=0
until [ -S /tmp/.X11-unix/X99 ] && [ -S "$folder/wayland-99" ]; do
    count=$((count + 1))
    if [ $count -gt 60 ]; then
        echo "The displays did not start:" >&2
        cat "$folder/xvfb.log" "$folder/weston.log" >&2
        exit 1
    fi
    sleep 0.5
done

DISPLAY=:99 WAYLAND_DISPLAY=wayland-99 "$@"

#!/usr/bin/env bash
set -euo pipefail

PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TIMEOUT_SEC="${TEST_TIMEOUT_SEC:-60}"

if [ -z "${GODOT_BIN:-}" ]; then
  if command -v godot4 >/dev/null 2>&1; then
    GODOT_BIN="$(command -v godot4)"
  elif command -v godot >/dev/null 2>&1; then
    GODOT_BIN="$(command -v godot)"
  else
    GODOT_BIN="/Applications/Godot_mono.app/Contents/MacOS/Godot"
  fi
fi

run_checked() {
  local label="$1"
  local required_marker="$2"
  shift 2

  local tmp_log
  tmp_log="$(mktemp)"
  local rc=0

  set +e
  "$@" >"$tmp_log" 2>&1 &
  local pid=$!
  (
    sleep "$TIMEOUT_SEC" </dev/null >/dev/null 2>&1 &
    local sleep_pid=$!
    trap 'kill "$sleep_pid" 2>/dev/null || true; exit 0' TERM INT
    wait "$sleep_pid" 2>/dev/null || true
    kill -TERM "$pid" 2>/dev/null || true
    sleep 2
    kill -KILL "$pid" 2>/dev/null || true
  ) </dev/null >/dev/null 2>&1 &
  local watchdog=$!

  wait "$pid"
  rc=$?
  kill "$watchdog" 2>/dev/null || true
  wait "$watchdog" 2>/dev/null || true
  set -e

  cat "$tmp_log"
  if [ "$rc" -ne 0 ]; then
    rm -f "$tmp_log"
    echo "$label failed with exit code $rc (timeout=${TIMEOUT_SEC}s)." >&2
    return "$rc"
  fi

  if grep -qE '(ERROR:|Unhandled exception)' "$tmp_log"; then
    rm -f "$tmp_log"
    echo "$label logged engine or script errors." >&2
    return 1
  fi

  if [ -n "$required_marker" ] && ! grep -qF "$required_marker" "$tmp_log"; then
    rm -f "$tmp_log"
    echo "$label did not report $required_marker." >&2
    return 1
  fi

  rm -f "$tmp_log"
}

dotnet build "$PROJECT_DIR/Jest_Proj.csproj" -warnaserror

run_checked "Headless boot smoke check" "" \
  "$GODOT_BIN" --headless --path "$PROJECT_DIR" --quit

run_checked "Mechanics test suite" "ALL_MECHANICS_TESTS_PASSED" \
  "$GODOT_BIN" --headless --path "$PROJECT_DIR" --script res://Tests/MechanicsTest.gd

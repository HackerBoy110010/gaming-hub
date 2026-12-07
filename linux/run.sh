#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export PYTHONPATH="$PWD/app${PYTHONPATH:+:$PYTHONPATH}"
exec python3 -m gaming_hub.app "$@"

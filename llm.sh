#!/usr/bin/env bash
set -euo pipefail

if ! command -v dotnet >/dev/null; then
    echo 'The latest .NET SDK (11 or newer) must already be installed and on PATH.' >&2
    exit 1
fi

exec dotnet run --file "$(dirname -- "${BASH_SOURCE[0]}")/scripts/llm.cs" --tl:off --verbosity quiet -- "$@"

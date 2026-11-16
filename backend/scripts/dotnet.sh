#!/usr/bin/env bash
# Lokal toolchain bo'lsa shuni, bo'lmasa (CI) PATHdagi dotnet'ni ishlatadi.
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if [ -x "$HOME/.local/bench-tools/dotnet/dotnet" ]; then
  export DOTNET_ROOT="$HOME/.local/bench-tools/dotnet"
  exec "$DOTNET_ROOT/dotnet" "$@"
fi
exec dotnet "$@"

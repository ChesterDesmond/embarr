#!/bin/bash
# Builds the Windows Bluetooth test (x64 and ARM) into build/windows-probe/. Needs the .NET SDK: brew install dotnet
set -euo pipefail
cd "$(dirname "$0")/Probe"
export DOTNET_ROOT="${DOTNET_ROOT:-/opt/homebrew/opt/dotnet/libexec}" DOTNET_CLI_TELEMETRY_OPTOUT=1
for rid in win-x64 win-arm64; do
  dotnet publish -c Release -r "$rid" -o "../../build/windows-probe/$rid"
done

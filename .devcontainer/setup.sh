#!/usr/bin/env bash
# Runs once when the codespace is created: restore and build SIMS.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet restore "MANAGERMENT STUDENT-SIMS/MANAGERMENT STUDENT-SIMS.csproj"
dotnet build "MANAGERMENT STUDENT-SIMS/MANAGERMENT STUDENT-SIMS.csproj" --no-restore -c Debug

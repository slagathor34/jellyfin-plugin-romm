#!/usr/bin/env bash
# Build the solution (all analyzer warnings are errors) and run the unit tests on .NET 9, the runtime
# Jellyfin 10.11 uses: the same restore/build/test steps as the template's shared test workflow, plus
# warnings-as-errors. SDK lookup and its checks live in scripts/dotnet9.sh.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly repo_root
# shellcheck source=scripts/dotnet9.sh
source "$repo_root/scripts/dotnet9.sh"
use_dotnet9
cd "$repo_root"

dotnet restore Jellyfin.Plugin.RomM.slnx
dotnet build Jellyfin.Plugin.RomM.slnx --configuration Release --no-restore -warnaserror
dotnet test Jellyfin.Plugin.RomM.slnx --configuration Release --no-build --logger "console;verbosity=normal"

# The web client's pure logic (Jellyfin.Plugin.RomM/Web/client.js): Node's built-in test runner, no packages.
if ! command -v node >/dev/null 2>&1; then
    echo "test.sh: node is required for the client.js tests" >&2
    exit 2
fi
node --test Jellyfin.Plugin.RomM.Tests/js/client.test.mjs Jellyfin.Plugin.RomM.Tests/js/player.test.mjs

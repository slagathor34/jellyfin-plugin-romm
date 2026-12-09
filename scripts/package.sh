#!/usr/bin/env bash
# Build the plugin with jprm (Jellyfin Plugin Repository Manager, the tool the jellyfin-plugin-template's
# shared build workflow uses) on .NET 9, and add it to a Jellyfin plugin repository in artifacts/repo:
#   artifacts/repo/manifest.json  +  artifacts/repo/<plugin>/<plugin>_<version>.zip
# Serve artifacts/repo from any static web server at <base-url>; Jellyfin then uses <base-url>/manifest.json.
# To keep older versions listed, copy the live manifest.json into artifacts/repo first.
#
# Usage: scripts/package.sh <base-url> [zip-url]
#   base-url  where artifacts/repo is served, for example https://plugins.example.org
#   zip-url   the zip's exact download address when it is hosted elsewhere (the release workflow passes the
#             GitHub Release asset URL); default <base-url>/romm/romm_<version>.zip
# Needs: a .NET 9.0.200+ SDK (see scripts/dotnet9.sh) and python3. jprm is installed into
# artifacts/.jprm-venv from scripts/requirements-jprm.txt (hash-locked).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
readonly repo_root
readonly base_url="${1:?usage: scripts/package.sh <base-url where artifacts/repo will be served>}"
readonly zip_url="${2:-}"
readonly repo_dir="$repo_root/artifacts/repo"
readonly build_dir="$repo_root/artifacts/jprm"
readonly venv="$repo_root/artifacts/.jprm-venv"

# shellcheck source=scripts/dotnet9.sh
source "$repo_root/scripts/dotnet9.sh"
use_dotnet9
cd "$repo_root"

if [[ ! -x "$venv/bin/jprm" ]]; then
    python3 -m venv "$venv"
    "$venv/bin/pip" install --quiet --require-hashes -r "$repo_root/scripts/requirements-jprm.txt"
fi

# jprm reads build.yaml (name, guid, version, targetAbi, framework, artifacts, changelog), publishes the
# plugin and zips the artifacts with a generated meta.json. It prints the zip's path.
rm -rf "$build_dir"
mkdir -p "$build_dir"
zip_path="$("$venv/bin/jprm" plugin build . --output "$build_dir" --dotnet-configuration Release --dotnet-framework net9.0 | tail -n 1)"
if [[ ! -f "$zip_path" ]]; then
    echo "package.sh: jprm did not produce a plugin zip (got '$zip_path')" >&2
    exit 1
fi

mkdir -p "$repo_dir"
if [[ ! -f "$repo_dir/manifest.json" ]]; then
    "$venv/bin/jprm" repo init "$repo_dir"
fi
plugin_url_args=()
if [[ -n "$zip_url" ]]; then
    plugin_url_args=(--plugin-url "$zip_url")
fi
"$venv/bin/jprm" repo add --url "$base_url" ${plugin_url_args[@]+"${plugin_url_args[@]}"} "$repo_dir" "$zip_path"

echo "package.sh: $zip_path"
echo "package.sh: $repo_dir/manifest.json"

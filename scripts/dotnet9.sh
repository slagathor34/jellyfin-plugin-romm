# shellcheck shell=bash
# Sourced by test.sh and package.sh: put a .NET 9 SDK that can read .slnx (9.0.200 or newer) first on PATH.
# Jellyfin 10.11 runs on .NET 9, so the plugin is built and tested on it.
#
# Lookup order: $DOTNET9 (a dotnet executable), ~/.dotnet9 (Microsoft's SDK tarball, SHA-512 checked against
# the release metadata), then `dotnet` on PATH (CI: actions/setup-dotnet 9.0.x).
# Why not Homebrew's dotnet@9: it is the 9.0.1xx band, which cannot read the template's .slnx.
# Why not a container: on Apple M4 the Linux VM makes .NET die with SIGILL (dotnet/sdk#45885).

use_dotnet9() {
    local candidate=""
    if [[ -n "${DOTNET9:-}" ]]; then
        candidate="$DOTNET9"
    elif [[ -x "$HOME/.dotnet9/dotnet" ]]; then
        candidate="$HOME/.dotnet9/dotnet"
        export DOTNET_ROOT="$HOME/.dotnet9"
    elif command -v dotnet >/dev/null 2>&1; then
        candidate="$(command -v dotnet)"
    fi

    if [[ -z "$candidate" ]]; then
        echo "no .NET 9 SDK found: install it to ~/.dotnet9 (see README) or set DOTNET9" >&2
        return 2
    fi

    PATH="$(dirname "$candidate"):$PATH"
    export PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

    # global.json pins 9.0.x; also refuse a band that cannot read .slnx.
    local version
    version="$(dotnet --version)"
    if [[ ! "$version" =~ ^9\.0\.([0-9]+)$ ]] || (( BASH_REMATCH[1] < 200 )); then
        echo "need a .NET 9.0.200+ SDK (reads .slnx), got '$version' from $candidate" >&2
        return 2
    fi

    echo "using .NET SDK $version at $candidate"
}

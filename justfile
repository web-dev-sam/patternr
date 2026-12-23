set shell := ["bash", "-euo", "pipefail", "-c"]

# The SDK lives in ~/.dotnet (installed without root); a system dotnet further down PATH also works.
export PATH := env("HOME") / ".dotnet" + ":" + env("HOME") / ".dotnet/tools" + ":" + env("PATH")
export DOTNET_ROOT := env("DOTNET_ROOT", env("HOME") / ".dotnet")
export DOTNET_CLI_TELEMETRY_OPTOUT := "1"
export DOTNET_NOLOGO := "1"

game := `dotnet msbuild src/Patternr.Plugin -getProperty:BeatSaberDir 2>/dev/null`

# The one gate before a commit.
check: fmt-check build test

# Builds everything and copies Patternr.dll into the game's Plugins/.
build:
    dotnet build Patternr.slnx

test:
    dotnet test tests/Patternr.Core.Tests

fmt:
    dotnet format Patternr.slnx

fmt-check:
    dotnet format Patternr.slnx --verify-no-changes

# Game and mod sources into decompiled/, for reading how the game does something.
decompile:
    scripts/decompile

# Follows the game log while it runs, Patternr lines and errors only.
log:
    tail -F "{{ game }}/Logs/_latest.log" | grep --line-buffered -E "Patternr|ERROR|CRITICAL"

# Removes Patternr from the game, so the next launch is unmodified by it.
undeploy:
    rm -f "{{ game }}/Plugins/Patternr.dll" "{{ game }}/Plugins/Patternr.pdb"

#!/usr/bin/env bash
# The gate CI and the container run: locked restore, CSharpier formatting, no
# user-facing text in the views, the Semgrep rules and the source of the license
# texts on Linux, a build with analyzer and style warnings as errors, and every
# test, the architecture rules included. COVERAGE=1 also writes dist/coverage/.
set -euo pipefail
cd "$(dirname "$0")/.."
umask 022
export DOTNET_CLI_TELEMETRY_OPTOUT=1 AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

fail() {
    echo "check: $1" >&2
    exit 1
}

# shellcheck source=tools.env
. scripts/tools.env
command -v dotnet >/dev/null || fail "dotnet not found; install .NET SDK $DOTNET_SDK_VERSION"
found=$(dotnet --version) || fail "the SDK global.json names is not installed"
[ "$found" = "$DOTNET_SDK_VERSION" ] || fail "dotnet is $found, not $DOTNET_SDK_VERSION"

dotnet restore QKeyhold.slnx --locked-mode
dotnet tool restore
dotnet csharpier check . || fail "not formatted; run dotnet csharpier format ."
scripts/check-text.sh
scripts/check-semgrep.sh
# As in publish.sh, one system that has Python 3 is enough.
if [ "$(uname)" = Linux ]; then
    scripts/notices.py --sources
fi
dotnet build QKeyhold.slnx --no-restore -c Release
if [ "${COVERAGE:-0}" != 1 ]; then
    dotnet test QKeyhold.slnx --no-build -c Release
    exit 0
fi
# Coverage adds its own code to the assemblies, so the architecture rules and
# the rules on compiled code (*Rules) read the build first, as it ships.
dotnet test qkeyhold-launcher/test/QKeyhold.Launcher.Tests.csproj --no-build -c Release \
    --filter "FullyQualifiedName~ArchitectureTests|FullyQualifiedName~Rules"
rm -rf dist/coverage
# The filter ignores case, so it names the project: a test elsewhere may have
# "rules" in its name.
dotnet test QKeyhold.slnx --no-build -c Release \
    --filter "FullyQualifiedName!~Launcher.Tests|(FullyQualifiedName!~ArchitectureTests&FullyQualifiedName!~Rules)" \
    --collect "XPlat Code Coverage" --results-directory dist/coverage/raw
dotnet reportgenerator "-reports:dist/coverage/raw/*/coverage.cobertura.xml" \
    -targetdir:dist/coverage "-reporttypes:Html;Cobertura" \
    "-assemblyfilters:+QKeyhold.*;+qkeyhold;+qkeyhold-tool;-*.Tests"
# A module the collector missed would raise the figure without a word.
for project in qkeyhold-*/src/*.csproj; do
    module=$(sed -n 's:.*<AssemblyName>\(.*\)</AssemblyName>.*:\1:p' "$project")
    module=${module:-$(basename "$project" .csproj)}
    grep -q "<package name=\"$module\"" dist/coverage/Cobertura.xml ||
        fail "the coverage report has no $module"
done

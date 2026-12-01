#!/bin/bash
set -euo pipefail
# Use: ./publish.sh [platform]
# Example: ./publish.sh linux-x64, or browser-wasm
# Default platform: win-x64

# Disable .NET telemetry
export DOTNET_CLI_TELEMETRY_OPTOUT=1

# Define the plataform (win-x64) if not specified
PLATFORM=${1:-win-x64}

# Resolve the current branch. GitHub Actions checks out commits in detached
# HEAD state, so use its source branch/ref variables as a fallback.
BRANCH=$(git branch --show-current 2>/dev/null || true)
if [ -z "$BRANCH" ]; then
    BRANCH="${GITHUB_HEAD_REF:-${GITHUB_REF_NAME:-detached}}"
fi

# Keep the branch identifier safe for use in a directory name.
BRANCH=$(printf '%s' "$BRANCH" | sed -E 's#[^A-Za-z0-9._-]+#-#g; s#^-+##; s#-+$##')
if [ -z "$BRANCH" ]; then
    BRANCH="detached"
fi

OUTPUT_NAME="VNTextPatch-$PLATFORM-$BRANCH"
OUTPUT_DIR="Build/$OUTPUT_NAME"

echo "📦 Publishing for platform: $PLATFORM"
echo "🌿 Git ref: $BRANCH"
echo "📁 Output directory: $OUTPUT_DIR"

# Clean previous build outputs.
find . -type d -name bin -exec rm -rf {} +
find . -type d -name obj -exec rm -rf {} +
rm -rf "$OUTPUT_DIR"

# Define se será self-contained (exceto para browser-wasm)
# SelfContained → controla se o runtime do .NET vai junto.
# Define se será single-file (exceto para browser-wasm)
PUBLISH_ARGS=()
if [ "$PLATFORM" != "browser-wasm" ]; then
    PUBLISH_ARGS+=(--self-contained true)
    PUBLISH_ARGS+=("-p:PublishSingleFile=true")
fi

# Find the latest version tag reachable from this commit.
TAG=$(git describe --tags --abbrev=0 --match='v[0-9]*' 2>/dev/null || true)
# If you don't find any, use v1.0.0 as a fallback.
if [ -z "$TAG" ]; then
    TAG="v1.0.0"
fi

# Remove the "v" prefix for .NET properties
VERSION=${TAG#v}
# Removes any suffix after the first "-"
VERSION="${VERSION%%-*}"

dotnet publish VNTextPatch/VNTextPatch.csproj \
  -c Release \
  -r "$PLATFORM" \
  -o "$OUTPUT_DIR" \
  -p:Version="$VERSION" \
  -p:AssemblyVersion="${VERSION}.0" \
  -p:FileVersion="${VERSION}.0" \
  -p:InformationalVersion="${TAG#v}" \
  "${PUBLISH_ARGS[@]}"

#!/usr/bin/env bash
# Pack a platform-specific Claude Desktop MCPB bundle for gramps-web-mcp, and
# the same server binary as a plain archive for other MCP clients.
#
# Usage:
#   ./scripts/pack-release.sh <runtime-identifier> [version]
#
# Examples:
#   ./scripts/pack-release.sh osx-arm64
#   ./scripts/pack-release.sh win-x64 2.12.1
#   ./scripts/pack-release.sh linux-x64
#   ./scripts/pack-release.sh linux-arm64 2.12.1
#
# Requires: .NET 10 SDK; zip or 7z for the win-x64 archive. Optional: the MCPB
# CLI for validate/pack, preferably the version pinned in scripts/mcpb
# (npm ci --prefix scripts/mcpb --ignore-scripts), else mcpb on PATH.

set -euo pipefail

RID="${1:?Runtime identifier required: osx-arm64, osx-x64, win-x64, linux-x64, or linux-arm64}"
VERSION="${2:-}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/GrampsWeb.Mcp/GrampsWeb.Mcp.csproj"
DIST="$ROOT/dist"
STAGING="$DIST/mcpb-staging-$RID"

if [[ -z "$VERSION" ]]; then
  VERSION="$(grep -o '<Version>[^<]*</Version>' "$PROJECT" | sed 's/<[^>]*>//g' | head -1)"
fi

case "$RID" in
  osx-arm64|osx-x64)
    PLATFORMS='["darwin"]'
  ;;
  win-x64)
    PLATFORMS='["win32"]'
  ;;
  linux-x64|linux-arm64)
    PLATFORMS='["linux"]'
  ;;
  *)
    echo "Unsupported RID: $RID (use osx-arm64, osx-x64, win-x64, linux-x64, or linux-arm64)" >&2
    exit 1
  ;;
esac

echo "==> Publishing self-contained binary for $RID (v$VERSION)"
rm -rf "$STAGING"
mkdir -p "$STAGING/server" "$DIST"

dotnet publish "$PROJECT" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -o "$STAGING/server" \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:DebugType=none \
  -p:DebugSymbols=false

if [[ "$RID" == win-* ]]; then
  BINARY_NAME="GrampsWeb.Mcp.exe"
else
  BINARY_NAME="GrampsWeb.Mcp"
  chmod +x "$STAGING/server/$BINARY_NAME"
fi

if [[ ! -f "$STAGING/server/$BINARY_NAME" ]]; then
  echo "Expected binary not found: $STAGING/server/$BINARY_NAME" >&2
  exit 1
fi

# Remove non-executable publish debris when single-file publish leaves only the binary
find "$STAGING/server" -mindepth 1 ! -name "$BINARY_NAME" -delete 2>/dev/null || true

cp "$ROOT/mcpb/icon.png" "$STAGING/icon.png"
cp "$ROOT/LICENSE" "$STAGING/LICENSE"
cp "$ROOT/THIRD-PARTY-NOTICES.txt" "$STAGING/THIRD-PARTY-NOTICES.txt"

sed \
  -e "s/__VERSION__/$VERSION/g" \
  -e "s/__PLATFORMS__/$PLATFORMS/g" \
  "$ROOT/mcpb/manifest.template.json" > "$STAGING/manifest.json"

OUTPUT_NAME="gramps-web-mcp-claude-desktop-${RID}-v${VERSION}.mcpb"
OUTPUT_PATH="$DIST/$OUTPUT_NAME"

MCPB_CLI="$ROOT/scripts/mcpb/node_modules/.bin/mcpb"
if [[ ! -f "$MCPB_CLI" ]]; then
  MCPB_CLI="$(command -v mcpb || true)"
fi

echo "==> Packing $OUTPUT_NAME"
if [[ -n "$MCPB_CLI" ]]; then
  echo "Using MCPB CLI $("$MCPB_CLI" --version) at $MCPB_CLI"
  "$MCPB_CLI" validate "$STAGING/manifest.json"
  "$MCPB_CLI" pack "$STAGING" "$OUTPUT_PATH"
else
  echo "mcpb CLI not found; creating zip archive (Claude Desktop accepts .mcpb zip bundles)"
  rm -f "$OUTPUT_PATH"
  (cd "$STAGING" && zip -qr "$OUTPUT_PATH" .)
fi

echo "Created: $OUTPUT_PATH"

# The archive name carries no version, so .../releases/latest/download/<name>
# always fetches the newest one, and the binary sits at its root, so unpacking a
# newer release into the same folder replaces it in place.
if [[ "$RID" == win-* ]]; then
  ARCHIVE_NAME="gramps-web-mcp-${RID}.zip"
else
  ARCHIVE_NAME="gramps-web-mcp-${RID}.tar.gz"
fi
ARCHIVE_PATH="$DIST/$ARCHIVE_NAME"
ARCHIVE_STAGING="$DIST/archive-staging-$RID"
ARCHIVE_FILES=("$BINARY_NAME" LICENSE THIRD-PARTY-NOTICES.txt)

echo "==> Packing $ARCHIVE_NAME"
rm -rf "$ARCHIVE_STAGING" "$ARCHIVE_PATH"
mkdir -p "$ARCHIVE_STAGING"
cp -p "$STAGING/server/$BINARY_NAME" "$STAGING/LICENSE" "$STAGING/THIRD-PARTY-NOTICES.txt" "$ARCHIVE_STAGING/"

if [[ "$RID" == win-* ]]; then
  if command -v zip >/dev/null 2>&1; then
    (cd "$ARCHIVE_STAGING" && zip -q "$ARCHIVE_PATH" "${ARCHIVE_FILES[@]}")
  else
    # Windows runners have 7-Zip but no zip.
    (cd "$ARCHIVE_STAGING" && 7z a -tzip -bd "$ARCHIVE_PATH" "${ARCHIVE_FILES[@]}" >/dev/null)
  fi
else
  # COPYFILE_DISABLE keeps macOS tar from adding ._ metadata entries.
  COPYFILE_DISABLE=1 tar -czf "$ARCHIVE_PATH" -C "$ARCHIVE_STAGING" "${ARCHIVE_FILES[@]}"
fi

echo "Created: $ARCHIVE_PATH"

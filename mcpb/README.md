# Claude Desktop MCPB Extension

This directory contains assets for packaging **gramps-web-mcp** as a Claude Desktop
extension (`.mcpb` / MCP Bundle).

## Layout

| File | Purpose |
|------|---------|
| `manifest.template.json` | MCPB manifest template; `__VERSION__` and `__PLATFORMS__` are substituted at pack time |
| `icon.png` | Extension icon shown in Claude Desktop |

## Local packaging

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Optional:
[`@anthropic-ai/mcpb`](https://www.npmjs.com/package/@anthropic-ai/mcpb) for validation.
`npm ci --prefix scripts/mcpb --ignore-scripts` installs the version the release
workflow uses, which `pack-release.sh` prefers to an `mcpb` on `PATH`.

```bash
# macOS Apple Silicon
./scripts/pack-release.sh osx-arm64

# macOS Intel
./scripts/pack-release.sh osx-x64

# Windows x64 (run on Windows or cross-publish from CI)
./scripts/pack-release.sh win-x64 3.1.1

# Linux x64 / ARM64
./scripts/pack-release.sh linux-x64
./scripts/pack-release.sh linux-arm64
```

Output: `dist/gramps-web-mcp-claude-desktop-<rid>-v<version>.mcpb`

The bundle holds the self-contained single-file server, `manifest.json`,
`icon.png`, `LICENSE`, and `THIRD-PARTY-NOTICES.txt`.

The script also packs the same server binary with `LICENSE` and
`THIRD-PARTY-NOTICES.txt` for other MCP clients, as
`dist/gramps-web-mcp-<rid>.tar.gz` (`.zip` for `win-x64`, which needs `zip` or
`7z`). The name carries no version, so the release link
`releases/latest/download/<name>` always fetches the newest one (see
[Over stdio with the release binary](../GrampsWeb.Mcp/docs/CLIENTS.md#over-stdio-with-the-release-binary)).

Install by double-clicking the `.mcpb` file or dragging it into Claude Desktop.

## Configuration

Claude Desktop shows a settings form generated from `user_config` in the manifest:

| Setting | Env var |
|---------|---------|
| Gramps Web URL | `GRAMPS_API_URL` |
| Username | `GRAMPS_USERNAME` |
| Password | `GRAMPS_PASSWORD` |
| Refresh token | `GRAMPS_REFRESH_TOKEN` |
| Tree ID | `GRAMPS_TREE_ID` |
| Read-only mode | `GRAMPS_READ_ONLY` |
| Confirm changes | `GRAMPS_CONFIRMATION` |
| Card language | `GRAMPS_CARD_LANGUAGE` |
| Tag for new records | `GRAMPS_CREATED_TAG` |
| Serialize writes | `GRAMPS_MUTATION_SERIALIZE` |
| Minimum write interval (ms) | `GRAMPS_MUTATION_MIN_INTERVAL_MS` |
| Enable media file access | `GRAMPS_MEDIA_RESOURCES_ENABLED` |
| Media max bytes | `GRAMPS_MEDIA_MAX_BYTES` |
| Allow private media | `GRAMPS_MEDIA_ALLOW_PRIVATE` |
| Media upload folder | `GRAMPS_MEDIA_UPLOAD_DIRS` |
| Media upload max bytes | `GRAMPS_MEDIA_UPLOAD_MAX_BYTES` |

Authenticate with either a username and password, or a refresh token. The
refresh-token option supports Gramps Web instances with local password login
disabled; leave the username and password fields blank when using it. Give the
extension a Gramps Web account of its own;
[Choose the account](../GrampsWeb.Mcp/docs/AI_SAFETY.md#choose-the-account)
explains which role fits.

**Read-only mode defaults to enabled** in the extension for safer first use.
**Confirm changes defaults to enabled**: new records, deletions, merges and
undos wait in a [change card](../GrampsWeb.Mcp/docs/TOOL_CATALOG.md#change-cards)
for the user. The form has no lists of values, so the setting is a switch that
passes `true` (`when-supported`) or `false` (`off`); the third mode,
`required`, is not offered.
The settings form does not expose `GRAMPS_LOG_LEVEL`, so the extension logs at
`Information`: request metadata only, without genealogy data from API bodies.
**Minimum write interval defaults to 250ms** (SQLite-friendly); the server-side
env default remains `0` for Docker/registry installs. A cleared field also
means no pause.
**Media upload folder defaults to `~/Downloads`**. Uploading also needs media
file access, which is disabled by default: once it is enabled and read-only
mode is off, `upload_media` can upload scans saved there. Clear the folder to
keep uploading off while media access stays on. On macOS, Claude may ask for
permission to read that folder.

## GitHub Releases

Tag pushes (`v*`) trigger [`.github/workflows/release-assets.yml`](../.github/workflows/release-assets.yml),
which builds five platform bundles (`osx-arm64`, `osx-x64`, `win-x64`, `linux-x64`,
`linux-arm64`) and the five binary archives, writes their checksums to
`SHA256SUMS`, attests all of these files (build provenance, checked with
`gh attestation verify <file> --repo Scormave/gramps-web-mcp`) and attaches them
to the GitHub Release for that tag.

The same workflow then publishes the binaries to npm and `server.json` to the MCP
Registry. The Docker image comes from `docker.yml`.

## Connectors Directory

For Anthropic Connectors Directory submission, see [PRIVACY.md](../PRIVACY.md) and ensure
all MCP tools expose `title`, `readOnlyHint`, `destructiveHint`, and `openWorldHint` annotations,
and write tools also `idempotentHint` (implemented via
`[McpServerTool(Title, ReadOnly, Destructive, Idempotent, OpenWorld)]` on each tool).

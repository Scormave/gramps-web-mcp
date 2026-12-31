# Architecture Overview

## What is this project?

**gramps-web-mcp** is an MCP (Model Context Protocol) server that gives AI agents
structured, tool-based access to the [Gramps Web](https://grampsweb.org/) genealogy
platform.  The server acts as a bridge: it translates MCP tool calls coming from
an AI client (Claude Desktop, Cursor, custom agents, …) into authenticated
Gramps Web REST API requests and returns formatted results.

It is a companion service, not a standalone genealogy application. Gramps Web
remains the browser UI, user and permission system, data store, import/export
surface, and media manager; `gramps-web-mcp` only exposes that existing Gramps
Web tree to MCP clients.

```
┌────────────┐   MCP (stdio / HTTP)   ┌──────────────────┐   REST / JSON   ┌────────────────┐
│  AI Agent  │ ◄─────────────────────► │  gramps-web-mcp  │ ◄─────────────► │  Gramps Web API│
│  (client)  │                         │  (.NET 10 server) │                │  (remote)      │
└────────────┘                         └──────────────────┘                 └────────────────┘
```

## Solution structure

```
gramps-web-mcp.sln
├── GrampsWeb.Mcp/          — main application (MCP server)
│   ├── Program.cs          — entry point, transport selection
│   ├── Client/             — HTTP client for Gramps Web API
│   ├── Config/             — environment-based configuration
│   ├── Auth/               — HTTP/SSE API key authentication
│   ├── Dates/              — date parsing for agent-friendly input
│   ├── Exceptions/         — domain exceptions
│   ├── Formatters/         — model → human-readable text
│   ├── Health/             — Gramps Web connectivity check behind GET /health
│   ├── Hosting/            — DI setup, MCP/health endpoints, tool profile, argument checks
│   ├── Input/              — Flexible* types (agent-friendly deserialization)
│   ├── Logging/            — GRAMPS_LOG_LEVEL parsing, one-line console formatter
│   ├── Models/             — Gramps entity DTOs
│   ├── Requests/           — request DTOs of new records
│   ├── Prompts/            — MCP workflow prompts (add-person, research-person, …)
│   ├── Resources/          — MCP resources (gramps://* reference data, media previews, change card HTML)
│   ├── Serialization/      — JSON converters, wire-format adapters
│   ├── Tools/              — MCP tool implementations (one file per domain)
│   │   └── Parsing/        — small parsers (gender, confidence, note format)
│   └── docs/               — internal documentation (this folder)
├── GrampsWeb.Mcp.Tests/    — test project
│   ├── Contract/           — DTO ↔ OpenAPI spec sync tests
│   ├── Fixtures/           — JSON test payloads
│   ├── IntegrationTests/   — formatter and in-process MCP pipeline tests
│   └── UnitTests/          — unit tests
└── GrampsWeb.Mcp.IntegrationTests/ — tools against a real Gramps Web container
```

## Runtime & dependencies

| Component | Version |
|-----------|---------|
| .NET SDK / Runtime | 10.0 |
| `ModelContextProtocol` | 2.4.0 |
| `ModelContextProtocol.AspNetCore` | 2.4.0 |
| `Microsoft.Extensions.Hosting` | 10.0.15 |
| `Microsoft.Extensions.Http` | 10.0.15 |
| `SixLabors.ImageSharp` | 4.1.4 (media thumbnails; Six Labors Split License, Apache 2.0 terms for open-source use) |

Test-only: xUnit 2.9, Moq 4.21, YamlDotNet 18.1 (for OpenAPI spec parsing),
Microsoft.AspNetCore.TestHost 10.0.15 (in-process MCP server tests),
Testcontainers 4.17 (the Gramps Web container of the integration tests).

[`THIRD-PARTY-NOTICES.txt`](../../THIRD-PARTY-NOTICES.txt) lists every package the
server restores, including transitive ones, with its license.
`ThirdPartyNoticesTests` fails when that list and `obj/project.assets.json` differ.

ImageSharp 4 checks for a Six Labors license key before it compiles a project
that references it directly. The repository commits a free community key for
the `GrampsWeb.Mcp` and `GrampsWeb.Mcp.Tests` assemblies as
[`GrampsWeb.Mcp/sixlabors.lic`](../sixlabors.lic), which the build finds on its
own. Without it a Release build fails and a Debug build only warns. The check
runs offline at build time; built binaries contain no license code and keep
working after the key expires. Renewing the key is part of
[RELEASING.md](RELEASING.md).

## Transport modes

The server supports three MCP wire transports, chosen via the `MCP_TRANSPORT`
environment variable.  See `McpTransportConfig` for details.

| Value | Protocol | Default |
|-------|----------|---------|
| `stdio` | JSON-RPC over stdin/stdout | Yes (local clients) |
| `http` | Streamable HTTP (SSE responses) | Default in Docker image |
| `sse` | Legacy MCP SSE (`GET /sse` + `POST /message`) | Stateful only |

`Program.cs` selects between `RunStdioAsync` (empty host) and `RunHttpAsync`
(ASP.NET Core + `MapGrampsMcpEndpoints`). HTTP mode first refuses with 403 any
request whose `Origin` header is not in `MCP_ALLOWED_ORIGINS`
(`UseOriginValidation`; requests without the header pass), then optionally
gates MCP routes with `MCP_API_KEY` via `RequireAuthorization()`; `GET /health`
stays anonymous. `ApiKeyAuthenticationHandler` names the client by the key's
position in the list (`mcp-api-key-1`, …) in a `NameIdentifier` claim, which
the SDK needs to bind stateful sessions to a user; the claim never holds the
key.

## Configuration

Configuration is loaded from **environment variables** (no appsettings files);
[CONFIGURATION.md](CONFIGURATION.md) lists every variable with its default.
The server's only command-line option of its own is `--health-check [url]`,
which starts no server: it requests `GET /health` of a running one, on the
address from `ASPNETCORE_URLS` unless a URL is given, and exits with 0 on
success and 1 otherwise (`HealthCheckCommand`; the Docker `HEALTHCHECK` uses
it). Read-only mode is set only through `GRAMPS_READ_ONLY`.

### Runtime mode

- `GRAMPS_READ_ONLY=true` publishes only read-only MCP tools and blocks
  create/update/delete mutation calls, including direct calls to a previously
  known write-tool name.
- `GRAMPS_MUTATION_SERIALIZE`: serializes mutation HTTP calls in-process, plus
  read/modify/write sequences of update tools and `undo_change`'s conflict
  check and undo against each other using a separate lock. It does not
  coordinate with external clients. Writes run in parallel only when this is
  `false` and `GRAMPS_MUTATION_MIN_INTERVAL_MS` is `0`; a minimum interval
  keeps the single-flight lock.
- `GRAMPS_CONFIRMATION`: how the user confirms a change. With any value but
  `off`, a client that shows MCP Apps cards gets a
  [change card](#change-cards) from `create_records`, `delete_records`,
  `merge_records` and `undo_change`. Otherwise `delete_records`,
  `merge_records` and `undo_change` ask the user through MCP elicitation before
  they change the tree. `when-supported` asks clients that advertise form
  elicitation and runs as before elsewhere; `required` refuses the change
  (`action: not_confirmed`) when the client cannot ask; `off` never asks and
  shows no card. `UserConfirmation.For` reads it
  per call from the request-scoped `McpServer`, and logs once per client whether
  it asks. A decline without content that comes back within
  `UserConfirmation.NotShownWithin` (250 ms) is `ConfirmationAnswer.NotShown`,
  a dialog the client never showed: `when-supported` then goes ahead as without
  elicitation, and `required` refuses. Stateless HTTP cannot send requests
  to the client, even one that declares elicitation, and the SDK refuses
  `ElicitAsync` there, so `For` reads the `McpTransportConfig` that HTTP
  mode registers and never asks over stateless HTTP: `when-supported` goes
  ahead, and `required` refuses with `ConfirmationAnswer.StatelessTransport`,
  whose reply names `MCP_STATELESS`.
- `GRAMPS_CARD_LANGUAGE`: the language of the change card, one of
  `CardLanguages.Codes`; `auto`, the default, leaves it to the card.
- `GRAMPS_CREATED_TAG`: the name of the tag new records get. `CreatedTag` finds
  or creates it when the records are saved, not when the call is prepared, so a
  change card the user cancels leaves no tag behind. It is created in a
  transaction of its own, since undoing a transaction that created both a
  record and the tag would be refused once other records carry the tag.
- `GRAMPS_REQUIRE_USER_INTERACTION`: whether the same three tools are
  published with the `anthropic/requiresUserInteraction` tool metadata, which
  an attribute on each tool sets. With `false`, `WithGrampsToolProfile`
  removes it from the registered tools once, when the server options are
  built, so no `tools/list` reply carries it. With `true`, the tools listed to
  a client that shows change cards still lose it (`McpApps.WithCard`), since
  the user confirms in the card.

### Media

When media access (`GRAMPS_MEDIA_RESOURCES_ENABLED`) is disabled, `tools/list`
omits `get_media_image` and `upload_media`; media metadata remains available through
`get_records`. `GRAMPS_MEDIA_ALLOWED_MIME_TYPES` is no longer read; `GrampsConfig`
lists it as retired, and startup logs a warning when it is still set.

Uploading needs media access and a source: `GRAMPS_MEDIA_UPLOAD_DIRS` for
`filePath`, `GRAMPS_MEDIA_UPLOAD_HOSTS` for `file`, a file attached in the chat.
`GrampsConfig.MediaUploadFromFoldersEnabled` and `MediaUploadFromLinksEnabled`
say which sources are on, `MediaUploadEnabled` whether either is, and startup
logs why uploading is off when either setting is set without media access.
Until then `tools/list` omits `upload_media`, and `update_media` rejects
`filePath` and `file`.
`GrampsConfig` expands a leading `~` or `${HOME}` in the folders, because Claude
Desktop passes the MCPB default `${HOME}/Downloads` unexpanded until the user
saves the setting. `MediaUploadFile` resolves symbolic links before checking
that a file lies inside a folder, then reads the resolved path, and judges the
type from the file's first bytes (JPEG, PNG, GIF, WebP, TIFF, BMP, PDF). Gramps
Web's `POST /api/media/` creates a record without checking for duplicates, so
`upload_media` first looks for a record with the file's MD5 checksum and reuses
it.

`file` is `Input/FileReference`, the shape ChatGPT passes for an attached file
when a tool names the argument in its `openai/fileParams` metadata (set with
`McpMeta` on both tools). `Tools/MediaDownloader`, a singleton, downloads it:
HTTPS only, hosts and their subdomains from `GRAMPS_MEDIA_UPLOAD_HOSTS` (an
entry may hold one `*` in its first label, matched within that label only),
redirects followed by hand (at most 3) and checked like the first link, a
`ConnectCallback` that resolves the host and connects only to public addresses,
no proxy, cookies or decompression, a 60-second limit, and the upload size limit
applied while reading. The bytes then go through `MediaUploadFile.FromBytes`,
the same type check as a file from a folder.

### Logging

`GRAMPS_LOG_LEVEL` sets the level of the `GrampsWeb.Mcp` categories;
`GrampsLogLevel` reads blank, unknown, or unresolved `${...}` values as
`Information`. At `Information`, Gramps API calls are logged as method, path
without query string, status, duration, and body length. Request and response
bodies and full URLs contain genealogy data, so `GrampsApiClient` logs them
only at `Debug` or `Trace`, after redacting credential-like fields.

## Architectural layers

### 1. Tools (`Tools/`)

Each file exposes a set of `[McpServerTool]` static methods grouped by Gramps
entity type (Person, Family, Event, Place, Source, Citation, Note, Media, Tag,
Repository) plus cross-cutting tools (Search, System, Reference, Object, Timeline,
Record batch, Undo, Change card). Most write tools change one record.
`create_records` sends many new records to `POST /api/objects/` in one Gramps
transaction, `delete_records` deletes up to 50 records in one transaction per
record type, and `undo_change` reverts one transaction of the edit history;
Gramps Web applies each transaction all or nothing. Multi-step workflows live
in the MCP prompts and next-step hints.

`RecordBatchTools.cs` builds each record with the checks of its update tool:
the `Build*RequestAsync` methods of `PersonTools`, `EventTools`, … turn the
record's fields into its request body. `create_records` then gives every
record a new handle,
replaces each `"#key"` with the handle of the record it names, and posts the
whole array.

#### Change cards

`create_records`, `delete_records`, `merge_records` and `undo_change`
(`McpApps.CardTools`) show their change in an MCP Apps card when
`McpApps.ShowsCards` says so: the client declares the `io.modelcontextprotocol/ui`
extension with the `text/html;profile=mcp-app` MIME type, and
`GRAMPS_CONFIRMATION` is not `off`. `McpApps.CapabilitiesOf` reads the
capabilities from the request's `_meta` under protocol 2026-07-28, which is
all stateless HTTP has, and otherwise from `initialize`. Each tool then checks
its arguments and prepares the change as usual, but sends nothing to Gramps
Web (`undo_change` with `dryRun` replies as before).
`ChangeCardTools.PendingResult` stores the `PendingChange` in `PendingChanges`
and replies with `action: pending` in the text, structured content for the
card, and the change's token in the result's `_meta`, which the card reads and
the model does not see. `RecordCard` describes the records the card shows, and
`RecordChoices` what the user may untick and correct in the card of
`create_records`.

`PendingChanges` keeps up to 50 changes in memory for 30 minutes, under
128-bit random tokens that work once and are not tied to an MCP session, since
some clients open one per call. `confirm_change` (`ChangeCardTools.cs`) takes
the token, with `skip` and `edits` (`Input/CardEdit.cs`) for `create_records`,
and makes the change: `create_records` applies the choices, checks them and
the new people's duplicates again and saves; the others read the records
again and refuse when they changed while the card was open. Its structured
content carries the card's `status` and the reply text as `message`.

`PendingChanges` also remembers the replies to used tokens (`UsedToken`), the
last 50 for 24 hours, in that process alone. A second call with the token gets
the first reply again with `repeated: true` and the user's `skip` and `edits`.
The card keeps its outcome in `localStorage`, which some hosts block, as Open
WebUI does with its opaque-origin frame: there a page reload brings the card
back with its buttons, and the repeated reply restores the choices and the
outcome. The card posts no second chat message for it, unless its own first
call got no answer. An `Apply` that threw is not remembered, since the change
may or may not have been made.

`PendingChanges` is a singleton service. Over stdio, a client may start
several copies of the server for one configured entry: Claude Desktop runs one
for the chat and another for the cards it shows, so the card's
`confirm_change` reaches a process whose memory lacks the token. There,
`AddPendingChangeShare` registers `PendingChangeShare`, and each change with a
`PendingChange.Fingerprint` also goes to a file in the user's cache directory
(`0700`, files `0600`), named by the SHA-256 of the token and holding the
tool, the arguments of its call, the SHA-256 of the fingerprint and the
expiry, scoped to the Gramps Web URL, tree and user. A `PendingChange` holds
closures and cannot be written down, so the copy that gets an unknown token
reads the file and calls the tool again through the server's tool collection,
inside `CardPreparation`: `McpApps.ShowsCards` answers yes whatever the client,
and `PendingResult` hands the change over instead of keeping it. The change is
kept and made only when its fingerprint matches, the text each tool builds
from what it read: the records to save with their random handles replaced by
their places, the records to delete with their change times and backlinks,
both records to merge with their change times and the merge request, or the
transaction to undo with its conflicts. Taking a change in any copy renames
its file first, so at most one copy makes it; a copy whose file is gone
forgets the change. Over HTTP one process serves every session and nothing is
written. The card, when its own call answers `gone`, falls back to the chat
message, which reaches the model's copy.

The card is `Resources/ChangeCard.html`, embedded in the assembly and served
as the resource `ui://gramps/change-card/<hash>`, where the hash is the first
12 hex digits of the HTML's SHA-256, so a changed card gets a new URI that
hosts have not cached. Its texts are in `Resources/CardLanguages`, one JSON
file per language; `McpApps.ChangeCard` writes them all into the HTML with the
language of `GRAMPS_CARD_LANGUAGE`, and without one the card follows the host's
`locale`. It holds no data of its own: it renders the structured
content of the tool result and talks to the host over the MCP Apps
`postMessage` protocol, calling `confirm_change` where the host lets cards
call tools and otherwise posting a chat message with the token.

Tools are the **public API surface** of the MCP server.  They:
- validate input parameters (with server-side type validation via `TypeCache`)
- call `GrampsApiClient` to interact with the REST API
- resolve Gramps IDs to handles automatically via `HandleResolver`
- format responses via `Formatters/` into human-readable text
- return typed media content for thumbnail/file tools (image, audio, or embedded blob resource)
- return helpful context on not-found via `NotFoundHelper`
- map errors to `McpException` via `McpToolErrors`

`TimelineTools.cs` provides `GetTimeline` for person, family, and place
chronologies. It dispatches to the appropriate API route or place-backlink
fallback while keeping the public catalog to one timeline tool.

Tools are registered through `WithGrampsToolProfile()` in
`Hosting/McpToolProfileExtensions.cs`. It calls `WithToolsFromAssembly()`,
adds the call-tool filters for argument checks and read scopes, and a
`tools/list` filter that publishes only tools enabled by the current
configuration:
read-only mode removes write tools, disabled media access removes
`get_media_image` and `upload_media`, and no upload folder or upload host
removes `upload_media`. The filter also lists only the upload sources the
configuration allows on `upload_media` and `update_media`: without upload hosts
it drops `file` and `openai/fileParams`, and without upload folders it drops
`filePath` and makes `file` required on `upload_media`. It publishes
`confirm_change` only to clients that show change cards, and to those
`McpApps.WithCard` adds the card's URI to the `_meta` of the four card tools,
as `ui.resourceUri` and the flat `ui/resourceUri` older hosts read. Hidden tools and
arguments remain registered so direct calls still receive the normal read-only
or configuration error.

`Program.cs` sets `McpServerOptions.ServerInstructions` from
`Hosting/GrampsServerInstructions.cs` in both transports. The instructions
tell the client how the tools fit together and follow the same profile: no
write guidance in read-only mode, no `get_media_image` while media access is
disabled, and no `upload_media` without both media access and an upload
folder or upload host; the `upload_media` line names only the sources allowed.

### 1b. Resources (`Resources/`)

`GrampsResources.cs` exposes read-only reference payloads as MCP resources:
`gramps://input-guide`, `gramps://types`, `gramps://metadata`,
`gramps://name-settings`, `gramps://filter-rules` and
`gramps://filter-rules/{objectType}`. The filter rules come from Gramps Web's
`/api/filters/` and are formatted by `FilterRulesFormatter`; `Tools/FilterRules.cs`
checks the `rules` argument of `list_records` before the request and explains
the server's refusals.

`WithGrampsToolProfile` also registers the change card (`change_card`, see
[Change cards](#change-cards)) and leaves `ui://` resources out of
`resources/list`, which is for the assistant; MCP Apps hosts read the card by
the URI the tools name.

It also exposes opt-in binary media resources:
`gramps://media/{handle}/thumbnail/{size}` and
`gramps://media/{handle}/file`. These return `BlobResourceContents`, fetch
media metadata first, and enforce enabled/private/size safeguards before
returning bytes to the MCP client.

Gramps Web's own `/api/media/{handle}/thumbnail/{size}` endpoint always returns
AVIF, which MCP clients cannot display, so the server does not use it.
`MediaPreviewRenderer` builds thumbnails from `/api/media/{handle}/file`
with ImageSharp instead:

1. Reject non-image MIME types and image types ImageSharp cannot decode (AVIF,
   HEIC/HEIF, JPEG XL, SVG) before downloading the original.
2. Download the original up to 50 MiB, or `GRAMPS_MEDIA_MAX_BYTES` if larger,
   and identify it; images over 100 megapixels are rejected.
3. Decode only the first frame, scaling during decode when the long edge
   exceeds the requested size, then apply EXIF orientation and downscale to
   the size with Lanczos3. Images are never upscaled.
4. Copy the pixels into a new image so no EXIF, GPS, XMP, IPTC, ICC, or comment
   metadata reaches the encoder, then encode JPEG (quality 85), or PNG when any
   pixel is transparent.
5. Reject the result if it exceeds `GRAMPS_MEDIA_MAX_BYTES`.

Mode `file` returns the original unchanged. Images other than JPEG, PNG, GIF,
and WebP are returned as an embedded blob with a text hint, since clients only
display those four as image content.

For clients that cannot call MCP `resources/read`, the same payloads are also
available through the `GetReference` compatibility tool in `ReferenceTools.cs`.
Media bytes are mirrored through `get_media_image` for clients that consume MCP
tool content directly. It always returns `CallToolResult`: mode `thumbnail`
(default) contains image content, while mode `file` contains image, audio, or
embedded blob resource content depending on MIME type. Thumbnail size defaults
to 1568 pixels on the long edge, which keeps document scans legible for vision
models, and accepts 1 to 4096; an explicit size is rejected in file mode. Full MCP clients may also
use the unchanged `resources/read` URIs.

The MCP SDK discovers resources at startup via `WithResources<GrampsResources>()`.

### 1c. Prompts (`Prompts/`)

`GrampsPrompts.cs` exposes workflow templates as MCP prompts (`add-person`,
`research-person`, `add-family`, `find-connections`, `import-from-text`,
`change-link`, `cite-fact`, `audit-tree`).
Each prompt expands to a user-role chat message that guides an agent through
typical tool usage.

The MCP SDK discovers prompts at startup via `WithPrompts<GrampsPrompts>()`.

### 2. Client (`Client/`)

`GrampsApiClient` is the HTTP client with:
- JWT authentication (automatic token acquisition and refresh). When Gramps
  Web rejects the access token (HTTP 401, or 422 after its `SECRET_KEY`
  changed, both with a flask-jwt-extended `{"message": …}` body), the client
  replaces it through `GrampsAuthTokenProvider` and sends the request once
  more. Gramps Web checks the token before the endpoint runs, so writes are
  retried too; Gramps Web's own HTTP 422 validation errors are not
- a minimum server version: before its first request in the process the
  client reads `/api/metadata/` through the singleton `GrampsServerVersion`
  and refuses a server older than Gramps Web API 3.23 with
  `UnsupportedGrampsServerException`, which the call-tool filter returns as
  the tool's error. A supported version, or a server that reports none, is
  kept. A failed read lets the request through, so the request reports the
  server's error itself; it and an older version are read again on the next
  request, so updating Gramps Web needs no restart
- typed GET plus mutation POST/PUT/DELETE with `System.Text.Json`
- mutation response parsing in `PostMutationAsync`, which reads the new
  handle and Gramps ID from Gramps' change-array response through
  `GrampsMutationParser`; `PutMutationAsync` only checks the status, and
  `PostObjectsAsync` returns the change array of a `create_records` call
- read-only enforcement for mutation helpers (`PostMutationAsync`,
  `PostObjectsAsync`, `PutMutationAsync`, `DeleteAsync`) before authentication or request creation
- in-process write policy via singleton `MutationGate`: optional single-flight
  lock and minimum interval around the mutation HTTP send only (auth stays
  outside the write mutex). The gate does not cover other Gramps Web clients
  or MCP replicas.
- retryable mapping of SQLite `database is locked` (HTTP 500/503) and upstream
  429 onto clear mutation error messages
- `GrampsApiException.OutcomeUnknown` on a mutation answered with another 5xx,
  or sent without an answer (a lost connection, the 30-second timeout): the
  change may be saved all the same. It is not set when connecting failed, or
  for an error before the write, such as in authentication
- request/response logging with sensitive field redaction
- paged list support (`GetPagedListAsync<T>`)
- binary GET support for media tools and resources, with payload-free logging,
  a configured byte limit, caller cancellation and one 30-second deadline
  across lookup, authentication, any retry and the streamed response body
- media file upload (`PostMediaFileAsync`, `PutMediaFileAsync`) through the
  mutation gate, logging content type and length but never the bytes

`GrampsApiClientExtensions` adds null-on-404 helpers.
`ExtendedEntityEnrichment` refetches nested objects for `?extend=all` responses
where the API doesn't deeply populate references, one batch per object type.

`HandleResolver` resolves Gramps IDs (e.g. `I0001`, `F0023`, or a custom
format such as `S_ABC`) to opaque API handles via a list-endpoint query of the
type the parameter links; handle-shaped values skip the lookup. This lets
agents pass either handles or Gramps IDs to any tool parameter. Successful
resolutions are kept in the shared `HandleCache` for up to 10 minutes, keyed
by API URL, tree ID, type, and the case-sensitive Gramps ID. The process
keeps at most 1,024 handles and evicts the oldest insertion first.
Concurrent lookups of the same key share one request. The cache drops the
pending lookup when it finishes, including on a miss or an error.

`GrampsTypeVocabularies` keeps Gramps type vocabularies between tool calls.
One instance is registered as a singleton and passed to every
`GrampsApiClient`, which reads types through `GetDefaultTypesAsync` and
`GetCustomTypesAsync`. Default types come with the Gramps version and are kept
for the life of the process; custom types change when someone adds one in
Gramps and are read again after 10 minutes. Concurrent reads share one
request, and failed reads are not kept. A client constructed without an
instance, as in unit tests, gets its own.

`TypeCache` merges the default and custom vocabularies. Write tools use
`TypeCache.ResolveTypeAsync` (through `KnownTypes`, and `EventRoles` for the
event link roles of the person and family tools) to check type strings before
sending requests to the API, providing helpful error messages with suggestions
on typos. Besides type parameters, `KnownTypes` checks the types inside
structured arguments: name types and surname origins, attribute and URL types,
child link relations and repository link media types. The check ignores case and returns the vocabulary's spelling, which
the tools store, since Gramps matches type names case-sensitively. A value
missing from the cached vocabularies reads custom types again before it is
rejected, so a type just added in Gramps is accepted. `gramps://types` and
`get_reference(topic: "types")` read custom types each time.

Read-only MCP tool calls also open a `GrampsReadScope`. Within that call,
identical `GetAsync` requests (same client instance and exact path, including
query parameters) share one HTTP fetch, including concurrent requests. The
cache stores JSON text and deserializes a fresh DTO for each consumer, so
enrichment cannot mutate another consumer's data. Failed requests are removed
to allow retries. The scope is disposed at the end of the call; write tools,
binary downloads, paginated-list requests, and direct client calls outside an
MCP read scope retain their existing behavior. No entity data is shared across
calls or client instances; only Gramps ID resolutions (`HandleCache`), type
vocabularies, and the batch-filter support flag outlive a call.

`GrampsBatchFetch.GetByHandlesAsync` loads many objects of one type through the
list endpoint's `handles` filter (`GET /api/{type}/?handles=a,b`, Gramps Web
API 3.14+), 50 handles per request and up to 4 requests at a time, with the
same `profile` or `backlinks` arguments as a detail read. Place timelines,
`get_person_tree` generations, `get_relations` common ancestors, search hits
without a usable embedded object, and the events, citations, and media of an
extended person or family use it. A
server that answers HTTP 400 or 422, or returns objects that were not asked
for, is remembered per API URL and tree for the life of the process, and its
objects are fetched one per request, up to 4 at a time. Handles missing from a
filtered reply are treated as deleted.

Search formatting loads type-label categories only for the entity types in
the results, through `GrampsTypeVocabularies`, without changing vocabulary
order.

Search requests `profile=self`, so each hit's embedded `object` carries the
summary of its related objects: a person's name, birth, and death, a family's
partners, an event's place name, and a citation's source title. The summary
line is built from the hit alone when its handle matches and it contains the
fields that entity needs. Missing, partial, or incompatible objects are read
again in one `GetByHandlesAsync` batch per type with the same profile; a hit
the batch does not return is shown with "(error loading details)".
`list_records` requests the same profile for people, families, events, and
citations and formats rows with the same code. Result order follows the hits.

### 3. Models (`Models/`)

C# record/class DTOs matching the Gramps Web JSON schema.  Key aspects:
- `[JsonPropertyName("snake_case")]` maps to API field names
- custom `JsonConverter` attributes handle polymorphic wire shapes
  (string-or-object handles, wire-type objects, dates)
- `*Extended` classes add an `extended` property with resolved sub-entities

### 4. Serialization (`Serialization/`)

Custom `JsonConverter<T>` implementations that normalize the Gramps Web API's
inconsistencies:
- handle fields that may be strings or `{ref}` objects
- type fields as plain strings or `{_class, string}` objects
- date wire format ↔ flat `GrampsDate`
- note text as string or StyledText
- paged results as bare arrays or `{objects, total, page}`

`GrampsJson.Options` is the shared `JsonSerializerOptions` instance:
camelCase naming, case-insensitive read, skip unknown members, ignore nulls
on write, omit empty collections. `GrampsJson.UpdateOptions` is the same but
writes empty collections, so `PutMutationAsync` can clear a list.

### 5. Input (`Input/`)

`Flexible*` wrapper types let agents pass arguments in multiple formats:
- `FlexibleHandleList`: JSON array, single string, comma-separated, `{ref}` objects
- `FlexibleMediaLinkList`: the same, plus `{ref, region, attributes, citation_list, note_list}` objects for part of an image and the link's own attributes, citations and notes
- `FlexibleGrampsName`: full JSON or shorthand string notation
- `FlexibleAttributeList`: objects or `"Type: Value"` strings
- etc.

Each type has a `[JsonConverter]` that normalizes input into the canonical
model type and an `implicit operator` cast.

### 6. Requests (`Requests/`)

DTOs for the new records `create_records` posts.  Mirror the Gramps Web JSON
schema with `_class`, optional `handle`/`gramps_id`/`change`, and snake_case
naming. `GrampsRequestMapping` maps tool input to these DTOs. Update tools
do not use them for the whole body: `GrampsObjectPatch` (in `Tools/`) GETs
the stored JSON, changes only the supplied fields and PUTs it back, because
Gramps Web replaces the whole object on `PUT`.

### 7. Formatters (`Formatters/`)

Convert models into human-readable text for MCP tool responses.  Strategy:
- structured sections with headers (e.g., `PERSON`, `EVENTS`, `FAMILIES`)
- one-line summaries for list/search results
- a mark on private records: the card ends with `⚠ Private record`, and a line
  that names the record carries `⚠ private` (`GrampsValueFormatter.PrivateMark`)
- resolved type labels via `GrampsDefaultTypeLabels`
- kinship labels for ancestor/descendant trees
- indented JSON fallback for dynamic payloads (`JsonResponseFormatter`)
- `ResponseEnvelope` adds machine-readable YAML-like headers with type,
  handle, gramps_id, and action metadata to tool responses, plus suggested
  next-step hints after an upload; `update_place` adds the stored type,
  coordinates and enclosing places, so an argument the client dropped shows
  as a value that was not set
- `RecordHistoryFormatter` compares two stored versions of a record, for the
  record history and for the replies of the update tools. `UpdateReply` (in
  `Tools/`) saves the patched record and feeds it the `old` and `new` record
  of Gramps Web's answer to the `PUT`, so showing the change needs no further
  read of the record, only of the names it links to

### 8. Dates (`Dates/`)

- `AgentDateParser`: parses agent-friendly date strings (ISO, English months, year/ISO/mixed ranges,
  open-ended forms, From/To prefixes, estimated/calculated qualities, Gramps and GEDCOM abbreviations such as
  `abt.` and `bet. … and`, a trailing calendar and new year such as `(Julian, Mar25)`) into Gramps date requests;
  unrecognized input, dates that don't exist in their calendar, ranges that end before they start, and
  before/after/about on a range fail validation;
  `DateIntervalPreference` chooses span/From (places) vs range/After (events, citations, media) for ambiguous dashes
- `EnglishMonthNames`: English abbreviated/full month names the parser accepts
- `GrampsDateHelpers`: shared emptiness check for empty API date objects
- `GrampsCalendars`: Gramps calendar conversions to and from serial day numbers
- `GrampsDateSortVal`: computes Gramps `sortval` for every calendar and new year, and the date check from Gramps
  `Date.set`
- `TimelineDateFilter`: turns the `get_timeline` `dates` filter into Gregorian `y/m/d` bounds for Gramps Web and the
  same bounds as serial days for place timelines; approximate dates fail validation

## Error handling

```
GrampsApiException          →  McpToolErrors.ToMcpException()  →  McpException
(HTTP errors from API)         (catch in each tool method)        (isError=true in MCP)
SQLite lock / HTTP 429         rewritten retryable message         same isError path
on mutations
Write without a clear          OutcomeUnknown: the hint to check  same isError path
answer (5xx, timeout)          get_recent_changes is added

Validation errors           →  McpToolErrors.ValidationError() →  McpException
(bad input from agent)

Argument errors             →  ToolArgumentValidator           →  McpException
(unknown or missing names,     (call-tool filter, input schema)
values of the wrong type)

Converter errors            →  JsonInputException              →  McpException
(unknown field in a name       (thrown by the argument converter,
object, and the like)           message kept by call-tool filter)
```

All tool methods follow the same pattern: `try { ... } catch (Exception ex) { throw McpToolErrors.ToMcpException(ex); }`.
Argument binding happens before the tool method runs, and the SDK reports its failures as a
bare "An error occurred invoking", so `McpToolProfileExtensions` checks arguments in a
call-tool filter: an unknown name (with a suggestion such as `extended` for `extend`), a
missing required argument, or a value of the wrong type returns the tool's parameter list.
The same filter turns a JSON number sent for a string parameter into its text before binding,
so a year-only date such as `1877` works without quotes. An `update_*` call with no field to
change besides `handle` and `linkMode` is refused, since clients drop unknown arguments before
the server sees them and the update would otherwise save the record unchanged. Empty link lists
count as no field unless `linkMode` is `replace`, the only mode in which `[]` clears a list.
An argument converter that knows what is wrong with a value, such as an unknown field in a name
object, throws `JsonInputException`; the filter returns its message and where the value is
(`At attributes.`, `At people[0].primaryName.` in `create_records`). The SDK binds each argument
on its own, so the exception's path starts at the argument's value; `ToolArgumentLocator` finds
the argument by binding the call's arguments again with the tool method's parameter types.

## Deployment

### Local development

`./run-local-server.sh` runs the server from source against demo.grampsweb.org
with HTTP transport on `127.0.0.1:8080`; see
[Local development](DEVELOPER_GUIDE.md#local-development).

### Docker

```bash
docker build -t gramps-web-mcp .
```

The Dockerfile uses multi-stage build (SDK → ASP.NET runtime on Ubuntu
Chiseled) and defaults to HTTP transport on port 8080. The runtime image has no
shell or package manager, so its `HEALTHCHECK` runs the server's own
`--health-check` option instead of curl. [Installation](INSTALLATION.md#docker)
shows how to run the image, with a refresh token or in read-only mode.

### CI

- **GitHub Actions** (`.github/workflows/ci.yml`): build and test on pushes
  and pull requests to `main`/`master`, and fail when a NuGet package,
  transitive ones included, has a known vulnerability. The test step measures
  code coverage of the unit tests; `scripts/coverage-summary.py` puts the
  server's line and branch coverage by folder on the job's summary page and
  fails the job when line coverage drops below the minimum set in the
  workflow. The `windows-tests` job runs the unit tests on Windows, where
  replies end their lines with CRLF and where the release files are packed
  too. The `integration-tests` job runs `GrampsWeb.Mcp.IntegrationTests`
  against the pinned Gramps Web image. The `tool-definitions` job runs
  Glama's TDQS lint of the tool definitions (`scripts/lint-tools.sh`). CI also
  runs every Monday, so an advisory for a package already in use shows up
  without a commit.
- **Dependabot** (`.github/dependabot.yml`): weekly pull requests that update
  NuGet packages, GitHub Actions, the Gramps Web image of the integration
  tests and `mcp-tdqs`.
- **GitHub Actions** (`.github/workflows/docker.yml`): on pushes to
  `main`/`master`, `v*` tags, or manual dispatch, test, then build and publish
  the Docker image to `ghcr.io/scormave/gramps-web-mcp` (`:latest` from the
  default branch, `:x.y.z` from a tag) with a build provenance attestation.
- **GitHub Actions** (`.github/workflows/release-assets.yml`): on `v*` tags,
  pack the Claude Desktop MCPB bundles and the plain server binaries for five
  platforms and attach them to the GitHub Release with their checksums, all
  with a build provenance attestation. The same binaries go to npm, and then
  `server.json` to the MCP Registry.
- **GitHub Actions** (`.github/workflows/pages.yml`): deploy `site/` to GitHub
  Pages when it changes on `main`.
- **Gitea Actions** (`.gitea/workflows/docker.yml`): builds and publishes the
  Docker image to a private Gitea container registry.

## Testing strategy

- **Contract tests** (`Contract/`): verify that C# DTOs match the OpenAPI spec
  (`openapi.json`; four legacy extended schemas use `apispec.yaml`).
  `swagger-dto-map.json` defines the mapping; run with
  `[Trait("Category","Contract")]`.
- **Unit tests** (`UnitTests/`): cover serialization, date parsing, formatters,
  flexible input types, mutation parsing.
- **Integration tests** (`IntegrationTests/`): end-to-end formatter tests with
  realistic JSON fixtures, plus in-process MCP server tests on ASP.NET Core
  `TestServer` with a stubbed Gramps Web API (API key auth, argument checks,
  per-call read cache, confirmation dialogs over stateless and stateful
  HTTP) and a DI test of the User-Agent sent to Gramps Web.
- **Fixtures** (`Fixtures/`): JSON files representing actual API responses for
  deserialization tests.
- **Gramps Web integration tests** (`GrampsWeb.Mcp.IntegrationTests`, a
  separate project): Testcontainers starts one Gramps Web container per run,
  the server runs in-process on `TestServer`, and the tests call tools,
  resources and prompts through the MCP SDK client. They check what fixtures
  cannot: how Gramps Web stores and returns what the tools send (dates, links,
  child order, media files), its validation and backlink errors, and the token
  handling against its real JWT errors. They run only with
  `GRAMPS_INTEGRATION_TESTS=true` and Docker; see the
  [developer guide](DEVELOPER_GUIDE.md#integration-tests).

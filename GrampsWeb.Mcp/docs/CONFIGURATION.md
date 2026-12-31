# Configuration

The server reads every setting from an environment variable: `-e` options of
`docker run`, the `.env` file of
[Docker Compose](INSTALLATION.md#gramps-web--mcp-docker-compose), the `env`
object of a [client entry](CLIENTS.md), or the setup form of the
[Claude Desktop extension](INSTALLATION.md#claude-desktop-mcpb-extension).
The Default column gives the value a variable takes when it is unset, and the
one the extension's setup form starts with where that differs.

## Gramps connection

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_API_URL` | Base URL of your Gramps Web instance, starting with `http://` or `https://` (no trailing slash) | — |
| `GRAMPS_USERNAME` | Gramps Web user the server works as; [its role](AI_SAFETY.md#choose-the-account) decides what agents can see and change | — |
| `GRAMPS_PASSWORD` | Password of that user | — |
| `GRAMPS_REFRESH_TOKEN` | Used instead of the user name and password; see [Refresh token instead of a password](#refresh-token-instead-of-a-password) | — |
| `GRAMPS_TREE_ID` | Tree ID of the intended tree: **Settings → System Information** in Gramps Web, or the exact `database.id` from `GET /api/metadata/` | — |

- An address without `http://` or `https://`, such as `gramps.example.com`,
  stops the server at startup with a configuration error.
- Before each write, the server checks the tree selected by the Gramps Web
  credentials. A different or unverifiable ID blocks the write. On a mismatch
  the tool reports both IDs and `GET /health` returns HTTP 503. Read tools
  can still access the tree selected by the credentials.
- The check reads `GET /api/metadata/` once per access token, which Gramps
  Web replaces every 15 minutes by default. The health check and the API
  version lookup share that response, so most writes send no extra
  request.
- On a mismatch, the startup log and the blocked write report the
  `database.id` that the server returned.

All outgoing requests to Gramps Web, including authentication, media downloads,
and health checks, automatically identify this application with
`User-Agent: gramps-web-mcp/<version> (+https://github.com/Scormave/gramps-web-mcp)`.
The version comes from the application build; no configuration is required.

## Refresh token instead of a password

If Gramps Web has password login turned off (`OIDC_DISABLE_LOCAL_AUTH=true`),
set `GRAMPS_REFRESH_TOKEN` and leave `GRAMPS_USERNAME` and `GRAMPS_PASSWORD`
unset. The server exchanges it for access tokens at `/api/token/refresh/`.

Get one while password login is still on:

```bash
curl -s -X POST https://gramps.example.com/api/token/ \
  -H 'Content-Type: application/json' \
  -d '{"username":"mcp","password":"..."}' | jq -r .refresh_token
```

Gramps Web refresh tokens do not expire. Treat it like a password. Deleting
the user or rotating the Gramps Web secret key invalidates it.

## Runtime mode

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_READ_ONLY` | `true` publishes only read tools and blocks direct create, update, and delete calls | `false` (the Claude Desktop extension: `true`) |
| `GRAMPS_MUTATION_SERIALIZE` | Runs create/update/delete HTTP calls one at a time in this process, and protects the complete read/modify/write sequence of update tools against other such calls | `true` |
| `GRAMPS_MUTATION_MIN_INTERVAL_MS` | Minimum pause between mutation HTTP calls, in milliseconds | `0` (the Claude Desktop extension: `250`) |

- `GRAMPS_READ_ONLY` accepts `true` or `1` for read-only access and `false`
  or `0` for read-write access. Letter case and surrounding whitespace are
  ignored. An unset or blank value uses the server default (`false`). Any other
  value stops the server at startup with a configuration error.
- Write serialization and the optional interval protect typical Gramps Web
  SQLite trees from agent write bursts.
- The write gate is **in-process only**. It does not coordinate across multiple
  MCP replicas, the Gramps Web UI, or other API clients.
- SQLite deployments that still see `database is locked` on sequential edits
  should set `GRAMPS_MUTATION_MIN_INTERVAL_MS=250` or `500`.
- On SQLite lock errors or upstream HTTP 429, mutation tools return a retryable
  MCP error with a short backoff hint instead of a generic 500.
- When Gramps Web answers a write with another server error, or does not answer
  within 30 seconds, the error says that the change may have been saved and to
  look at `get_recent_changes` before calling again.
- Set `GRAMPS_MUTATION_SERIALIZE=false` when Gramps Web uses PostgreSQL and you
  want parallel writes.

## Tagging new records

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_CREATED_TAG` | Name of a tag to put on every record created through the server, such as `MCP` | empty: no tag |

With the tag you can list in Gramps what was entered through the server, check
it, and take the tag off the records you have checked.

- `create_records` puts it on every new record except tags, next to the tags
  the call gives, and `upload_media` on every new media record. The `update_*`
  tools never add it, and a file the tree already stores keeps its tags.
- A tag of that name is used in any letter case. When the tree has none, the
  server creates it with the first record, in a transaction of its own:
  undoing the record leaves the tag in the tree and on other records.
- In a change card nothing is written before the user presses Save, the tag
  included; the card says that the records will get it.
- After renaming the tag in Gramps, change the setting too, or the server
  creates a tag under the old name with the next record.
- Merging a tagged record into an older one puts the tag on the record kept,
  as with every other tag.

## Confirming changes

In a client that shows
[MCP Apps](https://modelcontextprotocol.io/extensions/apps/overview) cards,
`create_records`, `delete_records`, `merge_records` and `undo_change` show the
change in a card in the chat and make it only when the user presses Save,
Delete, Merge or Undo there; Cancel changes nothing. In the card of
`create_records` the user may also untick records and correct names and texts
before saving. The model gets `action: pending` and cannot make the change on
its own: the card makes it through `confirm_change`, or, where the client does
not let cards call tools, posts a chat message with a one-time token for the
model to pass on. See [Change cards](TOOL_CATALOG.md#change-cards).

In other clients, `delete_records`, `merge_records` and `undo_change` ask the
user to confirm in a dialog before they change the tree, when the client
supports
[MCP elicitation](https://modelcontextprotocol.io/specification/2025-11-25/client/elicitation).
The dialog names the records to delete, or both records of a merge, or lists
what the undo will change, and the user ticks a box and accepts to go ahead.
Declining, closing the dialog or accepting without the tick changes nothing.
Dry runs and refusals show no card and do not ask, and `create_records` saves
at once.

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_CONFIRMATION` | `when-supported` shows change cards to clients that show MCP Apps cards, asks clients that support elicitation, and runs as before in the others; `required` does the same but refuses deletes, merges and undos in clients that can neither show a card nor show the dialog; `off` shows no card and never asks, so `create_records` saves at once and the other three change the tree without a dialog | `when-supported` |
| `GRAMPS_CARD_LANGUAGE` | Language of the change cards: `auto` for the language of the app that shows the card, or `en`, `de`, `es`, `fr`, `pt-BR` or `ru` | `auto` |
| `GRAMPS_REQUIRE_USER_INTERACTION` | `true` publishes `delete_records`, `merge_records` and `undo_change` with the `anthropic/requiresUserInteraction` tool metadata, so clients that honour it ask their own permission on every call; `false` leaves the metadata out, and the client's permission settings decide. Clients that show change cards never get it, since the user confirms in the card | `true` |

- `GRAMPS_CONFIRMATION` also accepts `true` or `1` for `when-supported` and
  `false` or `0` for `off`. The Claude Desktop extension passes these from
  its **Confirm changes** switch, which is on by default. Any other value
  stops the server at startup with a configuration error.
- With `GRAMPS_CARD_LANGUAGE=auto` a card takes the language its app names,
  or else the browser's, and is in English when it lacks that language. Set
  the variable when the app runs in another language than you want the cards
  in. The language chosen in Gramps Web cannot be used: Gramps Web keeps it in
  the browser only. The language's name works too, in English or in the
  language itself, such as `German` or `Deutsch`, and a regional code such as
  `de-AT` or `pt` picks the variant the card has. A language the card lacks
  stops the server at startup with a configuration error. Record titles, dates
  and event types, and the server's replies, are not translated.
- Stateless Streamable HTTP (`MCP_STATELESS=true`, the default) cannot send
  requests to the client, so it never asks, not even clients that declare
  elicitation: `when-supported` makes the change as in clients without
  elicitation, and `required` refuses every delete, merge and undo there
  that no card shows, with a reply that names `MCP_STATELESS`. Set
  `MCP_STATELESS=false` to confirm over HTTP, with or without `MCP_API_KEY`;
  stdio and legacy SSE keep a session and can ask.
- Stateless HTTP keeps no session either, so the server knows that a client
  shows cards only when the client declares its capabilities with every
  request, as MCP protocol 2026-07-28 does. Clients on an earlier protocol
  version get cards over stdio, legacy SSE and HTTP with
  `MCP_STATELESS=false`. A card's token is not tied to a session, since some
  clients open one per call.
- A token works once and expires 30 minutes after the card. The server keeps
  at most 50 changes waiting for an answer and forgets them when it restarts;
  a card after that returns `status: gone` and changes nothing. A delete,
  merge or undo reads the records again when the user confirms and is refused
  when they changed while the card was open.
- For 24 hours the server also keeps the replies to the last 50 used tokens. A
  client that does not keep a card's state, such as Open WebUI, shows the card
  with its buttons again after a page reload: pressing one then changes nothing
  and brings back how the change ended.
- The Code tab of the Claude desktop app shows the card but does not let it
  call tools: Save, Delete, Merge or Undo posts a chat message with the token,
  and the model calls `confirm_change` with it.
- Some clients declare elicitation but decline every dialog at once without
  showing it, such as the Code tab of the Claude desktop app. The server
  takes a decline with no answer that comes back within 250 ms as a dialog
  the user never saw: `when-supported` then makes the change as in clients
  without elicitation, where the client's own permission prompt and the
  confirmation in chat are the checks, and `required` refuses it
  (`action: not_confirmed`). A slower decline, an accept without the box and
  a closed dialog change nothing as before. The server logs a warning the
  first time a client declines this way.
- Claude Code shows the first three lines of the question and the number of
  lines left out. Those lines name both records of a merge and the first
  records of a delete or an undo. Space ticks the box; Accept with the box
  still at `No` changes nothing.
- All three tools also carry the `anthropic/requiresUserInteraction` tool
  metadata, whatever `GRAMPS_CONFIRMATION` says, except in clients that show
  change cards. Clients that honour it, such as Claude Code, ask their own
  permission first, so the user may confirm twice; `off` keeps only the
  client's prompt.
- Claude Code asks for a tool with that metadata
  [on every call](https://code.claude.com/docs/en/mcp#require-approval-for-a-specific-tool),
  in every permission mode but `dontAsk`, which refuses the call instead, and
  no allow rule skips the prompt. `GRAMPS_REQUIRE_USER_INTERACTION=false`
  leaves the metadata out, for an operator who wants the client's own
  permission settings to decide, such as on a tree with one trusted user. The
  three tools are then asked about like any other write tool. Only `true` or
  `false` (or `1` or `0`) is accepted, so a mistyped value stops the server
  instead of removing the prompt, and the server logs at startup that the
  metadata is off.
- With the metadata off, a user can still have Claude Code ask before any one
  of the three tools. An
  [ask rule](https://code.claude.com/docs/en/permissions#manage-permissions)
  in its settings, such as `"ask": ["mcp__<server>__delete_records"]` with the
  name the server has in the client's configuration, asks on every call in
  every permission mode but `dontAsk`, which refuses the call instead, and the
  user can remove it again.
- For no prompt at all, both settings matter. Over stdio, which keeps a
  session, Claude Code supports elicitation and shows the server's own dialog
  as well, so set `GRAMPS_CONFIRMATION=off` along with
  `GRAMPS_REQUIRE_USER_INTERACTION=false`. Over stateless Streamable HTTP
  that dialog never runs, and the Code tab of the Claude desktop app
  declines it without showing it. `off` also turns the change cards off, for
  runs with no one to press the card's button.
- The tool call with a dialog lasts until the user answers. If the client
  cancels the call first, nothing changes. A tool that shows a card replies at
  once, and the change waits for the card.
- The server logs once per client whether it shows cards and whether it asks.

See the [tool catalog](TOOL_CATALOG.md#confirmation-dialogs)
for the dialog and the replies, and [Change cards](TOOL_CATALOG.md#change-cards)
for the card.

## Media file access

Media byte tools/resources are disabled by default. `get_records` with
`objectType: "media"` remains
available for metadata without enabling file downloads.
When disabled, `get_media_image` is omitted from
`tools/list`; direct calls by a client that already knows its name return a
configuration error without downloading bytes. The same setting switches
[uploads](#media-upload) on and off.

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_MEDIA_RESOURCES_ENABLED` | Enables binary media tools/resources for thumbnails and full files, and uploads | `false` |
| `GRAMPS_MEDIA_MAX_BYTES` | Maximum bytes returned by `get_media_image` or any media resource | `5242880` |
| `GRAMPS_MEDIA_ALLOW_PRIVATE` | Allows bytes for Gramps media records marked private | `false` |

Prefer `get_media_image(mode: "thumbnail")` or `gramps://media/{handle}/thumbnail/{size}` for AI
analysis. Full files can be large and sensitive, carry their original metadata,
and are still subject to the size and private-record checks.

Media reads have one 30-second deadline from the initial lookup through the
last byte of the file. Cancelling the MCP request also stops the download.

`GRAMPS_MEDIA_MAX_BYTES` limits what is returned to the client. To render a
thumbnail, the server downloads the original from Gramps Web into memory, up to
50 MiB or `GRAMPS_MEDIA_MAX_BYTES`, whichever is larger, and up to 100
megapixels; only the preview is returned.

`GRAMPS_MEDIA_ALLOWED_MIME_TYPES` is no longer used. Remove it from your
configuration; the server ignores it and logs a warning at startup if it is set.

## Media upload

`upload_media` uploads a photo, document scan or PDF and shows it on the
records named in `attachTo`; `update_media` replaces a record's file. The file
comes from one of two sources:

- `filePath`, a file in a folder on the server listed in
  `GRAMPS_MEDIA_UPLOAD_DIRS`. Only files inside those folders can be read,
  symbolic links included. In Docker, mount the folder into the container and
  set the path as seen inside it.
- `file`, a file the user attached in the chat. Clients that support file
  arguments, such as ChatGPT, pass it as a temporary download link because
  the tools name `file` in their `openai/fileParams` metadata. The server
  downloads it only from the hosts in `GRAMPS_MEDIA_UPLOAD_HOSTS` and their
  subdomains, over HTTPS, redirects included, and connects only to public
  addresses. If a link is refused, the error names its host; add that host
  when it is the chat client's file host. For ChatGPT, where it is
  confirmed to work on the web, set
  `oaiusercontent.com,oaisdmntpr*.blob.core.windows.net`: ChatGPT serves
  attached files from regional Azure storage hosts, such as
  `oaisdmntprnortheu.blob.core.windows.net`, that change from one file to
  the next.

Uploading needs media file access (`GRAMPS_MEDIA_RESOURCES_ENABLED=true`) and
at least one of the two settings; until then, `upload_media` is hidden, and
`tools/list` shows only the source arguments the server allows. Only JPEG, PNG,
GIF, WebP, TIFF, BMP and PDF files are uploaded, judged by content. A file the
tree already stores is reused, not uploaded twice.

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_MEDIA_UPLOAD_DIRS` | Absolute folders, separated by `:` (`;` on Windows), that `upload_media` and `update_media` may upload from; a leading `~` or `${HOME}` stands for the home folder | unset (the Claude Desktop extension: `~/Downloads`) |
| `GRAMPS_MEDIA_UPLOAD_HOSTS` | Host names, separated by commas, that files attached in the chat may be downloaded from; each also allows its subdomains, and a leading `*.` is ignored. The first label may hold one `*`, matched within that label only, such as `oaisdmntpr*.blob.core.windows.net`; the rest must name a domain with a dot. Only host names are accepted: no scheme, path, port or IP address | unset (off) |
| `GRAMPS_MEDIA_UPLOAD_MAX_BYTES` | Largest file `upload_media` or `update_media` uploads | `52428800` |

## Transports

| Variable | Description | Default |
|----------|-------------|---------|
| `MCP_TRANSPORT` | `stdio`: JSON-RPC over stdin/stdout, for local clients. `http`: Streamable HTTP at `MCP_PATH`. `sse`: legacy MCP SSE, `GET {MCP_PATH}/sse` and `POST {MCP_PATH}/message`; stateful, for older clients only | `stdio` (the Docker image: `http`) |
| `ASPNETCORE_URLS` | Listen URLs for HTTP/SSE, such as `http://127.0.0.1:8080` | `http://localhost:5000` (the Docker image: `http://0.0.0.0:8080`) |
| `MCP_PATH` | URL prefix for MCP endpoints | `/mcp` |
| `MCP_STATELESS` | Stateless mode for Streamable HTTP | `true` |
| `MCP_ENABLE_LEGACY_SSE` | Expose legacy `/sse` with `http` transport | `false` |
| `MCP_API_KEY` | Shared secret for HTTP/SSE transport (comma-separated for rotation; min 16 characters); see [HTTP authentication](#http-authentication) | — |
| `MCP_ALLOWED_ORIGINS` | Browser origins allowed to call HTTP/SSE endpoints, comma-separated; requests from other origins get 403; see [Browser origins](#browser-origins) | — |

With `http`, responses stream over SSE; the
[Streamable HTTP spec](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports#streamable-http)
has the protocol details.

## HTTP authentication

When `MCP_API_KEY` is set, all MCP HTTP/SSE endpoints require the key on every
request. `GET /health` stays anonymous for Docker and load-balancer probes.

Generate a key:

```bash
openssl rand -base64 32
```

With `MCP_STATELESS=false`, a session belongs to the key that opened it, and
a request with another key from the list is refused with 403. A client whose
key was rotated out starts a new session with its new key.

Without a key, the server still starts (backward compatible). If the listen
address is not loopback-only, a warning is logged recommending that you set
`MCP_API_KEY`, use a reverse proxy with its own authentication, or bind to
`127.0.0.1` for local use only.

Inside Docker, `ASPNETCORE_URLS` is typically `http://0.0.0.0:8080`, so the
warning appears even when the host publishes the port on `127.0.0.1` only.
That is expected when external access is already restricted.

## Browser origins

Browsers send an `Origin` header with their requests, and the server refuses
with 403 every request whose origin is not listed in `MCP_ALLOWED_ORIGINS`.
This keeps a web page on another site from calling tools with the server's
Gramps credentials, also through DNS rebinding, which works even when the
server listens on `127.0.0.1` only. MCP clients outside a browser, such as
Claude Desktop, Claude Code and SDK clients, send no `Origin` and need no
setting. For a browser-based MCP client you trust, list its origin:

```bash
MCP_ALLOWED_ORIGINS=https://app.example.com
```

[SECURITY.md](../../SECURITY.md) also describes the optional `AllowedHosts` check of
the `Host` header.

## Logging

| Variable | Description | Default |
|----------|-------------|---------|
| `GRAMPS_LOG_LEVEL` | Log level for the server's own messages: `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical`, `None` (case-insensitive); an unknown value means `Information` | `Information` |

Logs go to stderr. Claude Desktop saves them to a local file
(`~/Library/Logs/Claude/mcp-server-Gramps Web MCP.log` on macOS).

At `Information`, each Gramps API call is logged as its method, path (without
the query string), status, duration, and body length; media downloads log the
content type and length instead of the body length. Request and response
bodies and full URLs hold genealogy data (names, dates, search terms), so they
are logged only at `Debug` or `Trace`. Fields that look like credentials are
redacted even then. Use `Debug` only while troubleshooting, and delete the log
file afterwards.

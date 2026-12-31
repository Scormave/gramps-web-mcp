# Developer Guide

Practical guide for extending the gramps-web-mcp server with new features.

## Quick start

```bash
# Prerequisites: .NET 10 SDK

# Run locally against the Gramps demo server
./run-local-server.sh

# Run tests
dotnet test

# Run the integration tests against a Gramps Web container (needs Docker)
GRAMPS_INTEGRATION_TESTS=true dotnet test GrampsWeb.Mcp.IntegrationTests
```

The server starts on `http://127.0.0.1:8080` (HTTP transport) and connects
to `demo.grampsweb.org`.

## Project conventions

### Naming

- **Tool methods**: PascalCase static methods (e.g. `GetRecords`, `CreateRecords`).
  The MCP SDK derives the wire name from the method name (→ `get_records`,
  `create_records`).
- **Models**: `Gramps` prefix (e.g. `GrampsPerson`, `GrampsEvent`).
- **Request DTOs**: `Create*Request` (bodies of new records; update tools use
  their nested types).
- **Formatters**: `*Formatter` static classes.
- **Converters**: `*JsonConverter` or `*Codec`.

### Tool method signature

```csharp
[McpServerTool(Title = "Get person", ReadOnly = true, Destructive = false)]
[Description("What it does. What it returns. When to use a sibling tool instead. Duplicates, partial failure, bad input.")]
public static async Task<string> ToolName(
    [Description("Handle or Gramps ID. " + ToolDescriptionFragments.HandleDiscovery)]
    string handle,
    [Description("...")] int param2 = defaultValue,
    GrampsApiClient client = null!)  // injected by host
{
    try
    {
        // 1. Resolve Gramps ID → handle (if applicable)
        var resolved = await HandleResolver.ResolveToHandleAsync(handle, client, "people");
        // 2. Validate input (use KnownTypes.ResolveAsync for type strings)
        // 3. Call client
        // 4. Format and return (use NotFoundHelper for 404s)
    }
    catch (Exception ex)
    {
        throw McpToolErrors.ToMcpException(ex);
    }
}
```

Key rules:
- Tools return `Task<string>` — always formatted text, never raw JSON.
- Binary payloads belong in MCP resources, not tools. Media files use
  `BlobResourceContents` from `Resources/GrampsResources.cs`.
- Exception: `GetMediaImage` returns `CallToolResult` with typed content:
  image for thumbnails (rendered by `Resources/MediaPreviewRenderer.cs`) and
  JPEG, PNG, GIF, or WebP files, audio for audio MIME types, and
  `EmbeddedResourceBlock` with `BlobResourceContents` for other types. Other
  image types, such as TIFF, add a text hint pointing to thumbnail mode.
- Media preview tests generate images with ImageSharp (`UnitTests/TestImages.cs`)
  instead of committing binary fixtures.
- `GrampsApiClient client` is the **last** parameter, injected by the MCP host.
- Every tool wraps its body in `try/catch` and rethrows via `McpToolErrors`.
- `[Description]` states what the tool does, what it returns, which sibling
  tool to use instead and when, prerequisites, and what happens on duplicates,
  partial failure, or bad input. Leave read-only vs write to the
  `ReadOnly`/`Destructive`/`Idempotent` annotations; do not prefix
  "Read-only:" or "(write)".
  Each parameter description says what the value is, its format or allowed
  values, and the default.
- Use constants from `ToolDescriptionFragments` for consistent documentation.
- Handle parameters should accept both handles and Gramps IDs — use
  `HandleResolver.ResolveToHandleAsync` with the collection the parameter
  links (`"people"`), so IDs in custom formats resolve too.
- For not-found responses, use `NotFoundHelper.NotFoundMessage` to provide
  contextual hints.

### Error handling

- API errors → `GrampsApiException` → `McpToolErrors.ToMcpException()` → `McpException`
- SQLite lock / HTTP 429 on mutations → rewritten retryable `GrampsApiException` message, then the same mapping
- Another 5xx, a lost connection or a timeout on mutations → `GrampsApiException.OutcomeUnknown`;
  `ToMcpException()` adds the hint to check `get_recent_changes`. A tool that words such an error itself
  must not say that nothing was saved
- Input validation → `McpToolErrors.ValidationError(message)` → `McpException`
- Argument names and JSON types are checked against the input schema by
  `Hosting/ToolArgumentValidator.cs` before the tool runs; tools need no checks of their own
  for unknown or missing arguments
- Never let raw exceptions escape a tool method.

### Formatting

- Tools usually return **human-readable text**, not JSON. Media byte tools are the
  exception and return typed MCP content blocks (image, audio, or embedded resource).
- Use dedicated `*Formatter` static classes.
- `GrampsDefaultTypeLabels` resolves wire type keys to display labels.
- `GrampsValueFormatter` handles atomic values (names, dates).
- For dynamic/unknown payloads, use `JsonResponseFormatter.FormatDynamic()`.

---

## How to add a new tool

### Step 1: Identify the API endpoint

Check the current Gramps Web API schema (`openapi.json`) and update
`API_INVENTORY.md` with the new endpoint. Refresh the schema wholesale from
the generated upstream endpoint when needed.

### Step 2: Create/update model

If the endpoint returns a new entity type:
1. Add a model class in `Models/` with `[JsonPropertyName]` attributes.
2. If any fields have polymorphic wire shapes, add a custom `JsonConverter`
   in `Serialization/`.
3. Update contract test mapping in `GrampsWeb.Mcp.Tests/Contract/swagger-dto-map.json`.

### Step 3: Add API client method (if needed)

Most tools use the generic `client.GetAsync<T>()`,
`client.PostMutationAsync(path, body, grampsClass)`,
`client.PutMutationAsync(path, body)` etc.  Only add new client methods if you need special request/response handling.
Use `GetBytesAsync(path, maxBytes)` for binary responses so payload bytes are
not logged or converted through text. To read several objects of one type, use
`client.GetByHandlesAsync<T>(collection, handles, handleOf, query)` instead of
one `GetAsync` per handle; it batches with the `handles` filter and falls back
on older servers.

### Step 4: Add formatter

Create a `*Formatter.cs` in `Formatters/` with static methods that take model
objects and return formatted strings. End the card of a private record with the
line `⚠ Private record`, and add the type to `SearchFormatter.IsPrivate`, which
marks the lines that name the record.

### Step 5: Implement the tool

1. Add a new `[McpServerTool]` method in the appropriate `*Tools.cs` file,
   or create a new file if it's a new domain (add `[McpServerToolType]` to
   the class).
2. Follow the standard method signature pattern.
3. Set `Title`, `ReadOnly`, `Destructive`, and `OpenWorld = false` on
   `[McpServerTool]` for Claude Connectors Directory compliance
   (`readOnlyHint` / `destructiveHint` / `openWorldHint`). `Destructive` is
   false only when the tool can only add (creates); a tool that overwrites or
   removes anything (updates, delete) sets it to true. A write tool also
   sets `Idempotent`: true when repeating the same call changes nothing more
   (updates, delete), false when it adds again (creates, appended text).
   `ToolAnnotationTests` lists the expected value for each write tool.
4. For write tools, include appropriate `ToolDescriptionFragments` constants
   in the `[Description]`.
5. For write tools, create a request DTO in `Requests/` if needed.
6. For write tools with type parameters, add server-side validation via
   `value = await KnownTypes.ResolveAsync(value, "category_name", client)`,
   which also returns the type in its known spelling. Check names, attributes,
   URLs, child links and repository links with the `KnownTypes.Check…Async`
   methods, before `client.BeginUpdateAsync()` on update tools.
7. For handle parameters, use `HandleResolver.ResolveToHandleAsync` with the
   collection the parameter links, so agents can pass either handles or
   Gramps IDs in any format.
8. For not-found cases, return `NotFoundHelper.NotFoundMessage(type, id)`.
9. If the tool changes how an agent should work through the tree, update
   `Hosting/GrampsServerInstructions.cs`; name a write tool only in its
   `Writing` section, so read-only mode does not mention it.

### Step 6: Add tests

- **Unit test** for the formatter in `GrampsWeb.Mcp.Tests/UnitTests/`.
- **Fixture file** in `GrampsWeb.Mcp.Tests/Fixtures/` with realistic API response JSON.
- **Contract test mapping** if new models were added.
- **Documentation**: `ToolSurfaceDocumentationTests` fails until
  `TOOL_CATALOG.md` documents the tool in its class's section with the
  right R/C/U/D letter, the summary table and profile counts add it, and
  `README.md`, `docs/README.md`, the MCPB manifest and `site/index.html`
  give the new "up to N tools". It also fails when the server instructions
  of a profile name a tool that profile hides.
- **Integration test** in `GrampsWeb.Mcp.IntegrationTests/` when the tool
  depends on what Gramps Web does with the request: how it stores a value,
  what it validates, what it returns. See [Integration tests](#integration-tests).

---

## How to add a new Gramps entity type

Full checklist for adding support for a completely new entity type
(e.g., if Gramps Web adds a new object type in the future):

1. **Model** → `Models/Gramps{Entity}.cs`
2. **Extended model** (if `?extend=all` is supported) →
   `Models/Gramps{Entity}Extended.cs`
3. **Request DTO** → `Requests/Create{Entity}Request.cs`
4. **Formatter** → `Formatters/{Entity}Formatter.cs`
5. **Tools** → `Tools/{Entity}Tools.cs` with:
   - `Read{Entity}Async` (internal read dispatcher)
   - `Update{Entity}` where supported, and a `{Entity}Record` in
     `Input/BatchRecords.cs` with a list parameter on
     `RecordBatchTools.CreateRecords` to create it
   - add the entity to `ObjectTools.cs` when it supports generic reads or deletion
6. **Search support** → update `SearchFormatter.cs` and
   `SearchTools.ListRecords` if the new type should appear in listings.
7. **Contract mapping** → update `swagger-dto-map.json`
8. **API inventory** → update `API_INVENTORY.md`
9. **Tests** → fixture JSON + unit tests + contract mapping

---

## How to add a Flexible* input type

When you want agents to pass data in free-form text as well as structured JSON:

1. Create `Input/Flexible{Thing}.cs`:
   ```csharp
   [JsonConverter(typeof(Flexible{Thing}JsonConverter))]
   public class Flexible{Thing}
   {
       public const string DescriptionHint = "...";
       internal {TargetType} Value { get; }
       public static implicit operator {TargetType}(Flexible{Thing} f) => f.Value;
   }
   ```
2. Create `Serialization/Flexible{Thing}JsonConverter.cs` that parses
   string, array, or object input into the target type.
3. Use `Flexible{Thing}` as the parameter type in tool methods.
4. Add unit tests in `GrampsWeb.Mcp.Tests/UnitTests/Flexible{Thing}Tests.cs`.
5. Update the structured field guidance payload in `Resources/GrampsResources.cs`
   and keep the `GetReference` compatibility tool in `Tools/ReferenceTools.cs` aligned.

---

## Change card texts

The texts of the [change card](ARCHITECTURE.md#change-cards) are in
`Resources/CardLanguages`, one JSON file per language, named by its language
code. `en.json` is the original; a correction to a translation is an edit of
its file alone.

- `{n}`, `{title}` and the other placeholders stay as they are, as do
  `confirm_change`, `token:` and `GRAMPS_CONFIRMATION=off`, which the assistant
  acts on. A text that starts or ends with a space joins another one.
- A text with a number may have one form per plural category of the language,
  such as `one`, `few`, `many` and `other`, or a single text for all.
- Take the names of records and fields from the translation of Gramps, so the
  card and Gramps Web agree.
- The two buttons of a card need different labels, and the texts that name a
  button use its label.

To add a language, copy `en.json` to `<code>.json` and translate it. Its
`names` are not shown: they are what `GRAMPS_CARD_LANGUAGE` accepts besides the
code, the English name first, then the language's own, also without accents.
The build embeds the file, and both the card and the setting then know the
language. Add its plural categories to `CardLanguagesTests`, which checks all
of the above, and the language to the lists that test names.

---

## Multi-step workflows

There are no composite tools. Each write tool changes one record, so a failed
step never leaves a half-done change behind, and every record goes through the
same checks (known types, dates, place lookup by handle). Describe a workflow
that needs several calls, such as finding the places, creating the events and
then the person, in an MCP prompt in `Prompts/GrampsPrompts.cs` and in the
next-step hints of `Formatters/ResponseEnvelope.cs`.

---

## How to handle new API wire quirks

The Gramps Web API sometimes changes field shapes between versions.
The approach is:

1. **Never fail on unexpected shapes** — use `UnmappedMemberHandling.Skip`.
2. **Create a custom converter** that handles all known shapes
   (string, object, array) and normalizes to one CLR type.
3. **Add fixture JSON** for each known shape variant.
4. **Add deserialization tests** covering all variants.

Example pattern (string-or-object field):
```csharp
public class MyFieldConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, ...)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString();
        if (reader.TokenType == JsonTokenType.StartObject)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            return doc.RootElement.GetProperty("string").GetString();
        }
        reader.Skip();
        return null;
    }
}
```

---

## Testing

### Run all tests

```bash
dotnet test
```

### Run contract tests only

```bash
dotnet test --filter "Category=Contract"
```

### Contract tests explained

Contract tests ensure C# DTOs stay in sync with the OpenAPI spec:

1. `openapi.json` (repo root) is the current generated Gramps Web OpenAPI 3
   snapshot. The older `apispec.yaml` is used only for four missing
   `*Extended` schemas.
2. `swagger-dto-map.json` maps API schema definitions → C# model types
   and their `[JsonPropertyName]` fields.
3. `DtoSwaggerSyncTests` loads both and verifies every mapped property
   exists with the correct JSON name.

**When to update `swagger-dto-map.json`:**
- Adding a new model class
- Adding new `[JsonPropertyName]` properties to an existing model
- Changing JSON property names

### Fixture files

JSON files in `GrampsWeb.Mcp.Tests/Fixtures/` represent real API responses. They serve as
regression tests for deserialization. When the API changes shape, update or
add fixtures to document the new format.

### Integration tests

`GrampsWeb.Mcp.IntegrationTests` runs the tools against a real Gramps Web
server. Testcontainers starts one Gramps Web container for the whole run, with
an empty tree whose owner the fixture creates through Gramps Web's first-run
route. The MCP server runs in-process on ASP.NET Core `TestServer`, and the
tests call tools, resources and prompts through the MCP SDK client, the same
JSON-RPC path a real client takes.

```bash
GRAMPS_INTEGRATION_TESTS=true dotnet test GrampsWeb.Mcp.IntegrationTests
```

- They need Docker: Docker Desktop, Colima, or a `DOCKER_HOST`. Without
  `GRAMPS_INTEGRATION_TESTS=true` (or `1`) they are skipped, so a plain
  `dotnet test` needs neither Docker nor a network.
- The image is the `FROM` line of
  `GrampsWeb.Mcp.IntegrationTests/grampsweb.Dockerfile`. Nothing builds that
  file; Dependabot proposes each new Gramps Web release there, and the pull
  request's CI runs the tests against it. `GRAMPS_WEB_IMAGE` overrides the
  image for one run, for example to try the next release early:

  ```bash
  GRAMPS_INTEGRATION_TESTS=true GRAMPS_WEB_IMAGE=ghcr.io/gramps-project/grampsweb:latest \
    dotnet test GrampsWeb.Mcp.IntegrationTests
  ```

- All tests share one container and one tree. Each test creates its own
  records with random names from `TestNames` and never counts records it did
  not create, so the order of tests does not matter.
- Mark a test `[IntegrationFact]` or `[IntegrationTheory]` and put its class
  in `[Collection(GrampsWebCollection.Name)]`; the fixture's `Session` is the
  shared server, signed in as the owner. `McpSession.CreateAsync` returns the
  new record's handle and Gramps ID, `CallAsync` fails the test on a tool
  error, and `CallErrorAsync` expects one.
- To test another configuration, start a server of its own with
  `gramps.StartSessionAsync(gramps.Config with { … })` and dispose it with
  `await using`. `gramps.CreateAccountAsync(role)` returns the configuration of
  a new account with that role, such as 0 for a Guest. `upload_media` and
  `update_media` read files that `gramps.WriteUpload` puts in the upload folder.
- Gramps Web lets a client call its token routes once a second.
  `TokenRoutePacer` spaces those calls across all servers in the run and
  records them, so a test can check how a server signed in.

---

## Update semantics for write tools

### Omit vs empty

This is a critical distinction for update tools:

| What agent does | Effect |
|----------------|--------|
| **Omits parameter** | Field is unchanged (keeps current value) |
| **Passes `[]` (empty array)** | **Clears** all items of that kind (link lists: only with `linkMode: "replace"`) |
| **Passes `null`** | Same as omit (ignored) |

This is documented in tool descriptions via `ToolDescriptionFragments.UpdateSemantics`,
`LinkListOnUpdate` and `ReplacedListOnUpdate`.

### Link list modes

Every update tool takes `linkMode` (`add`, the default; `remove`; `replace`),
checked by `Tools/LinkUpdates.cs` and applied by `GrampsObjectPatch.ApplyLinks`
to every link list supplied in the call (handles of citations, notes, media,
tags, events, children, and so on):

- `add`: appends handles not linked yet; a link already stored takes the fields
  the call sends for it and gains the citations, notes and attributes it lacks.
  A bare event or child handle (`BareHandle`) leaves a stored link as it is.
- `remove`: drops links whose handle was supplied.
- `replace`: the supplied list replaces the current one; `[]` clears it. A link
  that stays keeps its stored fields unless the call sends new ones.

With `add` or `remove`, `[]` changes nothing, and `ToolArgumentValidator`
refuses an update whose only arguments are empty link lists. Names,
attributes, addresses, and URLs always use replacement.

### Read-modify-write pattern

Update tools follow this pattern:
1. Validate `linkMode` and take `using var lease = await client.BeginUpdateAsync()`;
   while the mutation gate is enabled (`GRAMPS_MUTATION_SERIALIZE=true` or a
   nonzero `GRAMPS_MUTATION_MIN_INTERVAL_MS`), it keeps other updates in this
   process from interleaving with the sequence
2. `GrampsObjectPatch.LoadAsync` GETs the stored object as raw JSON together
   with its ETag
3. Change only the keys the agent passed: `Set` for values (null keeps the
   stored one), `SetOrRemove` for values an empty argument removes,
   `ApplyHandles` / `ApplyMediaLinks` / `ApplyRefs` for link lists (through
   `ApplyLinks`), `ReplaceAttributes` for attributes
4. `SaveAsync` PUTs the patched object back with the original strong ETag
   in `If-Match`. HTTP 412 ends the attempt. With a pre-3.26 API or no
   strong ETag, `PutMutationAsync` rereads the object inside the write gate
   and checks its JSON against the original before sending the PUT.
   It returns the record before and after, taken from Gramps Web's answer
5. `UpdateReply.SaveAsync` calls step 4 and formats the reply: the header and
   each changed field before and after. The record is saved by then, so names
   that cannot be read must leave bare handles, never an error. A tool that
   saves more than once, such as `update_media`, collects the changes and calls
   `UpdateReply.FormatAsync`

When a request accepts gzip, which a proxy or CDN in front of Gramps Web may
add, Gramps Web compresses a response of 500 bytes or more and appends the
content coding to its ETag (`"HASH:gzip"`). Its PUT compares `If-Match` with
the bare hash, so `GetObjectForUpdateAsync` drops that suffix
(`WithoutContentCoding`), the same way Gramps Web reads `If-None-Match`.

Gramps Web API 3.26 checks `If-Match` before opening its database transaction.
Two overlapping PUTs can therefore pass the same precondition. Atomic
conflict detection across clients requires a check inside the server's write
transaction.

Gramps Web replaces the whole object on `PUT`, so the body must carry every
field the agent did not change, including the ones the typed models skip.
Never rebuild an update body from a typed model or a create request DTO. In
replace mode, a supplied reference whose handle matches a stored one is laid
over that entry, so its privacy, citations, notes and crop stay; attributes
with the same type and value keep their stored entry the same way.

---

## Date handling

### Agent → Gramps

`AgentDateParser` converts free-text dates into `DateRequest` objects (used by
events, citations, media, place enclosure, and place names):

- ISO dates: `2024-03-15`, `2024-03`, `2024`
- English months: `1 Jul 1919`, `5 July 1944`, `Jul 1919` (abbreviated or full; optional comma before year)
- Slash/dot triplets: `15/03/2024` (order controlled by `DateComponentOrder`; rejected under default `Iso`)
- Modifiers: `about 1950`, `before 1 Apr 1920`, `after 2000`, `circa 1850`
- Qualities before the date: `estimated 1850`, `calculated about 1930-08` → Gramps quality 1 / 2
- Gramps and GEDCOM abbreviations, any case: `bef.`, `aft.`, `abt.`, `c.`, `ca.`, `around`, `est.`, `calc.`,
  `cal.`, `bet. A and B`
- Explicit open span: `from 1991`, `to 1917`, `from 5 Jul 1944` → Gramps From (7) / To (8)
- Closed dashes (`1800-1850`, `1914-08-31-1924-01-26`, mixed `1703-1914-08-31`, English `1 Oct 1929-5 Jul 1944`):
  default **span** (5); events/citations/media pass **range** (4) via `DateIntervalPreference`
- Open dashes (`1991-`, `-1722`, `5 Jul 1944-`): default **From/To** (7/8); with Range preference → After/Before (2/1)
- `between A and B` → always range (4); `from A to B` → always span (5)
- Before, after, or about in front of a range, span, open-ended date, or another modifier → **validation error**
  (`about between 1850 and 1860`, `about 1850-`): Gramps keeps one modifier per date. A quality is fine:
  `estimated between 1850 and 1860`.
- A range or span that ends before it starts → **validation error** (`between 1860 and 1850`). The ends are
  compared to the precision both have (`between 1850-05 and 1850` passes); with a new year, dates from the new
  year day on open the written year.
- Unrecognized input → **validation error** (agents never create text-only modifier-6 dates). Existing tree text dates still format on read.
- A calendar and new-year suffix at the end, as Gramps writes it: `1856-07-20 (Julian)`,
  `between 1850 and 1860 (Julian)`, `1735-03-10 (Julian, Mar25)`, `1735-03-10 (Mar25)` (Gregorian).
  All Gramps calendars are accepted (Gregorian, Julian, Hebrew, French Republican, Persian, Islamic,
  Swedish), with new years Mar1, Mar25, and Sep1 for Gregorian, Julian, and Swedish dates. The numbers
  are kept as written. Hebrew, French Republican, Persian, and Islamic dates take numeric months only
  (Hebrew and French Republican have 13); French Republican years may have one or two digits.
- A date that doesn't exist in its calendar → **validation error**: `1900-02-29` (the message suggests
  `(Julian)`), `1856-02-30`, Adar II in a common Hebrew year. So is a range or span
  with a new year that starts on or after the new year day, which Gramps can't store.
  `GrampsDateSortVal.PassesGrampsDateCheck` ports the round trip in Gramps `Date.set`.

`DateComponentOrder` enum controls ambiguous date parsing:
- `Iso` — hyphenated ISO only for full dates (default)
- `DayMonthYear` — DD/MM/YYYY
- `MonthDayYear` — MM/DD/YYYY

`DateIntervalPreference` controls only ambiguous dashes (places default to Span;
events, citations, and media use Range).

### Gramps → Agent

`GrampsValueFormatter.FormatDate` writes dates as Gramps Web does in its
default ISO format, so cards agree with the dates the server formats in
profiles (timelines, `search`, trees): `1856-08-01`, `estimated about 1930-08`,
`between 1850 and 1860`, a dual-dated year as `1735/6`, and a non-Gregorian
calendar or new-year day as a suffix (`1856-07-20 (Julian)`). The parser takes
this output back, except dual years and B.C.E. dates.

`EnglishMonthNames` is the abbreviated/full month table the parser accepts.

`GrampsDateHelpers.IsEmpty` detects empty/zero date objects from the API so
mappers and formatters can omit them instead of emitting blank `[]` brackets.

### Gramps → Wire

`DateRequestJsonConverter` serializes `DateRequest` into Gramps wire format
(`dateval`, `datespan`, `daterange` arrays).

`GrampsDateJsonConverter` + `GrampsDateWireCodec` deserialize wire dates
into `GrampsDate` model.

### Sort values

`GrampsDateSortVal` computes Gramps `sortval` (the serial day number) from date
components, as Gramps `Date.set` does: it is sent with every date write and used
for chronological ordering in timelines. `GrampsCalendars` ports the Gramps
calendar conversions (`gramps.gen.lib.gcalendar`) to and from serial day numbers.
A dual-dated year sorts as Julian, and a date on or after a March or September
new year day sorts with the previous year, as in Gramps.

### Timeline filter

`TimelineDateFilter` turns the `get_timeline` `dates` parameter into the
Gregorian `y/m/d-y/m/d`, `y/m/d-`, or `-y/m/d` bounds Gramps Web takes, and the
same bounds as serial days for place timelines, which MCP filters itself. It
parses with `AgentDateParser` and the Span preference: a year or month covers
all its days, from and to include the date, before and after leave it out, and
a date in another calendar is converted to Gregorian. The Gramps Web `y/m/d`
form is rewritten as ISO first, so older calls keep working. Approximate dates
and a new year on a year or month alone are rejected, since the bounds must be
exact.

---

## Extended entity enrichment

When `?extend=all` is used, the API fills first-level linked objects but
does **not** deeply resolve nested references (e.g., citation → source,
event → place).

`ExtendedEntityEnrichment` refetches these with `GetByHandlesAsync`, one batch
per type, and keeps the rows the API sent when a request fails:
- Citations without a source: refetch with `extend=all` to get source info
- Events with a place handle but no place: refetch with `extend=place` to get
  place details
- Media: fetch by handle when `extended.media` is empty but `media_list` has handles

This is applied automatically by `PersonTools.ReadPersonAsync` and
`FamilyTools.ReadFamilyAsync` when `get_records` is called with `extended: true`.

---

## Deployment notes

### Docker

The `Dockerfile` uses multi-stage build:
1. **Build stage**: SDK 10.0 on Ubuntu 24.04 (Noble), restore + publish
2. **Runtime stage**: ASP.NET Core 10.0 on Ubuntu 24.04 (Noble) Chiseled, runs as
   non-root user; `LICENSE` and `THIRD-PARTY-NOTICES.txt` are copied next to the
   server. Chiseled images hold only the runtime and its libraries: there is no
   shell, package manager or curl, and globalization runs in invariant mode
   (no ICU), so culture-sensitive comparisons are ordinal

Default environment in the image:
- `MCP_TRANSPORT=http`
- `ASPNETCORE_URLS=http://0.0.0.0:8080`
- `MCP_PATH=/mcp`

`GET /health` returns a minimal status payload for liveness/readiness checks.
The image's `HEALTHCHECK` runs `dotnet /app/GrampsWeb.Mcp.dll --health-check`
(`Hosting/HealthCheckCommand.cs`): it requests `/health` on the first http
address of `ASPNETCORE_URLS`, with wildcard hosts replaced by `localhost`, and
exits with 0 on success and 1 otherwise. In stdio mode it reports `skipped`
and exits with 0.

### npm package

`npm/` holds the source of the `gramps-web-mcp` package, which starts the server
with `npx`, without Docker.

- `npm/launcher.js` finds the binary in the package of the platform, such as
  `@scormave/gramps-web-mcp-darwin-arm64`, and starts it with the client's own
  stdin and stdout. npm installs only the platform package that fits, because
  they are optional dependencies with `os` and `cpu` set; no install script
  runs.
- `scripts/pack-npm.py` makes all six packages in `dist/npm` from the binary
  archives of a release, checks them against `SHA256SUMS` when it is there, and
  sets the version, which `npm/package.json` keeps at `0.0.0`.
- `scripts/publish-npm.sh` publishes them from the release assets workflow: the
  packages with the binaries first, and `gramps-web-mcp` once npm serves those.
- The license is the server's own, AGPL-3.0-or-later. Each package with the
  binary carries `LICENSE` and `THIRD-PARTY-NOTICES.txt`.

To try it on one computer:

```bash
./scripts/pack-release.sh osx-arm64
python3 scripts/pack-npm.py dist --only osx-arm64
python3 scripts/smoke-test.py npm dist/npm
```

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
  `scripts/lint-tools.sh`: Glama's TDQS lint (`mcp-tdqs`, pinned with its
  dependencies in `scripts/tdqs/package-lock.json`) of every tool as a client
  lists it, which fails on any error or warning, such as a parameter without a
  description. It also runs `scripts/test-change-card.mjs`, which opens the
  change card the way an app does, in every language, with a stand-in for the
  browser's page, and `scripts/test-npm-package.mjs`, which tries the launcher
  of the [npm package](#npm-package) with a stand-in for the server. CI also runs every Monday, so an advisory for a package already
  in use shows up without a commit.
- **Dependabot** (`.github/dependabot.yml`): weekly pull requests that update
  NuGet packages, GitHub Actions, the Gramps Web image of the integration
  tests and `mcp-tdqs`.
- **GitHub Actions** (`.github/workflows/docker.yml`): test, smoke-test the
  amd64 image, then publish the Docker image to
  `ghcr.io/scormave/gramps-web-mcp` on pushes to `main`/`master` (`:latest`),
  `v*` tags (`:x.y.z`), or manual dispatch, and attest it with
  `actions/attest` (build provenance, kept by GitHub only).
- **GitHub Actions** (`.github/workflows/release-assets.yml`): on `v*` tags,
  pack MCPB bundles and plain binary archives for five platforms, smoke-test
  the `linux-x64` and `osx-arm64` ones, attest them and `SHA256SUMS`, and
  attach all of them to the GitHub Release. It also packs the
  [npm packages](#npm-package), smoke-tests them on Linux and Windows, publishes
  them to npm and then publishes `server.json` to the MCP Registry, which names
  both the image and the npm version. A manual dispatch on a branch packs and
  smoke-tests without a release or attestation.
- **GitHub Actions** (`.github/workflows/pages.yml`): deploy `site/` to GitHub
  Pages when it changes on `main`.
- **GitHub Actions** (`.github/workflows/license-key.yml`): every Monday, open
  an issue when the Six Labors license key is due for renewal (see below).
- **GitHub Actions** (`.github/workflows/image-scan.yml`): every Monday, scan
  the published images of the latest release and `latest` with Trivy, upload
  the results to code scanning, and fail when an Ubuntu package or .NET
  library in them has a HIGH or CRITICAL vulnerability with a fix (see
  [RELEASING.md](RELEASING.md#image-scan-findings)). The Trivy action is
  pinned to a commit SHA, not a tag.
- **Gitea Actions** (`.gitea/workflows/docker.yml`): build and publish the
  Docker image to a private Gitea container registry.
- On `v*` tags, `docker.yml`, `release-assets.yml` and the Gitea workflow
  first run `scripts/check-release-version.sh`, which fails unless the tag
  matches the csproj `<Version>` and a dated `CHANGELOG.md` section;
  `ReleaseVersionTests` keeps `server.json`, the changelog links and the
  `pack-release.sh` examples on that version (see
  [RELEASING.md](RELEASING.md)).
- `scripts/smoke-test.py` (Python 3.9+, standard library only) is the smoke
  test of both release workflows. It starts the built server against a
  stand-in for Gramps Web on `127.0.0.1` and runs MCP over it: `initialize`
  with the expected version, the tool, prompt and resource lists, and a
  `get_reference` call that reads the stand-in's metadata. Pull request
  checks do not run it; `ReleaseVersionTests` checks that the stand-in
  reports a Gramps Web version the server accepts. In `image` mode it
  runs the image over HTTP, with the API key, origin check and `HEALTHCHECK`
  command, and over stdio; in `mcpb` mode it starts the bundle's binary from
  its `manifest.json` with the default `user_config` values passed literally,
  as Claude Desktop does; in `archive` mode it unpacks a binary archive and
  starts the binary with only the Gramps settings in its environment. Run it
  locally the same way (see
  [RELEASING.md](RELEASING.md#local-verification)).

### Six Labors license key

ImageSharp 4 checks for a Six Labors license key before it compiles
`GrampsWeb.Mcp`. The free community key committed as
`GrampsWeb.Mcp/sixlabors.lic` covers the `GrampsWeb.Mcp` and
`GrampsWeb.Mcp.Tests` assemblies, and every build finds it on its own: local
builds, CI, the Docker build stage and `scripts/pack-release.sh`. Without it a
Release build fails with "No Six Labors license found" and a Debug build only
warns. `GrampsWeb.Mcp.IntegrationTests` uses ImageSharp only through
`GrampsWeb.Mcp`, so the key needs no entry for it; referencing ImageSharp there
directly would. The key expires; [RELEASING.md](RELEASING.md#six-labors-license-key)
describes the reminders and how to renew it.

### Local development

`run-local-server.sh` sets up environment variables for the Gramps demo
server and runs the project via `dotnet run`.

For stdio transport (e.g., Claude Desktop):
```bash
export MCP_TRANSPORT=stdio
dotnet run --project GrampsWeb.Mcp/GrampsWeb.Mcp.csproj
```

---

## File map: where to find things

| I need to... | Look in... |
|--------------|-----------|
| Add/modify a tool | `Tools/{Entity}Tools.cs` |
| Add/modify an MCP resource | `Resources/GrampsResources.cs` |
| Decide whether a client gets change cards; card tool metadata | `Tools/McpApps.cs` |
| Change the change card's look or buttons | `Resources/ChangeCard.html` |
| Change the change card's texts or add a language | `Resources/CardLanguages/*.json` ([how](#change-card-texts)) |
| Store and confirm changes waiting in a card (`confirm_change`) | `Tools/ChangeCardTools.cs` |
| Share waiting changes with other copies of a stdio server | `Tools/PendingChangeShare.cs` |
| Describe the records a change card shows | `Tools/RecordCard.cs` |
| Untick records and correct texts in the `create_records` card | `Tools/RecordChoices.cs` + `Input/CardEdit.cs` |
| Add a multi-step workflow | `Prompts/GrampsPrompts.cs` |
| Resolve Gramps ID → handle | `Client/HandleResolver.cs` |
| Load many objects by handle | `Client/GrampsBatchFetch.cs` |
| Validate type strings server-side | `Client/TypeCache.cs` |
| Return helpful not-found messages | `Tools/NotFoundHelper.cs` |
| Add structured metadata to responses | `Formatters/ResponseEnvelope.cs` |
| Add a model for an API response | `Models/Gramps{Entity}.cs` |
| Handle a new wire format quirk | `Serialization/` (new converter) |
| Format tool output | `Formatters/{Entity}Formatter.cs` |
| Add agent-friendly input parsing | `Input/Flexible{Thing}.cs` + `Serialization/Flexible{Thing}JsonConverter.cs` |
| Build request DTOs (create bodies, nested update values) | `Requests/Create{Entity}Request.cs` |
| Add shared tool description text | `Tools/ToolDescriptionFragments.cs` |
| Map tool input to create request DTOs | `Requests/GrampsRequestMapping.cs` |
| Patch stored JSON in update tools | `Tools/GrampsObjectPatch.cs` |
| Save an update and show what changed | `Tools/UpdateReply.cs` |
| Name a field in the update replies | `Formatters/RecordHistoryFormatter.cs` (`PlainFieldNames`) |
| Configure API connection | `Config/GrampsConfig.cs` (env vars) |
| Configure media resource safeguards | `Config/GrampsConfig.cs` (`GRAMPS_MEDIA_*`) |
| Configure transport | `Config/McpTransportConfig.cs` (env vars) |
| Configure HTTP auth | `Config/McpAuthConfig.cs` + `Auth/` |
| Add or replace a NuGet package | `GrampsWeb.Mcp.csproj` + `THIRD-PARTY-NOTICES.txt` |
| Add a test fixture | `GrampsWeb.Mcp.Tests/Fixtures/{name}.json` |
| Update contract mapping | `GrampsWeb.Mcp.Tests/Contract/swagger-dto-map.json` |
| Test a tool against a real Gramps Web | `GrampsWeb.Mcp.IntegrationTests/{Area}Tests.cs` |
| Change the Gramps Web version of the integration tests | `GrampsWeb.Mcp.IntegrationTests/grampsweb.Dockerfile` |
| Parse dates from agent input | `Dates/AgentDateParser.cs` |
| Date interval preference (span vs range) | `Dates/DateIntervalPreference.cs` |
| English month names (parse) | `Dates/EnglishMonthNames.cs` |
| Detect empty Gramps dates | `Dates/GrampsDateHelpers.cs` |
| Parse gender/confidence enums | `Tools/Parsing/` |
| Look up default type labels | `Formatters/GrampsDefaultTypeLabels.cs` |
| Handle extended entity enrichment | `Client/ExtendedEntityEnrichment.cs` |

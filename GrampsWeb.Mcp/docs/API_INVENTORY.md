# Gramps Web API call inventory (DTO mapping)

Call sites are under `GrampsWeb.Mcp/Tools/`, `GrampsWeb.Mcp/Formatters/`, `GrampsWeb.Mcp/Resources/`, `GrampsWeb.Mcp/Health/`, and `GrampsWeb.Mcp/Client/` (`GrampsApiClient`, `GrampsAuthTokenProvider`, `HandleResolver`, `GrampsBatchFetch`, `ExtendedEntityEnrichment`). Paginated browsing of each `GET /api/{type}/` list is exposed only via MCP `list_records` (and `search`), which formats rows through `SearchFormatter` (shared with search results).

**Current OpenAPI spec:** repo-root `openapi.json` is a verbatim snapshot of
the generated [Gramps Web demo schema](https://demo.grampsweb.org/api/openapi.json),
API 3.22.1 (OpenAPI 3.0.3), retrieved 2026-10-01. Refresh it wholesale from
the live endpoint after verifying the reported API version. The upstream
[static Swagger UI](https://gramps-project.github.io/gramps-web-api/) still
serves the older Swagger 2.0 API 3.7.2 schema, retained here as `apispec.yaml`
for four legacy `*Extended` definitions omitted by the generated schema.

**Contract checks:** `dotnet test` compares mapped DTO JSON names against
`components.schemas` in `openapi.json`. Only `PersonExtended`,
`FamilyExtended`, `EventExtended`, and `CitationExtended` fall back to
`apispec.yaml`. The enforced mapping is
`GrampsWeb.Mcp.Tests/Contract/swagger-dto-map.json`; update it when adding
typed API surfaces. Structural checks do not prove runtime response shapes or
endpoint behavior.

**Read-only mode:** when `GRAMPS_READ_ONLY=true` is set,
`PostMutationAsync`, `PutMutationAsync`, and `DeleteAsync` block tree mutations
before sending HTTP requests. Authentication POSTs (`/api/token/` and
`/api/token/refresh/`) and binary media GETs are still allowed because they do
not mutate tree data. When writes are allowed, those three helpers also go
through `MutationGate` (`GRAMPS_MUTATION_SERIALIZE`,
`GRAMPS_MUTATION_MIN_INTERVAL_MS`) around the HTTP send only.

**Media catalog:** when `GRAMPS_MEDIA_RESOURCES_ENABLED=false`, the
`get_media_image` MCP tool is omitted from `tools/list`. Its binary API routes and
MCP resources remain disabled by the same setting; metadata remains readable.

**Names:** reads whose replies name people (person, family and event-participant
profiles, person and family timelines) add `name_format=%t %f %y %m %o %s`,
URL-encoded (`GrampsNameFormat`) and written `name_format=…` below, so those
names read as `GrampsValueFormatter.FormatName` builds them from stored names:
given name first, a patronymic before the surname. Without it Gramps Web uses
the tree's default format, "Surname, Given Suffix" unless set up otherwise.
`/api/search/` rejects the parameter (422).

| HTTP path pattern | Response / body type | Model / notes |
|-------------------|----------------------|----------------|
| `GET /api/search/?query=…&page=…&pagesize=…&profile=self` | Paged array | `GrampsPagedResult<GrampsSearchHit>` via `GetPagedListAsync<T>`; `pagesize` is clamped to 1–100 and the total comes from `X-Total-Count`. Each hit's `object` carries the event or citation `profile` used for its summary line; the endpoint does not take `name_format`, so people and families are read again by handle (below) for their names |
| `GET /api/{type}/` (list) | Paged or bare array | `GrampsPagedResult<T>` via `GetPagedListAsync<T>` + `GrampsPagedResultParser`; `list_records` sends `page`, `pagesize` (1–100), and optional `gramps_id`, `rules`, and `sort`, and adds `profile=self` for events and citations and `profile=self&name_format=…` for people and families. `rules` is the filter JSON that `FilterRules.Build` normalizes, with the GOQL expression of `query` and, for a citation `sourceHandle`, `source_handle == '…'` added as `MatchesQuery` rules (`FilterRules.WithMatchesQuery`); `gramps_id` is not combined with them. API 3.26 removed the `gql` argument (422 `query: gql: Unknown field`); `list_records` no longer sends it. An invalid GOQL expression returns 422 `Invalid MatchesQuery expression` with the reason under `error.messages` at the rule's path, which `list_records` passes on. An unknown rule name returns a bare 404, a rule that fails or a filter that breaks the schema 422, an unsupported namespace bridge or nesting deeper than 5 levels 400 |
| `GET /api/{type}/?gramps_id=…&pagesize=1` | Paged or bare array | `HandleResolver` lookup behind every Gramps ID argument, in the collection the argument links (never `tags`); only an item whose `gramps_id` equals the ID counts, and the handle is cached for up to 10 minutes in `HandleCache` |
| `GET /api/people/{handle}` | Person | `GrampsPerson` (`primary_name`, `alternate_names`) |
| `GET /api/people/{handle}?profile=self&name_format=…` | Person | `GrampsPerson`; `Profile.NameDisplay` heads the `get_records` card |
| `GET /api/people/{handle}?extend=all&profile=families&name_format=…` | Person extended | `GrampsPersonExtended`; `Profile` (`GrampsPersonProfile`) heads the card with `NameDisplay` and names parents, spouses, and children for `get_records` |
| `GET /api/{type}/?handles=h1,h2&page=1&pagesize=N` | Array | `T[]` via `GrampsBatchFetch.GetByHandlesAsync` (API 3.14+; up to 50 handles per request, 4 requests at a time; a single handle uses `GET /api/{type}/{h}`; a 400/422 or a reply with objects that were not asked for switches that API URL and tree to per-handle reads for the life of the process) |
| `GET /api/citations/?handles=…&extend=all`, `GET /api/events/?handles=…&extend=place`, `GET /api/media/?handles=…` | Arrays | `ExtendedEntityEnrichment` refills citations, event places, and media of an extended person or family, one batch per type |
| `GET /api/{type}/?handles=…` (`&profile=self` for events and citations, `&profile=self&name_format=…` for people and families) | Arrays | `LinkedObjectLabels` names the linked objects of every card for `get_records` that is not extended, and the backlinks of an event, place, source, citation, repository, note, or media card, as in `search` rows: one batch per type, up to 200 objects per type |
| `GET /api/people/{h}?profile=self&name_format=…` (+ `&backlinks=true` when an ancestor root lists no parent family), then `GET /api/people/?handles=…&profile=self&name_format=…[&backlinks=true]` + `GET /api/families/?handles=…` | Derived | `PersonTree` (the root and `PersonTreeRow[]`) for `get_person_tree`: the root, then one batch of each per generation (no `/people/{h}/ancestors` or `/descendants` in OpenAPI) |
| `GET /api/people/?rules={RegExpName…}&keys=…&profile=families&name_format=…&page=1&pagesize=…` | Paged array | `GrampsPerson[]` in the duplicate check of `create_records` (`DuplicatePeople`): one request with a word-bounded surname-stem rule and a given-name rule, Python regular expressions built from the folded name |
| `GET /api/people/?keys=handle,gramps_id,gender,primary_name,alternate_names,parent_family_list,family_list,profile&profile=self&name_format=…&page=…&pagesize=500` | Paged array | `GrampsPerson[]` for `find_duplicates` (`DuplicateTools`). The tool scans up to 20,000 candidates. With `person`, it also reads `GET /api/people/{handle}` with the same keys, profile and `name_format`. Parents come from the people's `family_list`. |
| `GET /api/people/{handle}/timeline` | Array | `GrampsTimelineEntry[]` (query: `event_classes`, `relatives`, `relative_event_classes`, `dates`, always `discard_empty=false` and `name_format`; `dates` is converted from any date the date parser takes to Gregorian `y/m/d-y/m/d`, `y/m/d-`, or `-y/m/d`; without `dates`, `first=false&last=false`, because Gramps' fuzzy matching of an imprecise first event drops relatives' events) |
| `GET /api/relations/{handle1}/{handle2}`, `.../all` | Object, array | `GrampsRelationship`, `GrampsRelationshipItem[]` (closest first); both people and the common ancestors are read with `profile=self&name_format=…` |
| `GET /api/families/{handle}` | Family | `GrampsFamily` |
| `GET /api/families/{handle}?profile=self,events&name_format=…` | Family | `GrampsFamily.Profile` (`GrampsFamilyProfile`): members and events by name for `get_records` |
| `GET /api/families/{handle}?extend=all` | Family extended | `GrampsFamilyExtended` |
| `GET /api/families/{h}/timeline` | Array | `GrampsTimelineEntry[]` (query: `event_classes`, `dates`, always `discard_empty=false` and `name_format`) |
| `GET /api/places/{h}?backlinks=true` + `GET /api/events/?handles=…&profile=participants&name_format=…` | Derived | `GrampsTimelineEntry[]` (MCP synthesizes; no `/places/{h}/timeline` in OpenAPI) |
| `GET /api/events/?handles=…&profile=participants&name_format=…` | Array | `GrampsEvent.Profile.Participants`: the others in the events a person takes part in under a role other than Primary, for person timelines (`OtherParticipants`) and extended people |
| `GET /api/events/{handle}` | Event | `GrampsEvent` |
| `GET /api/events/{handle}?backlinks=true` + `GET /api/people/{h}` per participant | Event card | Participants by name for `get_records` on an event |
| `GET /api/places/{handle}` | Place | `GrampsPlace` |
| `GET /api/places/{handle}?profile=self` | Place | `GrampsPlace.Profile` (`GrampsPlaceProfile`): enclosing places by name for `get_records` |
| `GET /api/sources/{handle}` | Source | `GrampsSource` |
| `GET /api/citations/{handle}` | Citation | `GrampsCitation` |
| `GET /api/repositories/{handle}` | Repository | `GrampsRepository` |
| `GET /api/notes/{handle}` | Note | `GrampsNote` |
| `GET /api/media/{handle}` | Media | `GrampsMedia` |
| `GET /api/media/{handle}/file` | Binary | `get_media_image`, `gramps://media/{handle}/file` and `gramps://media/{handle}/thumbnail/{size}` share a cancellable download with a 30-second deadline. `MediaPreviewRenderer` renders thumbnails locally. Opt-in safeguards apply. |
| `GET /api/media/{handle}/thumbnail/{size}` | Binary | Not used: Gramps Web always returns AVIF, which MCP clients cannot display |
| `GET /api/tags/{handle}` | Tag | `GrampsTag` |
| `GET /api/tags/` | Array | `GrampsTag[]` via `GetPagedListAsync<T>`: `update_tag` finds the tag by handle or name and checks that no other tag has the new name |
| `GET ...?backlinks=true` | Backlinks | `JsonElement`; `GrampsPerson.Backlinks` (`GrampsBacklinks`, families only) in `get_person_tree` batches |
| `GET /api/types/default/` | Types | `JsonElement` via `GetDefaultTypesAsync` → `TypesPayloadParser.ParseCategories` (per-category string lists; see `DefaultTypes` in OpenAPI); kept for the process lifetime by `GrampsTypeVocabularies` |
| `GET /api/types/default/{datatype}/map` | Object of Gramps value → name | `JsonElement` via `GetDefaultTypesAsync("{datatype}/map")`; `GrampsDefaultTypeLabels` names types stored as numbers, as in transaction data; kept for the process lifetime |
| `GET /api/types/custom/` | Nested lists | `JsonElement` via `GetCustomTypesAsync` → `TypesPayloadParser.ParseCategories` (same shape as default; see `CustomTypes` in OpenAPI); kept for 10 minutes, read again for `gramps://types` and before rejecting a type in write tools |
| `GET /api/transactions/history/?page=1&pagesize=N&sort=-id` | Paged array | `GrampsPagedResult<GrampsTransaction>` via `GetPagedListAsync<T>` |
| `GET /api/transactions/history/objects/{class}/{handle}?page=1&pagesize=N&sort=-id&old=true&new=true` | Paged array of one record's changes, newest first (by time), with `old_data` and `new_data` (`{}` on the side an add or delete has not), `connection` (with `user`) and `transaction_id`; `X-Total-Count` gives the total | `GrampsPagedResult<GrampsObjectChange>` in `get_recent_changes` with `identifier`: the fields each change changed, compared by `RecordHistoryFormatter` |
| `GET /api/transactions/history/?page=1&pagesize=1&after_id={id-1}&before_id={id+1}` | Paged array with the one transaction, `description` included | `GrampsPagedResult<GrampsTransaction>` in `undo_change`: the description that the single transaction leaves out |
| `GET /api/transactions/history/{id}?old=true` | Transaction with each change's `old_data` (the raw stored object, null for an add); no `description`, which its response schema (`UndoTransactionSchema`) leaves out | `GrampsTransaction` (`GrampsTransactionChange.OldData` as `JsonElement`) in `undo_change`: the changes to undo, the links of each earlier version (`UndoLinkTargets`) and the names of deleted records; 404 when the number is unknown |
| `GET /api/transactions/history/{id}/undo` | `{transaction_id, can_undo_without_force, total_changes, conflicts_count, conflicts: [{change_index, object_class, handle, conflict_type, description}]}` (no schema in OpenAPI) | `GrampsUndoCheck` in `undo_change`: Gramps Web's own conflict check (`object_changed`, `object_exists`, `check_failed`); before API 3.23 a deleted record counts as changed. It compares each change with the record as it is now, so a record changed twice in one transaction (a person added and then linked by a family of the same `create_records` call) conflicts on all but its last change; `undo_change` drops those conflicts unless every change of the record conflicts |
| `POST /api/transactions/history/{id}/undo?message=…[&force=true]` | 200 when applied; 202 `{"task": {"href", "id"}}` with a task queue; 500 `Object has changed` on a conflict found while applying | `PostActionAsync` in `undo_change`; older versions ignore `message`. The undo transaction is then found in the history by its description or its records |
| `POST /api/{people,families,events,places,sources,citations,notes,media,repositories}/{phoenix}/merge/{titanic}` | 200 `{}`; 404 `Phoenix handle not found` or `Titanic handle not found`; 409 with Gramps' `MergeError` (spouses, parent and child, a family parent missing on the kept side); 403 without permission to edit and delete | `PostActionAsync` in `merge_records`, with `{"family_merger": bool}` for people and `{"phoenix_father_handle", "phoenix_mother_handle"}` for families. The merge is one transaction; `merge_records` then finds it in the history as the newest one that deleted the duplicate |
| `GET /api/tasks/{id}` | `{state, status, result, info}`: Celery's `state`; newer versions add `status` (`succeeded`, `failed`, `lost`, …) | `JsonElement` in `undo_change`: waits up to 45 seconds for a background undo, reading the error from `result` or `info` |
| `GET /api/metadata/` | Object | `JsonElement` for `gramps://metadata`. `GrampsServerMetadata` for the rest, read once per access token and shared through `GrampsMetadataCache`: `GrampsApiClient` refuses a server whose `gramps_webapi.version` is older than 3.23 before the first request of each process (`GrampsServerVersion`), `GrampsTreeWriteHandler` compares `database.id` with `GRAMPS_TREE_ID` before every write, and `ReadServerVersionAsync` gives record updates the version, so they send `If-Match` from 3.26. The `GET /health` connectivity check (`GrampsHealthService`) reads it on each call, seeds the cache, and reports an older server unhealthy |
| `GET /api/bookmarks/` | Object of handle arrays by collection (`{"people": [handles], "families": [], …}`) | `Dictionary<string, string[]?>` in `get_bookmarks`; the records are named through `LinkedObjectLabels`. Bookmarks belong to the tree, not to a user |
| `GET /api/name-formats/`, `/api/name-groups/` | Various | `dynamic` |
| `GET /api/filters/` | Object of catalogs by type (`{"people": {"filters": […], "rules": […]}, …}`) | `JsonElement` → `FilterRulesFormatter.FormatOverview` for `gramps://filter-rules` |
| `GET /api/filters/{type}` | `{"filters": [saved filters], "rules": [{category, description, labels, name, rule, types}]}` | `JsonElement` → `FilterRulesFormatter.FormatType` for `gramps://filter-rules/{objectType}`; also read by `FilterRules.ExplainFailureAsync` to name an unknown rule after a 404. `types` (the kind of each label's value) comes with API 3.23 |
| `POST /api/{type}/`, `PUT /api/{type}/{h}` (create/update) | Often JSON array of changes `{ _class, type, old, new }` (not in OpenAPI); may be bare entity | `PostMutationAsync` reads the new handle and Gramps ID from `new` via `GrampsMutationParser`; `PutMutationAsync` only checks the status |
| `POST /api/objects/` (array of Gramps objects, each with `_class` and a handle) | 201 with the array of changes `{_class, handle, type, old, new}`; adding a family also updates its father, mother and children | `PostObjectsAsync` in `create_records`: one transaction, `Add multiple objects`, all or nothing (a family naming a missing person fails with 422 and saves nothing); the Gramps IDs are read from `new` |
| `GET /api/{type}/?handles=…&keys=handle,gramps_id,change,backlinks&backlinks=true`, then `POST /api/objects/delete-by-handle/` (`{"namespace": "<type>", "handles": […]}`, one call per type) | Backlinks; 200 with the array of changes `{_class, handle, type, old, new}` | `delete_records` (`DeleteHelper`): refuses while records outside the call link to the records unless `force` is set, and refuses a place that encloses places outside the call even then. One transaction per call; Gramps Web removes the links from other records, deletes the citations of a deleted source and a family left without father, mother and children, and skips missing handles |

High-risk JSON fields (polymorphic or spec vs runtime): `parent_family_list`, `family_list` / `media_list` (handle strings vs `{ref}` / `{handle}` objects), `child_ref_list` (object vs string), `reporef_list` (object vs string), search root (array vs wrapped), list endpoints (array vs `{ objects, total, page }`).

Shared handling: `GrampsWeb.Mcp/Serialization/`, `GrampsJson.Options` (`UnmappedMemberHandling.Skip`), and unit tests under `GrampsWeb.Mcp.Tests/Fixtures/`.

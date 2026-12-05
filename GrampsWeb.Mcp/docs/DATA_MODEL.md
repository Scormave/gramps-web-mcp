# Data Model & Serialization

## Gramps entity graph

Gramps Web organises genealogical data as a graph of interconnected entities.
All entities use opaque **handles** as primary identifiers (not the human-visible
Gramps ID like `I0001`).

```
Person ─┬─ Name (primary + alternates)
        │    └── Surname[]
        ├─ EventRef[] ──► Event ──► Place
        ├─ FamilyRef[] ──► Family ──┬─► Person (father)
        │                           ├─► Person (mother)
        │                           └─► ChildRef[] ──► Person
        ├─ Citation[] ──► Source ──► RepositoryRef[] ──► Repository
        ├─ Note[]
        ├─ Media[]
        ├─ Tag[]
        ├─ Address[]
        ├─ Attribute[]
        ├─ URL[]
        └─ PersonRef[] (associations)
```

## Model classes (`Models/`)

All models use `[JsonPropertyName("snake_case")]` to match the Gramps Web API.
Many array properties use custom `JsonConverter` attributes to handle
polymorphic wire shapes.

### Core entities

| Model | File | Key properties |
|-------|------|----------------|
| `GrampsPerson` | `GrampsPerson.cs` | `Handle`, `GrampsId`, `Gender` (int), `PrimaryName` → `GrampsName`, `AlternateNames` → `GrampsName[]`, `EventRefList` → `GrampsEventRef[]`, `FamilyList`, `ParentFamilyList`, `MediaList`, `NoteList`, `CitationList`, `TagList`, `AddressList`, `AttributeList`, `UrlList`, `PersonRefList`, `BirthRefIndex`, `DeathRefIndex`, `Change`, `Private` |
| `GrampsFamily` | `GrampsFamily.cs` | `Handle`, `GrampsId`, `FatherHandle`, `MotherHandle`, `ChildRefList` → `GrampsChildRef[]`, `EventRefList`, `MediaList`, `NoteList`, `CitationList`, `TagList`, `AttributeList`, `Relationship` (type), `Change`, `Private` |
| `GrampsEvent` | `GrampsEvent.cs` | `Handle`, `GrampsId`, `Type`, `Date` → `GrampsDate`, `Place` (handle), `Description`, `MediaList`, `NoteList`, `CitationList`, `TagList`, `Change`, `Private` |
| `GrampsPlace` | `GrampsPlace.cs` | `Handle`, `GrampsId`, `PrimaryName` → `GrampsPlaceName`, `Name` (display), `Type` (`place_type`), `Code`, `Longitude`, `Latitude`, `PlaceRefList` → `GrampsPlaceRef[]`, `AlternateNames` → `GrampsPlaceName[]`, `AlternateLocations`, `MediaList`, `NoteList`, `CitationList`, `TagList`, `Change`, `Private` |
| `GrampsSource` | `GrampsSource.cs` | `Handle`, `GrampsId`, `Title`, `Author`, `PubInfo`, `Abbrev`, `RepositoryRefList`, `MediaList`, `NoteList`, `AttributeList`, `TagList`, `Change`, `Private` |
| `GrampsCitation` | `GrampsCitation.cs` | `Handle`, `GrampsId`, `Source` (`source_handle`), `Page`, `Confidence`, `Date`, `MediaList`, `NoteList`, `AttributeList`, `TagList`, `Change`, `Private` |
| `GrampsNote` | `GrampsNote.cs` | `Handle`, `GrampsId`, `Text`, `Type`, `Format`, `TagList`, `Change`, `Private` |
| `GrampsMedia` | `GrampsMedia.cs` | `Handle`, `GrampsId`, `Path`, `Mime`, `Description`, `Date`, `AttributeList`, `CitationList`, `NoteList`, `TagList`, `Change`, `Private` |
| `GrampsRepository` | `GrampsRepository.cs` | `Handle`, `GrampsId`, `Name`, `Type`, `EmailList`, `AddressList`, `UrlList`, `NoteList`, `TagList`, `Change`, `Private` |
| `GrampsTag` | `GrampsTag.cs` | `Handle`, `GrampsId`, `Name`, `Color`, `Priority`, `Change` |

### Sub-entities (embedded)

| Model | File | Notes |
|-------|------|-------|
| `GrampsName` | `GrampsName.cs` | Person names; `SurnameList` → `GrampsSurname[]`, `Type` via wire-type converter, `Date` via date converter |
| `GrampsSurname` | `GrampsSurname.cs` | `Surname`, `Prefix`, `Connector`, `OriginType`, `Primary` |
| `GrampsEventRef` | in `GrampsPerson.cs` | `Ref` (handle), `Role` (wire-type), `CitationList`, `NoteList`, `AttributeList`; whole-type converter, which writes an empty citation or note list so a replaced link can drop them (`citation_list` is missing from the OpenAPI `EventReference`) |
| `GrampsChildRef` | in `GrampsFamily.cs` | `Ref`, `FatherRelType` (frel), `MotherRelType` (mrel), `Private`, `CitationList`, `NoteList` (Gramps child references have no `tag_list`); whole-type converter, which writes an empty citation or note list so a replaced link can drop them |
| `GrampsFamilyRef` | in `GrampsPerson.cs` | `Ref`, `Relationship`, `FatherRelationship`, `MotherRelationship`; whole-type converter |
| `GrampsRepositoryRef` | `GrampsRepositoryRef.cs` | `Ref`, `CallNumber`, `MediaType`, `NoteList`; whole-type converter |
| `GrampsPersonRef` | `GrampsPersonRef.cs` | `Ref`, `Relationship`, `CitationList`, `NoteList`, `Private` |
| `GrampsMediaRef` | `GrampsMediaRef.cs` | `Ref`, `Private`, `CitationList`, `NoteList`, `AttributeList`, `Rect` (region `[left, top, right, bottom]` in percent 0–100; null for the whole image) — `media_list` entries |
| `GrampsAttribute` | in `GrampsPerson.cs` | `Type`, `Value`, `CitationList`, `NoteList`, `Private` |
| `GrampsAddress` | `GrampsAddress.cs` | `Street`, `Locality`, `City`, `County`, `State`, `Country`, `Postal`, `Phone`, `Date`, `CitationList`, `NoteList`, `Private` |
| `GrampsUrl` | `GrampsUrl.cs` | `Type`, `Path`, `Description`, `Private` |
| `GrampsDate` | `GrampsDate.cs` | Complex date (type-level `GrampsDateJsonConverter`); fields for calendar, modifier, quality, text, day/month/year, end segment, sortval |
| `GrampsPlaceName` | `GrampsPlaceName.cs` | Place names (`value`, `lang`, `date`); whole-type converter |
| `GrampsPlaceRef` | `GrampsPlaceRef.cs` | `Ref`, `Date` — enclosure parent refs (`placeref_list`); whole-type converter |

### Extended models (with resolved sub-entities)

| Model | File | Description |
|-------|------|-------------|
| `GrampsPersonExtended` | `GrampsPersonExtended.cs` | Person + `Extended` → events, families, parent_families, notes, tags, media, citations as resolved objects |
| `GrampsFamilyExtended` | in `GrampsPersonExtended.cs` | Family + `Extended` → events, father, mother, children, notes, tags, media, citations |
| `GrampsEventExtended` | `GrampsEventExtended.cs` | Event + `Extended` → place, citations, media, notes, tags |
| `GrampsCitationExtended` | `GrampsCitationExtended.cs` | Citation + `Extended` → source, media, notes, tags |

### Search & timeline

| Model | File | Description |
|-------|------|-------------|
| `GrampsSearchHit` | `GrampsSearchHit.cs` | `Handle`, `ObjectType`, `GrampsId`, `Rank`, `Score`, `Object` (raw `JsonElement?`) |
| `GrampsPagedResult<T>` | `GrampsPagedResult.cs` | `Objects`, `Total`, `Page` — generic wrapper for paged lists |
| `GrampsTimelineEntry` | `GrampsTimeline.cs` | `Handle`, `GrampsId`, `Label`, `Type`, `Date`, `Place` → `GrampsTimelinePlaceProfile`, `Description`, `Role`, `Person` → `GrampsTimelinePersonProfile`, `Age`; `Participants` and `OtherParticipants` are app-side (`[JsonIgnore]`) — returned by `get_timeline` for people, families, and places |
| `PersonTreeRow` | `PersonTreeRow.cs` | `Person`, `Generation`, `AncestorPathFromRoot` — app-side model for tree traversal |

---

## Serialization layer (`Serialization/`)

### TypeCache (`Client/TypeCache.cs`)

`TypeCache` merges default + custom type vocabularies, which
`GrampsTypeVocabularies` keeps between tool calls: default types for the life
of the process, custom types for 10 minutes.  `TypeCache.ResolveTypeAsync`
checks a type string case-insensitively and returns the vocabulary's own
spelling, since Gramps matches type names case-sensitively; an invalid value
gets fuzzy-match suggestions instead, and an unknown value reads custom types
again before it is rejected.  An overload takes several categories for a
vocabulary Gramps splits, such as the standard `attribute_types` and the custom
`person_attribute_types`.  Values are compared trimmed, since Gramps spells the
unknown surname origin `"Unknown "`.  Write tools call it through
`Tools/KnownTypes.cs` before sending requests: `ResolveAsync` for type
parameters, and `CheckNameAsync`, `CheckAttributesAsync`,
`CheckSourceAttributesAsync`, `CheckUrlsAsync`, `CheckChildRefsAsync` and
`CheckRepositoryRefsAsync` for the types inside names, attributes, URLs, child
links and repository links.  The person and family tools check event link roles
(`event_role_types`) through `Tools/EventRoles.cs`.

### HandleResolver (`Client/HandleResolver.cs`)

`HandleResolver` resolves Gramps IDs to opaque API handles with
`GET /api/{type}/?gramps_id={id}&pagesize=1`.  When the caller names the
type (every tool parameter does), any value that is not shaped like a handle
(16 or more letters, digits, `-` and `_`, with at least one digit) is looked
up among the records of that type, so IDs in custom formats (`S_ABC`) resolve
as well as the default format (one uppercase letter followed by 1 to 14
digits, e.g. `I0001`).  Without a type only the default format is looked up,
in the type its prefix names: `I` person, `F` family, `E` event, `P` place,
`S` source, `C` citation, `R` repository, `N` note, `O` media.  Tags have no
Gramps ID and are never looked up.  Only a record whose `gramps_id` equals
the value counts.  A handle-shaped value is returned as-is, as is an ID no
record has.  Successful resolutions are cached in `HandleCache` for up to
10 minutes per API URL, tree and type.  This allows agents to use either
identifier format in any tool parameter.

### Shared options: `GrampsJson`

`GrampsJson.Options` is the `JsonSerializerOptions` instance used for API
reads and creates:

- `PropertyNamingPolicy = JsonNamingPolicy.CamelCase`
- `PropertyNameCaseInsensitive = true`
- `UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip`
- `DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`
- Empty collection omission modifier (non-string `IEnumerable`)

`GrampsJson.UpdateOptions` has the same settings but writes empty collections,
so a PUT can clear a list; `PutMutationAsync` uses it.

### Wire-format converters (polymorphic field handling)

The Gramps Web API has many fields that can be either a simple value or a
structured object.  Custom converters normalize these:

| Converter | Problem solved | Normalization |
|-----------|---------------|---------------|
| `GrampsWireTypeStringConverter` | Type fields: `"Birth"` **or** `{ "_class": "EventType", "string": "Birth" }` | → `string?` |
| `GrampsPlaceNameJsonConverter` | Place name: `"Paris"` **or** `{ "value": "Paris", "lang": "en", "date": {...} }` | → `GrampsPlaceName?` |
| `GrampsPlaceRefJsonConverter` / `GrampsPlaceRefArrayConverter` | Place refs: handle string **or** `{ "ref": "...", "date": {...} }` | → `GrampsPlaceRef` / `GrampsPlaceRef[]` |
| `GrampsNoteTextStringConverter` | Note text: `"Hello"` **or** `{ "_class": "StyledText", "string": "Hello", "tags": [...] }` | → `string?` |
| `GrampsHandleStringArrayConverter` | Handle lists: `["h1","h2"]` **or** `[{"ref":"h1"}, "h2"]` **or** `[{"handle":"h1"}]` | → `string[]` |
| `HandleElementReader` | Single handle element: `"h1"` **or** `{"ref":"h1"}` **or** `{"handle":"h1"}` (case-insensitive) | → `string?` |
| `GrampsChildRefJsonConverter` | Child ref: full object **or** plain handle string; read accepts snake_case and camelCase aliases | → `GrampsChildRef` |
| `GrampsFamilyRefJsonConverter` | Family ref: full object **or** plain handle string; read accepts snake_case and camelCase aliases | → `GrampsFamilyRef` |
| `GrampsRepositoryRefJsonConverter` | Repo ref: full object **or** plain handle string; read accepts snake_case and camelCase aliases | → `GrampsRepositoryRef` |
| `GrampsPersonRefJsonConverter` | Person association ref; read accepts `rel`/`relationship` and camelCase list fields | → `GrampsPersonRef` |
| `GrampsEventRefJsonConverter` | Event ref; read accepts snake_case and camelCase list fields (`citation_list`, `note_list`) and wire-type `role` objects | → `GrampsEventRef` |
| `GrampsMediaRefJsonConverter` | Media ref; read accepts snake_case and camelCase aliases | → `GrampsMediaRef` |
| `GrampsMediaRefArrayConverter` | `media_list`: full media-ref objects **or** bare handle strings | → `GrampsMediaRef[]` |
| `GrampsDateJsonConverter` | Delegates to `GrampsDateWireCodec` | → `GrampsDate` |

### Date wire codec: `GrampsDateWireCodec`

Gramps dates on the wire use `dateval` / `datespan` / `daterange` arrays
with calendar, modifier, quality as numeric codes.  `GrampsDateWireCodec`
reads/writes this format and maps to the flat `GrampsDate` model.

### Response shape adapters

| Class | Problem solved |
|-------|---------------|
| `GrampsPagedResultParser` | List endpoints return either a bare `[]` array or `{ "objects": [...], "total": N, "page": N }` |
| `GrampsMutationParser` | POST/PUT responses return either a bare entity or a change array `[{ "_class": "...", "type": "...", "old": {...}, "new": {...} }]` |
| `TypesPayloadParser` | `/api/types/` returns per-category data as string arrays, string→string maps, or single strings |

### Date request serialization: `DateRequestJsonConverter`

Converts `DateRequest` DTOs into the Gramps wire date format for POST/PUT
requests (`dateval` / `datespan` / `daterange`).

---

## Flexible input types (`Input/`)

These wrapper types allow AI agents to pass arguments in multiple convenient
formats.  Each has a `[JsonConverter]` and an `implicit operator` to the
canonical model type.

| Type | Target type | Agent-friendly formats |
|------|-------------|----------------------|
| `FlexibleHandleList` | `string[]` | JSON array; single string; comma/semicolon/pipe/newline-separated; `{ref}`/`{handle}` objects |
| `FlexibleMediaLinkList` | `MediaLink[]` | As `FlexibleHandleList`, plus objects `{ref, region}` (`rect` alias) with a region as a 4-number array or `"l,t,r,b"` string; an unreadable region is kept in `RegionError` for the tool to report |
| `FlexibleGrampsName` | `GrampsName` | Full JSON; shorthand `"Given Surname"` or `"Given :: Surname"` with `\|`-separated fields |
| `FlexibleAlternateNameList` | `GrampsName[]` | Array of names (objects or strings); newline-separated strings |
| `FlexibleAttributeList` | `GrampsAttribute[]` | Object array; `"Type: Value"` strings; multiline/pipe-separated |
| `FlexibleAddressList` | `GrampsAddress[]` | Object array; keyed lines (`street:`, `city:`, …); blocks separated by blank line/`---`; single line → street |
| `FlexibleUrlList` | `GrampsUrl[]` | Object array; `"Type: URL"` strings with optional description |
| `FlexiblePersonRefList` | `GrampsPersonRef[]` | Object array; `"HANDLE:: rel"` strings; multiline/pipe-separated |
| `FlexibleString` | `string` | JSON string; JSON number (coerced to text) |
| `FlexibleChildRefList` | `GrampsChildRef[]` | Object array; `"HANDLE::RelType"` strings (sets both frel/mrel; default Birth); comma/pipe/newline-separated |
| `FlexibleEventRefList` | `EventRefRequest[]` | Object array; `"HANDLE::Role"` strings (default role Primary on a person, Family on a family); comma/pipe/newline-separated |
| `FlexiblePlaceRefList` | `PlaceRefRequest[]` | Handle strings; `"HANDLE::date"`; objects `{ref, date?}` |
| `FlexiblePlaceNameList` | `PlaceNameRequest[]` | Strings (`"Name"` or `"Name::lang"`); objects `{value, lang?, date?}`; multiline |
| `FlexibleRepositoryRefList` | `GrampsRepositoryRef[]` | Object array; `"Ref : CallNumber : MediaType"` strings (call number and media type optional); multiline/pipe-separated string; JSON-array string |

### Parsing logic

Converter implementations live in `Serialization/Flexible*JsonConverter.cs`.
Name parsing has additional logic in `FlexibleGrampsNameParsing.cs`.

---

## Request DTOs (`Requests/`)

Create/update request DTOs sent to the Gramps Web API via POST/PUT.

| DTO | Target API endpoint |
|-----|-------------------|
| `CreatePersonRequest` | `POST /api/people/` / `PUT /api/people/{handle}` |
| `CreateFamilyRequest` | `POST /api/families/` / `PUT /api/families/{handle}` |
| `CreateEventRequest` | `POST /api/events/` / `PUT /api/events/{handle}` |
| `CreatePlaceRequest` | `POST /api/places/` / `PUT /api/places/{handle}` |
| `CreateSourceRequest` | `POST /api/sources/` / `PUT /api/sources/{handle}` |
| `CreateCitationRequest` | `POST /api/citations/` / `PUT /api/citations/{handle}` |
| `CreateNoteRequest` | `POST /api/notes/` / `PUT /api/notes/{handle}` |
| `CreateRepositoryRequest` | `POST /api/repositories/` / `PUT /api/repositories/{handle}` |
| `CreateTagRequest` | `POST /api/tags/` |

Media has no request DTO: `create_media` uploads the file bytes to
`POST /api/media/`, which creates the record, and `update_media` replaces them
through `PUT /api/media/{handle}/file`. Metadata is changed on the stored JSON
record and sent back with `PUT /api/media/{handle}`.

Common pattern:
- `_class` field matches Gramps class name
- `handle`, `gramps_id`, `change` — optional (API generates on create)
- `[JsonPropertyName("snake_case")]` for all fields
- Nested request types: `GrampsNameRequest`, `SurnameRequest`,
  `EventRefRequest`, `MediaRefRequest`, `AttributeRequest`,
  `DateRequest`, `PlaceNameRequest`, `PlaceRefRequest`, `StyledTextRequest`

### Mapping: `GrampsRequestMapping`

`GrampsRequestMapping` maps tool input to request DTOs for creating objects:
- `GrampsDate` → `DateRequest` (via `ToDateRequestOrNull`)
- `GrampsAttribute[]` → `AttributeRequest[]`, with each attribute's citations,
  notes and privacy; `SourceAttributeError` rejects citations and notes on
  source and citation attributes (Gramps `SrcAttribute` has neither)
- Media links → `MediaRefRequest[]` (`ToMediaRefRequests`), each region as `rect`
- Parallel handle/role arrays → `EventRefRequest[]` (`BuildEventRefList`)

Update tools do not map GET models back into request DTOs. Gramps Web
replaces the whole object on `PUT`, and the models skip fields they do not
carry (attribute citations, styled note text, LDS ordinances, …), so updates
patch the raw stored JSON instead (`Tools/GrampsObjectPatch.cs`, see
[Developer guide](DEVELOPER_GUIDE.md#read-modify-write-pattern)).

### Tool response helpers

| Class | Location | Purpose |
|-------|----------|---------|
| `NotFoundHelper` | `Tools/NotFoundHelper.cs` | Builds not-found messages with contextual hints (e.g. names the type of a Gramps ID passed for another type, or says no object has a missing Gramps ID and points to `search` and `list_objects`) |
| `ResponseEnvelope` | `Formatters/ResponseEnvelope.cs` | Adds machine-readable YAML-like headers (`type`, `handle`, `gramps_id`, `action`) to tool responses and provides next-step hints for create operations |

---

## High-risk polymorphic fields

These API fields have inconsistent shapes between different Gramps Web versions
or endpoints.  The serialization layer handles them, but be aware when adding
new features:

| Field | Possible shapes |
|-------|----------------|
| `parent_family_list`, `family_list` | Handle strings **or** `{ref}` objects |
| `media_list` | Handle strings **or** `{ref}` / `{handle}` objects |
| `child_ref_list` | Full child-ref objects **or** plain handle strings |
| `reporef_list` | Full repo-ref objects **or** plain handle strings |
| Type/role fields | Plain strings **or** `{ _class, string, value }` |
| Note `text` | String **or** `{ _class: "StyledText", string, tags }` |
| Place `name` | String **or** `{ value, lang }` |
| Search root | Bare array **or** wrapped object |
| List endpoints | Bare array **or** `{ objects, total, page }` |
| POST/PUT response | Bare entity **or** change array `[{ old, new }]` |

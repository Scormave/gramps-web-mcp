# MCP Tool Catalog

Complete catalog of up to 35 MCP tools exposed by the server.
Tools are grouped by Gramps entity type.  Each tool is a static method
decorated with `[McpServerTool]`.

> `GrampsApiClient client` is injected by the MCP host and is **not** a caller-supplied argument.

## What to ask

Ask in your own words; the agent chooses the tools. The table shows what a
typical request uses and what comes back. The names stand for people in your
tree, and a Gramps ID such as `I0012` works as well.

| You ask | The agent uses | You get |
|---------|----------------|---------|
| "Tell me about Maria García." | `search`, then `get_object` with `extended: true` | Her names, events with dates and places, parents, spouses and children, citations and notes |
| "Who were Kenji Tanaka's great-grandparents?" | `get_person_tree` with `direction: "ancestors"` and `generations: 3` | Each ancestor with a kinship label such as Father's mother, and birth and death dates and places |
| "How is Ivan Petrov related to Maria García?" | `search` for both, then `get_relations` | The relationship in words, such as second cousin once removed, and the common ancestors by name |
| "What happened in Liam Murphy's family from 1900 to 1920?" | `get_timeline` with `relatives` and `dates: "1900-1920"` | The dated events of Liam, his parents, siblings, wife and children, in date order |
| "Who in the tree has no parents, spouse or children?" | `list_objects` with the filter rule `Disconnected` | The people with no family links, page by page |
| "Who was born in Dublin before 1900? Oldest first." | `list_objects` with the filter rule `HasBirth` and `sort` | The matching people in order of birth |
| "Transcribe the baptism scan O0012." | `read_media`, with `region` to zoom in on one entry | The scan for the agent to read, and the transcription in its reply |
| "Add Thomas Weber, born 3 May 1881 in Hamburg, son of Karl and Anna Weber." | `search` for each person and place, then `create_place`, `create_event`, `create_person` and `create_family` | The new records with their Gramps IDs, people already in the tree reused, and what the text left open |
| "Enter entry 12 of the 1884 marriage register: the couple, their fathers and the witnesses." | `search` for each person, then `create_records` | The citation, the marriage, the new people and families saved in one transaction, which one `undo_change` takes back |
| "Cite entry 45 of the 1881 St Michael register for Thomas's birth." | `search` for the source or `create_source`, then `create_citation` and `update_event` with `linkMode: "add"` | The citation on the birth, the event's other citations kept |
| "Attach ~/Downloads/baptism-1881.jpg to Thomas's birth." | `create_media` with `attachTo` | The scan on the birth event; a file the tree already stores is linked, not uploaded again |
| "Add today's findings to my research note." | `update_note` with `appendText` | The note extended at the end, its earlier text, styling and links untouched |
| "Check my grandfather's branch for mistakes." | the `audit-tree` prompt: `list_objects` with filter rules, `get_timeline`, `get_person_tree` and `find_duplicates` | A report of impossible dates, possible duplicates, unsourced facts, unlinked records and missing data, most serious first, with nothing changed |
| "Is anyone in the tree entered twice?" | `find_duplicates`, then `get_object` for both people of a pair | The pairs with the same name in any spelling, possible duplicates first, each person with birth, death and parents |
| "I0042 and I0107 are the same Anna Petrova. Merge them." | `get_object` for both, then `merge_objects` once you confirm | One person with the events, families, citations and notes of both, the other name kept as an alternate name, which one `undo_change` takes back |
| "What changed today? Undo the last edit." | `get_recent_changes`, then `undo_change` once you confirm | The edit history, then the earlier versions back, or a refusal naming the later edits the undo would overwrite |
| "Who changed Anna Petrova's name, and what was it before?" | `search`, then `get_recent_changes` with her Gramps ID as `identifier` | Each change of her record with its time and user, and the fields it changed, before and after; a date lives on the event, so the event's own history shows who changed it |

The requests that only read the tree also work in
[read-only mode](CONFIGURATION.md#runtime-mode). Reading scans needs
[media access](CONFIGURATION.md#media-file-access), and attaching them needs an
[upload folder](CONFIGURATION.md#media-upload). `delete_object`, `merge_objects` and
`undo_change` change the tree only after you confirm; see
[Confirming deletes, merges and undos](CONFIGURATION.md#confirming-deletes-merges-and-undos). Clients that
show MCP prompts also offer `research-person`, `find-connections`,
`import-from-text`, `cite-fact` and `audit-tree` for these requests;
[Prompts](#prompts) lists every prompt.

## Legend

| Symbol | Meaning |
|--------|---------|
| R | Read-only tool |
| C | Create (additive write) |
| U | Update (destructive write: overwrites fields, replace mode removes links) |
| D | Delete (destructive write) |

Read-only mode (`GRAMPS_READ_ONLY=true`) publishes only the read-only tools.
Direct calls to a previously known write-tool name still return an MCP error
before any mutation request is sent to Gramps Web.
When `GRAMPS_MEDIA_RESOURCES_ENABLED=false`, `read_media`
is also omitted from the catalog; `get_object` still reads
media metadata. `create_media` is published only when media access is enabled
and `GRAMPS_MEDIA_UPLOAD_DIRS` names at least one upload folder or
`GRAMPS_MEDIA_UPLOAD_HOSTS` at least one host for files attached in the chat.
`create_media` and `update_media` list only the source arguments the server
allows: `filePath` with upload folders, `file` with upload hosts.
Binary media resources are read-only GETs and are not blocked by read-only mode.

Tool descriptions state what a tool does, what it returns, when to use a
sibling tool instead, and what happens on duplicates, partial failure, or bad
input. Whether a tool writes, and whether repeating a write changes
anything more, is carried by its `readOnlyHint`, `destructiveHint` and
`idempotentHint` annotations, not by the description text; every tool has
`openWorldHint: false`, since it works only on the configured tree. Shared
wording (handle lookup, update semantics, date text, known types) comes from
`ToolDescriptionFragments`.

The server also sends **instructions** at initialization
(`Hosting/GrampsServerInstructions.cs`): which tool to start with, how links
and `linkMode` work, the order to create linked records in, and when to delete.
They name only the tools the configuration publishes: read-only mode replaces
the writing guidance with one line saying no tool changes the tree,
`read_media` is mentioned only when media access is enabled, and
`create_media` only when media access is enabled and an upload folder or
upload host is set, naming only the sources the server allows.

Create/update/delete HTTP calls are serialized in-process by default
(`GRAMPS_MUTATION_SERIALIZE=true`) and may wait
`GRAMPS_MUTATION_MIN_INTERVAL_MS` between writes. That interval applies to
**each** mutation. The policy is
in-process only; it does not coordinate with the Gramps Web UI or other
API clients. SQLite lock and upstream 429 failures return a retryable MCP
error instead of a generic 500.

## Incremental link updates

The nine `update_*` tools with link lists accept `linkMode`: `replace` (default),
`add`, or `remove`. It applies to every supplied link list in that call:
notes, citations, tags, media, events, children, families, parent families,
person associations, repository references and enclosing places where supported.
Names, attributes, addresses and URLs still use replacement semantics; the
attributes of event and media links follow `linkMode` with their link (see
[Link attributes](#link-attributes)).

```text
update_person(handle: "PERSON_HANDLE", noteHandles: ["NOTE_HANDLE"], linkMode: "add")
update_family(handle: "FAMILY_HANDLE", childRefs: ["CHILD_HANDLE"], linkMode: "remove")
```

Use actual handles in link lists. `add` appends missing handles in input order
and leaves existing links and their metadata unchanged, except that an event or
media link already there gains the link attributes it lacks, and a link already
there gains the citations and notes it lacks, such as a citation on a child's
link to the family or on a witness's link to an event. `remove` removes all
references matching a supplied handle, regardless of role or other metadata;
missing handles are harmless. Omitted lists stay unchanged; `[]` clears only
in `replace` mode. In `replace` mode a reference that stays keeps its stored
privacy, citations, notes and crop; fields the call sends (including the
default role or relationship of a bare handle) overwrite them, so use `replace`
to change existing link metadata. An attribute with the same type and value as
a stored one keeps its citations, notes and privacy. Adding and removing in the
same workflow requires separate calls or one full replacement.

`update_person` and `update_family` also take `sort`, which names the lists
to put in date order after the link lists are applied, so a link added with
`linkMode: "add"` lands in its place instead of at the end. It takes a JSON
array (`["Events", "Citations"]`) or one string (`"Events | Citations"`);
names are case-insensitive. It only moves the stored references, so their
roles, relationships, crops and other metadata stay, and it works alone to
sort an existing list. Equal dates keep their stored order.

| List | Tool | Order |
|------|------|-------|
| `Events` | both | Event date. Undated Birth, Baptism and Christening go first; other undated events go last, ending with Death, then Burial and Cremation. On the same date: "before" dates, then Residence and Occupation, Birth, Baptism, other events, Death and Burial, then "after" dates |
| `Children` | `update_family` | Birth date, else baptism or christening date; undated children last |
| `Families` | `update_person` | The person's marriages and other unions: Marriage date, else another marriage event (Engagement, Marriage Banns, …), else the earliest birth of a child; undated families last |
| `Citations`, `Media` | both | The citation's or media object's own date; undated ones last. Gramps shows the first media as the person's picture, so sorting `Media` can change it |

```text
update_person(handle: "PERSON_HANDLE", eventRefs: ["EVENT_HANDLE::Witness"], linkMode: "add", sort: "Events")
update_family(handle: "FAMILY_HANDLE", childRefs: ["CHILD_HANDLE"], linkMode: "add", sort: ["Children"])
```

### Image regions

A media link can show only part of an image, such as one baptism record on a
page scan. `mediaHandles` on the person, family, event, place, source and
citation tools, and `attachTo` on `create_media` and `update_media`, take an
object `{"ref": "MEDIA_HANDLE", "region": [left, top, right, bottom]}` in place
of a handle (`attachTo` takes a Gramps ID as `ref` too). The edges are whole
percent of the image width and height, 0 to 100, from the top-left corner, as
Gramps stores the crop of a media reference: `[10, 20, 60, 45]` runs from 10% to
60% across and from 20% to 45% down. The key `rect` and a string such as
`"10,20,60,45"` are read too; fractions are rounded. `[0, 0, 100, 100]` shows the
whole image again. An empty region or an edge outside 0 to 100 is rejected
before anything is saved or uploaded.

A plain handle keeps the region its link has, in every mode. With
`linkMode: "add"` (and always with `attachTo`), a media the record already shows
keeps its link, with its privacy, citations and notes, and takes the region; a
link that already shows that region is left as it is, so repeating a call
changes nothing. To show two regions of one image on a record, list the media
twice, each with its region. In `replace` mode a region is laid over the
matching stored link like other link fields. Records list each media link with
its region, and `read_media` with `region` shows what a region covers before it
is saved.

```text
read_media(handle: "O0100", region: [5, 50, 95, 75])
update_person(handle: "PERSON_HANDLE", mediaHandles: [{"ref": "MEDIA_HANDLE", "region": [5, 50, 95, 75]}], linkMode: "add")
create_media(filePath: "page12.jpg", attachTo: [{"ref": "I0001", "region": [5, 50, 95, 75]}, "C0001"])
```

### Link attributes

An event or media link can carry attributes of its own, apart from those of the
record it links to. When a register names several people at one event, each
one's age belongs on that person's link to the event, since the event itself is
shared. `eventRefs` on the person and family tools take
`{"ref": "EVENT_HANDLE", "role": "Primary", "attributes": ["Age: 65"]}`, and
`mediaHandles` and `attachTo` take `attributes` next to `ref` and `region`. The
attributes take the forms of the `attributes` argument (`"Type: Value"` strings,
or objects with citations and notes), and their types are checked the same way
before anything is saved; the error names `eventRefs`, `mediaHandles` or
`attachTo`.

An entry without `attributes` keeps the attributes its link has, in every mode.
In `replace` mode the attributes given replace those of the matching stored link
and `[]` removes them; one with the same type and value keeps its stored
citations, notes and privacy. With `linkMode: "add"` (and always with
`attachTo`), a link already there stays and gains the attributes it lacks, so
repeating a call changes nothing; an event linked twice in different roles gains
them on the link with the role given. Records show each link's attributes next
to it, and an event shows them by each person who took part.

An event link also carries citations and notes of its own: `citation_list` and
`note_list` (citation and note handles, or `citationList` and `noteList`) on an
`eventRefs` entry cite and explain that person's or family's part in the event,
such as the register entry that names a witness, while the event's own
citations stay for everyone who shares it. They follow `linkMode` like the
attributes: an entry without them keeps the stored ones, `replace` replaces the
list the entry carries (`[]` removes it), and `add` gives a link already there
the citations and notes it lacks. Records show them under the link as
`Citations on link` and `Notes on link`, and an event shows them under each
person who took part.

```text
update_person(handle: "PERSON_HANDLE", eventRefs: [{"ref": "EVENT_HANDLE", "role": "Primary", "attributes": ["Age: 65"]}], linkMode: "add")
update_person(handle: "PERSON_HANDLE", eventRefs: [{"ref": "EVENT_HANDLE", "role": "Witness", "citation_list": ["CITATION_HANDLE"]}], linkMode: "add")
create_media(filePath: "page12.jpg", attachTo: [{"ref": "C0001", "region": [5, 50, 95, 75], "attributes": ["Description: entry 14"]}])
```

### Updates keep stored data

Every update tool sends back the stored object with only the supplied fields
changed, including data the tools cannot show or edit (styled note text, LDS
ordinances, fields from newer Gramps versions). `update_note` keeps the styling
and links of a note when `text` is omitted or unchanged; changed text loses them.
`replaceText` with `withText` changes one fragment of a note and `appendText`
adds to its end; both keep them.

When the mutation gate is enabled, update tools serialize
their entire read/modify/write sequence against each other. HTTP write throttling
still applies. This is not a transaction or a lock against external API clients,
other server processes, creates, or deletes.

On Gramps Web API 3.26 and later, updates to a record send its original ETag
in `If-Match`. If Gramps Web reports a conflict (HTTP 412), read the record
with `get_object` and review the edit before retrying. On older APIs or when
the response lacks a strong ETag, the tool rereads the record before writing
and stops if it has changed. An external edit can still land between that
check and the write.

## Identifiers and errors

Parameters that take a handle also accept a Gramps ID. Each such parameter
names one type of record, and a value that is not shaped like a handle is
looked up among the records of that type by its Gramps ID, whatever its
format: the Gramps default, an uppercase prefix letter followed by 1 to 14
digits (`I0001`), or a custom one set in the tree's preferences, such as
`S_ABC`. A handle-shaped value (16 or more letters, digits, `-` and `_`, with
at least one digit) is used as it is. Tags have no Gramps ID. Where the type
is not given, as in `get_object` without `objectType`, only the default format
resolves, by its prefix: `I` person, `F` family, `E` event, `P` place, `S`
source, `C` citation, `R` repository, `N` note, `O` media; `attachTo` of the
media tools looks a custom ID up in each type it can link. An ID that no
record of the type has is passed on unchanged and ends in a not-found result.

A missing object returns `<Type> not found: <identifier>` as normal tool
output, with a hint when the identifier is not shaped like a handle:

- An ID with another type's prefix names that type and suggests
  `get_object(identifier: "…")` to read it.
- An ID with an unknown prefix gets the prefix the tool expects.
- An ID with the right prefix that no object has points to `search` and
  `list_objects(objectType: "…")`.
- Another identifier, such as an ID in a custom format, gets the same
  pointers after saying that no object of the type has it as Gramps ID or
  handle; bare digits also get a reminder that IDs in the default format start
  with the type letter.
- A tag identifier gets a reminder that tags have no Gramps ID.

### Argument validation

Before a tool runs, the server checks the argument names against the tool's
input schema. An unknown argument (with a suggestion for a close match, such as
`extend` for `extended`), a missing required argument, or a value the server
cannot convert to the parameter's type returns a tool error that names the
argument and lists the tool's parameters, their types, and which are required.
Numbers sent as strings are accepted, and a JSON number sent for a text
parameter is read as its text. An `update_*` call that gives no field to change
besides `handle` and `linkMode` is refused with the same parameter list instead
of saving the record unchanged: clients such as Claude Code drop arguments a
tool does not have, so `update_event(place: …)` arrives without `place`.
For the same reason `create_place` and `update_place` show the place's
`placeType`, `lat`, `lon` and `enclosedBy` in their result (`none` when
empty, Unknown for a place created without a type), so a misnamed argument
shows up as a value that was not set.

Type values (event, place, note, repository and family relationship types) are
checked against the tree's vocabularies from `gramps://types` before anything
is saved, and an unknown value is refused with suggestions. Case does not
matter: an accepted value is stored in the vocabulary's spelling (`village`
becomes `Village`). Event link roles in `eventRefs` of `create_person`,
`update_person`, `create_family` and `update_family` are checked the same way
(`witness` becomes `Witness`). A bare handle takes the default role, `Primary`
on a person and `Family` on a family as in Gramps; a `{ref}` object without a
role takes it too on a new link and keeps the stored role in `replace` mode.
`linkMode: "remove"` does not check roles.

The types inside structured arguments are checked the same way, and the error
names the argument:

| Argument | Value | Vocabulary |
|---|---|---|
| `primaryName`, `alternateNames` of people | name `type`, surname `origintype` | `name_types`, `name_origin_types` |
| `attributes` of people, families, events and media, and of event and media links | `type` | `attribute_types` and the custom attribute types of all four |
| `attributes` of sources and citations | `type` | `source_attribute_types` |
| `urls` of people | `type` | `url_types` |
| `childRefs` | `frel`, `mrel` | `child_reference_types` |
| `repositoryHandles` | `media_type` | `source_media_types` |

An empty name type or surname origin stays empty, which Gramps reads as Birth
Name and no origin. The unknown surname origin is sent as Gramps spells it,
with a trailing space. `linkMode: "remove"` does not check `childRefs` or
`repositoryHandles`.

Name objects in `primaryName` and `alternateNames` (of `create_person`,
`update_person` and the people of `create_records`) take the shortcut fields
`given`, `surname`, `prefix`, `connector`, `origin_type`, `patronymic`,
`matronymic` and `name` (the whole name as one string) together with the
native Gramps name fields (`first_name`, `surname_list`, `title`, `type` and
the rest), in snake_case or camelCase: `firstName`, `surnameList` and
`originType` work too. Any other field is refused with an error that names it
and lists the accepted fields, instead of being dropped, and so are two fields
for the same thing (`given` and `first_name`), `name` with `given`, `surname`
or `surname_list`, `surname_list` with `surname`, `prefix`, `connector` or
`origin_type`, those three without a surname, and an object with no name in
it. In `surname_list`, an entry without `primary` is the primary surname only
when it comes first and no entry says `primary: true`. The error ends with
the argument it is in, and inside a record of `create_records` with the
record and field:

```text
An error occurred invoking 'create_records': Unknown field "maidenName" in name object. Accepted fields: given (or first_name), surname, … At people[0].primaryName.
```

```text
An error occurred invoking 'get_object': Unknown argument: extend (did you mean extended?). Parameters: identifier (string, required), objectType (string), extended (boolean).
```

## Resources

Read-only reference/discovery data exposed as MCP resources:

| URI | Description |
|-----|-------------|
| `gramps://input-guide` | Complete write-input guide: date strings, structured fields, full name schema, and incremental link updates |
| `gramps://types` | Built-in and custom type vocabularies (event/place/note/etc.) |
| `gramps://metadata` | Connection/tree metadata (API version, tree id/name, owner, default person) |
| `gramps://name-settings` | Name display formats and surname grouping rules |
| `gramps://filter-rules` | How to write the `rules` of `list_objects`, with the number of rules and the saved filters of each type |
| `gramps://filter-rules/{objectType}` | The filter rules of one type (such as `people`) by category, with the values each takes, and the tree's saved filters |
| `gramps://media/{handle}/thumbnail/{size}` | Opt-in JPEG preview (PNG when transparent) rendered from an image original, at most `{size}` (1–4096) pixels on the long edge, metadata stripped; recommended for vision agents |
| `gramps://media/{handle}/file` | Opt-in full media file bytes, subject to size and private-record safeguards |

Compatibility note: reference payloads are also available through
`get_reference` for clients without native MCP resource reading support.
Media thumbnails/files are also available as image-content tools for clients
such as Open WebUI that handle tool images better than MCP resources.

## Reference (`ReferenceTools.cs`) — 1 tool

### R — `GetReference`
Read the server's reference text before writing when a format or type is
unclear: the same payloads as the MCP resources, for clients that do not read
resources. `topic` selects the payload; `section` reduces the response when
only one part is needed. An unknown topic or section is rejected with the valid
ones.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `topic` | `string` | yes | `input-guide`, `types`, `metadata`, `name-settings`, or `filter-rules` |
| `section` | `string?` | no | For `input-guide`: `dates`, `name_schema`, `link_updates`, `structured_fields`, or `structured_fields.names`, `.attributes`, `.urls`, `.addresses`, `.person_associations`, `.repository_refs`. For `types`: one returned category key such as `event_types`. For `name-settings`: `formats` or `groups`. For `filter-rules`: a type such as `people` or `events` (its rules and values; omitted, an overview of all types). Unsupported for `metadata`. |

## Prompts

Workflow templates exposed as MCP prompts (`Prompts/GrampsPrompts.cs`).  Each prompt expands to a user-role chat message that guides an agent through typical Gramps Web MCP tool usage.

| Name | Parameters | Purpose |
|------|------------|---------|
| `add-person` | `name`, `gender` (default Unknown), optional `birthDate`, `birthPlace`, `deathDate`, `deathPlace` | Add a new person with optional birth/death details: search for the person, find or create the places, `create_event` for birth and death, `create_person` with those events, then confirm with handle and Gramps ID. |
| `research-person` | `person` (handle, Gramps ID such as I0001, or name) | Start with the person record; retrieve extended details, a timeline, or the requested tree branch only when relevant. |
| `add-family` | optional `father`, `mother`, `relationship`, optional `marriageDate`, `marriagePlace` | Create a couple family: verify or find parents, `create_family`, optionally marriage event via `create_event` and `update_family`, then `get_object` for the family. |
| `find-connections` | `person1`, `person2` (name, handle, or Gramps ID) | Resolve both handles, `get_relations`, explain kinship or compare ancestor trees with `get_person_tree` if no direct link. |
| `import-from-text` | `text` | Parse free-form genealogy text: search for existing people, places and the source, save the new places, source, citation, events, people and families in one `create_records` call linked by `"#key"`, attach new events to existing people and new children to existing families with `linkMode: "add"`, then report import summary and gaps. |
| `change-link` | `ownerType`, `owner`, `linkField`, `target`, optional `action` (`add` by default) | Resolve existing records, add or remove one link with `linkMode`, then verify the owner. |
| `cite-fact` | `recordType`, `record`, `source`, optional `page` | Reuse or create a source and citation, attach it with `linkMode: "add"`, and verify the target. |
| `audit-tree` | optional `person` (only their ancestors and descendants), optional `checks` (`dates`, `duplicates`, `sources`, `links`, `gaps`) | Check the tree without changing it: impossible dates and loops in the pedigree, `find_duplicates`, people and events without citations, people with no family links and records nothing links to, missing names, gender, dates, places and coordinates. Report the findings by check, most serious first, and fix one only after the user confirms. |

---

## Object tools (`ObjectTools.cs`) — 2 tools

### R — `GetObject`
Fetch one record by handle or Gramps ID. A Gramps ID in the default format
determines its type from its prefix; a handle or an ID in a custom format,
such as `S_ABC`, requires `objectType`. With `objectType` the identifier is
looked up among the records of that type, whatever its prefix, since a tree
may give its records other prefixes. `extended=true` resolves
linked details for people and families only; an extended person names the
parents, spouse, and children in each family, with the marriage and divorce,
from the person request, and names the others in each event the person takes
part in under another role, such as the child of a `[Father]` birth, in one
more batch. Without it, a family names its parents and children and lists its
events with type, date, and place, and a place names its enclosing places and
full hierarchy, each in one request. A family member with an empty name, which
a GEDCOM import can leave, shows as Gramps ID and handle (`I0005 [handle: …]`),
and event participants, timeline rows and the partners of a family in `search`
results show such a person by Gramps ID. Without it, every card also names the
citations, notes, media, tags, and repositories it links to, as in `search`
results (`• [General] Born at home [handle: …]`); a person also names its
families, events, and associated people, and events, places, sources,
citations, repositories, notes, and media name the objects in their
`Referenced by` sections. This takes one batch per type; past 200 of one type,
and for objects that cannot be read, the handle stays bare. A person card is
headed by the name in the tree's display format, as lists and `search` show it
(`Petrova, Anna Ivanovna`), and spells out the primary name as stored below.

Validation errors name the problem: a handle or an ID in a custom format
without `objectType`, an unknown `objectType`, or `extended=true` for a type
other than person or family.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `identifier` | `string` | yes | — | Object handle or Gramps ID, such as `I0001` |
| `objectType` | `string?` | no | — | Required for a handle or a Gramps ID in a custom format; inferred from a Gramps ID in the default format. `person`, `family`, `event`, `place`, `source`, `citation`, `note`, `media`, `repository`, or `tag` |
| `extended` | `bool` | no | `false` | For people and families only, resolve linked details inline |

### D — `DeleteObject`
Delete a person, family, event, place, source, citation, note, media record,
repository, or tag. The server checks backlinks and blocks deletion unless
`force=true`; the refusal lists the backlinks by type. With `force=true`
Gramps Web removes the links from the other records in the same transaction.
It also deletes the citations of a deleted source and a family left without
father, mother and children. The places inside a deleted place keep a link to
it, so change their `enclosedBy` with `update_place` first. On success the
reply gives the type, `action: deleted`, and the handle. Deleting a media
record does not necessarily delete its file on disk. `undo_change` with the
deletion's transaction from `get_recent_changes` restores the record with its
handle and Gramps ID, and the links and records removed with it.

When the client supports MCP elicitation, the user confirms the deletion in a
[dialog](#confirmation-dialogs) that names the record and, with `force=true`,
the records whose links to it Gramps Web removes, the citations it deletes
with a source, and the places that keep a link to a deleted place. A user who
says no gets `action: declined` or `action: cancelled`, and nothing is
deleted.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `objectType` | `string` | yes | — | `person`, `family`, `event`, `place`, `source`, `citation`, `note`, `media`, `repository`, or `tag` |
| `handle` | `string` | yes | — | Object handle or Gramps ID, such as `I0001` |
| `force` | `bool` | no | `false` | Delete despite backlinks; Gramps Web removes them, except the links of the places inside a place |

---

## Duplicates (`DuplicateTools.cs`) — 1 tool

### R — `FindDuplicates`
Find people entered twice in the tree. It reads up to 20,000 candidate
profiles in pages of 500. With `personHandle`, it reads that person directly
and compares them with the candidates even if they fall outside those pages.
A limited scan reports the number of candidates read and the tree size
when available. The tool pairs people where the first word of one's given
name is a word of the other's and compares each pair with the rule of the [duplicate check
of `create_person`](#c--createperson): names compare across spellings, Cyrillic
and Latin letters, and the male, female and daughter's forms of a surname in
Slavic, Baltic, Greek and Hungarian, alternate names count, and a pair of the
other gender, with other patronymics, born or dead more than five years apart,
or where one died before the other was born, is not the same person.

People recorded with a patronymic but no surname, as in many Russian
registers, pair by given name and patronymic instead, and only when their
birth years or parents can be compared. Spouses, and a person and their
parent, grandparent or earlier ancestor, are never paired: Gramps refuses to
merge spouses or a parent with their child, and a namesake grandfather is
someone else. People without a given name, or with neither a surname nor a
patronymic, are left out and counted. Reading is most of the time: the 4700
people of demo.grampsweb.org take 13 to 20 seconds.

| Pair | Listed as |
|------|-----------|
| Born up to two years apart, or children of the same parents when either year is missing | Possible duplicate |
| Born three to five years apart, or either year missing | Similar pair |

Possible duplicates come first, then pairs by how close the births are. Pairs
are numbered across pages; `limit` and `offset` step through them. Each person
shows the Gramps ID, handle, birth, death and parents, and the next steps name
`get_object` for the first pair and `merge_objects`, which needs the user's
confirmation. Nothing in the tree changes. Gramps keeps no record that two
people are not the same, so a pair the user rejected is listed again; children
given the name of an earlier child who died show up when the tree has no death
date for the first.

```text
find_duplicates()
find_duplicates(surname: "Nováková")
find_duplicates(personHandle: "I0012")
```

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `personHandle` | `string?` | no | — | Only pairs with this person; handle or Gramps ID |
| `surname` | `string?` | no | — | Only pairs where one of the people has this surname, in any spelling, alphabet or form: Nováková also finds Novák, Nowak and Новак |
| `limit` | `int` | no | `20` | Pairs to show, 1–100 |
| `offset` | `int` | no | `0` | Pairs to skip |

---

## Merge (`MergeTools.cs`) — 1 tool

### U — `MergeObjects`
Merge a duplicate into the record to keep through Gramps Web's merge endpoint
(`POST /api/{type}/{keep}/merge/{duplicate}`, Gramps Web API 3.15 or newer),
which runs Gramps' own merge in one transaction: the duplicate's details and
every link to it move to the kept record, and the duplicate is deleted. Works
for people, families, events, places, sources, citations, notes, media and
repositories; tags have no merge, and the tool says to move the tag with
`tagHandles` and `linkMode: "add"` and then delete it.

The kept record keeps its own fields, as Gramps' merge does:

| Type | Kept from the record to keep | Added from the duplicate |
|------|------------------------------|--------------------------|
| person | primary name, gender, birth and death | its name as an alternate name, its Gramps ID in a `Merged Gramps ID` attribute, events, parent families, families, notes, citations, media, attributes, addresses, URLs, associations, tags |
| family | relationship type, unless it is Unknown | children, events, notes, citations, media, attributes, tags |
| event | type, date, place, description | notes, citations, media, attributes, and everyone who took part in it |
| place | name, type, coordinates, code | its names as alternate names, enclosing places, notes, citations, media, URLs, and the events that happened there |
| source | title, author, publication info, abbreviation | notes, media, attributes, repository references, and its citations |
| citation | page, date, source; the more extreme confidence of the two | notes, media, attributes, and the records that cited it |
| note | text and type | the records that showed it |
| media | file, date, description | notes, citations, attributes, and the records that showed it |
| repository | name and type | addresses, URLs, notes, and the sources held there |

Merging two people with `mergeFamilies` (the default) also merges a family the
duplicate had with the same partner as one of the kept person's families; the
two parent families of people who both had parents stay separate, and the reply
suggests merging them. Merging two families that name different fathers, or
different mothers, merges those parents into one person as well, keeping
`fatherHandle` and `motherHandle` or, by default, the kept family's parent, or
the duplicate's when the kept family has none.

Gramps refuses to merge two partners of one family, or a parent with their
child. The tool checks both before asking and returns `action: refused` with
nothing changed; it also returns `refused` for the same refusals from Gramps
Web (HTTP 409) and for a record deleted meanwhile. A server older than API 3.15
gets an error that names the version.

When the client supports MCP elicitation, the user confirms the merge in a
[dialog](#confirmation-dialogs) that names both records, says what the kept
record keeps, and names the parents that become one person. A user who says no
gets `action: declined` or `action: cancelled`, and nothing is merged.

The reply header carries `type`, `action: merged`, `handle` and `gramps_id` of
the kept record, `duplicate_handle` and `duplicate_gramps_id`, and the merge's
`transaction`; the body names any family or parent the same merge joined and
deleted, and the next steps: read the result, merge duplicate Birth, Death or
Marriage events that came along, and `undo_change` with the transaction to
restore the duplicate.

```text
merge_objects(objectType: "person", keepHandle: "I0042", duplicateHandle: "I0107")
undo_change(transactionId: 415)
```

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `objectType` | `string` | yes | — | `person`, `family`, `event`, `place`, `source`, `citation`, `note`, `media`, or `repository` |
| `keepHandle` | `string` | yes | — | The record that stays; handle or Gramps ID |
| `duplicateHandle` | `string` | yes | — | The record merged into it and deleted; handle or Gramps ID |
| `mergeFamilies` | `bool` | no | `true` | People only: also merge a family the duplicate had with the same partner |
| `fatherHandle` | `string?` | no | kept family's father | Families only: the father who stays when the families name different fathers |
| `motherHandle` | `string?` | no | kept family's mother | Families only: the mother who stays when the families name different mothers |

---

## Timeline (`TimelineTools.cs`) — 1 tool

### R — `GetTimeline`
Chronological events for a person, family, or place. Person timelines can also
include relatives' events, named with their Gramps ID and age; rows show the
role when the person is not the primary participant and leave out a zero age,
such as "0 days" on birth rows. A row of the person's own event under another
role, such as `Birth [Father]`, names the others in it on a `Participants:`
line below, read in one batch for all such rows. Place timelines are computed
from direct event backlinks, name the place once above the rows, and list each
event's participants with their roles; child places are not included.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `objectType` | `string` | yes | — | `person`, `family`, or `place` |
| `identifier` | `string` | yes | — | Object handle or Gramps ID |
| `events` | `string[]?` | no | all | Event categories: vital, family, religious, vocational, academic, travel, legal, residence, other, custom |
| `relatives` | `string[]?` | no | none | Person only: father, mother, brother, sister, wife, husband, son, daughter |
| `relativeEvents` | `string[]?` | no | none | Person only: event categories for relatives |
| `dates` | `string?` | no | — | Any date the date parser takes: a year (`1850`), month (`1850-03`), day, range (`1850-1860`, `between 1850-03 and 1851`), `from`/`to` (inclusive), or `before`/`after` (exclusive), in any Gramps calendar; Gramps Web's `1850/1/1-1860/12/31` also works |

A year or month in `dates` covers all its days, so `1850-1860` runs from
1 January 1850 to 31 December 1860. MCP converts the bounds to the Gregorian
`y/m/d` form Gramps Web takes, so `1856-07-20 (Julian)` asks for 1856/8/1.
Approximate dates (`about`, `estimated`, `calculated`) are rejected, since a
filter needs exact bounds, and so is a new year on a year or month alone.

Without `dates`, undated events are included and listed after the dated ones.
A place timeline with `dates` leaves out undated events.

Without `dates`, a person timeline also keeps relatives' events from before
the person's first event and after their last one (MCP sends `first=false` and
`last=false`). Gramps Web would cut the timeline to the person's own events
with Gramps' fuzzy date matching: an `about 1876` birth spans 1826 to 1926, so
every relative's event before 1926 was dropped, the person's own marriage too.
Pass `dates` to narrow the timeline to the years you need.

---

## Person (`PersonTools.cs`) — 4 tools

### R — `GetPersonTree`
List either ancestors or descendants up to N generations with names, vital
dates/places, and optional kinship labels. Ancestors follow parent-family links;
descendants follow children on families where the person is a parent.

The header names the root person: `Root: Petrov, Ivan, b. 1880 in Dublin
[I0012] [handle: …]`. Each row starts with `Gen N`, followed by the kinship
label when enabled (such as `Gen 2 — Father's mother`), then the person summary
ending in the Gramps ID and, on the next line, the handle. Vitals read
`b. 1880 in Dublin` and `d. 1950`; when Gramps Web falls back to another event
because birth or death is missing, the event type is named instead, such as
`baptism 1880` or `burial 1950`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `person` | `string` | yes | — | Root person handle or Gramps ID |
| `direction` | `string` | yes | — | `ancestors` or `descendants` |
| `generations` | `int` | no | 3 | Generations to include (max 10) |
| `kinshipLabels` | `bool` | no | `true` | Add kinship text such as Father's mother or Granddaughter |

### R — `GetRelations`
How two people are related, read as "person 2 is the X of person 1" (e.g.
"third cousin twice removed", "husband"); swapping the two people gives the
inverse term, such as "wife" instead of "husband". Shows both people by name,
generations from each to the common ancestor, and every relationship Gramps
finds, closest first, with its common ancestors by name (up to 10 named, the
rest by handle), all in one response without paging. Searches blood relatives
up to 15 generations, plus spouses; the depth is fixed. Unrelated people
get a clear message. Two identifiers for the same person return "both handles
refer to the same person" without a relationship lookup, and a missing person
returns the usual not-found message.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `handle1` | `string` | yes | First person handle or Gramps ID |
| `handle2` | `string` | yes | Second person handle or Gramps ID |

### C — `CreatePerson`
Create a new person.  Returns handle and Gramps ID.
**Prerequisites:** `gramps://input-guide`, `gramps://types`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `primaryName` | `FlexibleGrampsName?` | yes | — | Primary name: a string or a name object; see [Argument validation](#argument-validation) for its fields |
| `gender` | `string` | no | `"Unknown"` | Female, Male, or Unknown |
| `alternateNames` | `FlexibleAlternateNameList?` | no | — | Alternate names |
| `eventRefs` | `FlexibleEventRefList?` | no | — | Event refs with role metadata (`{ref, role}` or `"HANDLE::Role"`, default role: `Primary`); an object may carry the link's own `attributes`, such as an Age, and `citation_list` and `note_list`, such as the entry that names a witness; see [Link attributes](#link-attributes) |
| `familyHandles` | `FlexibleHandleList?` | no | — | Families (as parent/spouse); the family's `fatherHandle` or `motherHandle` stays unset |
| `parentFamilyHandles` | `FlexibleHandleList?` | no | — | Parent families (as child); the family's `childRefs` stay unchanged |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects to show part of an image or describe the link; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `citationHandles` | `FlexibleHandleList?` | no | — | Citation handles |
| `noteHandles` | `FlexibleHandleList?` | no | — | Note handles |
| `tagHandles` | `FlexibleHandleList?` | no | — | Tag handles |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes, each with optional citations, notes and private flag |
| `addresses` | `FlexibleAddressList?` | no | — | Addresses |
| `urls` | `FlexibleUrlList?` | no | — | URLs |
| `personAssociations` | `FlexiblePersonRefList?` | no | — | Person associations |
| `isPrivate` | `bool` | no | `false` | Mark record private |
| `notDuplicateOf` | `FlexibleHandleList?` | no | — | People of the tree who are someone else, from the possible duplicates of a refused call |

The first Birth and the first Death in `eventRefs` with the Primary role become
the person's birth and death (`birth_ref_index`, `death_ref_index`), as in Gramps.

`familyHandles` and `parentFamilyHandles` are stored on the person only. Gramps
Web writes the link back the other way, from a family to its father, mother
and children, so a person joins a family through the family's `fatherHandle`,
`motherHandle` or `childRefs` (`create_family`, `update_family`).

Before creating, it looks for the same person in the tree with Gramps Web's
`RegExpName` rule. Names compare across spellings: case, ё and ѣ, і and ѵ, ѳ,
Latin accents, a final ъ, doubled letters, -ия and -ья, -ий and -ей, and
Cyrillic and Latin letters in English, Polish and Czech spelling (Novák, Nowak
and Новак; Maria, Мария and Марья). A surname is cut to one or more stems, and
two surnames match when they share one, so it also matches its male, female
and daughter's forms:

| Language | Forms |
|----------|-------|
| Russian, Ukrainian, Belarusian | -ов and -ова, -ин and -ина, -ский and -ская, -ой and -ая |
| Polish | Kowalski and Kowalska; Nowak, Nowakowa and Nowakówna |
| Czech, Slovak | Novák and Nováková, Hájek and Hájková, Svoboda and Svobodová |
| Lithuanian | Kazlauskas, Kazlauskienė and Kazlauskaitė |
| Latvian | Ozols and Ozola |
| Greek | Papadopoulos and Papadopoulou |
| Hungarian | Kovács and Kovácsné |

The search sends the stems as `RegExpName` patterns that allow up to eight
more letters, so it finds every form; the comparison afterwards decides.
The rules that cut Latin endings (-ová to the bare stem, the e of Hájek, the
-s of Kazlauskas) apply to Latin letters only, so a Czech or Lithuanian female
form written in Cyrillic letters does not match the male form. Alternate names
count on both sides.
Given names are the same when the first word of one is a word of the other:
Мария and Анна Мария, but not Иван Петрович and Петр Петрович, or Robert de
and Gilbert de. A namesake of the other gender, with another patronymic, or
who died before the new person's birth year, is not the same person. The birth
year is the birth's, else the first baptism's or christening's in the Primary
role; the death year is the death's, else a burial's or cremation's.
`find_duplicates` compares the people already in the tree the same way.

| Namesake | Result |
|----------|--------|
| Born up to two years apart, or a child of the same parents when either year is missing | Possible duplicate: nothing is created, `action: refused`, with the candidates and next steps |
| Born three to five years apart, or either year missing | Similar person: the person is created and the reply lists them with a `merge_objects` hint |
| Born more than five years apart | Not listed |

`notDuplicateOf` takes the Gramps IDs or handles from a refusal that are
someone else, and the check passes over them. A check that Gramps Web fails
does not stop the person from being created; the reply says it did not run.
The check reads up to 100 people with a matching name and says so when there
are more.

### U — `UpdatePerson`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update an existing person.  Only include arguments to change.
Empty list `[]` clears links in `replace` mode; omit to keep unchanged.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `handle` | `string` | yes | Person handle |
| All fields from `CreatePerson` | — | no | Same as create (all optional) |
| `sort` | `FlexibleSortList?` | no | Lists to put in date order after the changes: `Events`, `Families`, `Citations`, `Media`; see [Incremental link updates](#incremental-link-updates) |

---

## Family (`FamilyTools.cs`) — 2 tools

### C — `CreateFamily`
Create a family unit.  **Prerequisites:** `gramps://types`, `gramps://input-guide`.
Gramps Web links the father, mother and children back to the family in the
same transaction, and refuses the family when one of them does not exist, so
nothing is saved. Children keep the order given in `childRefs`. Returns the
handle, Gramps ID and stored relationship type, and, for children or events
not passed, the `update_family` calls that add them with `linkMode: "add"`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `fatherHandle` | `string?` | no | — | Father person handle |
| `motherHandle` | `string?` | no | — | Mother person handle |
| `relationshipType` | `string?` | no | `"Unknown"` | Married, Unmarried, Civil Union, Unknown; Unknown by default, as in Gramps, so pass Married when a source records the marriage |
| `childRefs` | `FlexibleChildRefList?` | no | — | Child refs (`{ref, frel, mrel, citation_list, note_list}` or `"HANDLE::RelType"`; default: `Birth`, sets both `frel`/`mrel`); relations are checked against `child_reference_types`; `citation_list` and `note_list` (citation and note handles) cite and explain the child's link to the family, such as an adoption record; any other field, such as `tag_list` (a child's link has no tags), is refused |
| `eventRefs` | `FlexibleEventRefList?` | no | — | Event refs with role metadata (`{ref, role}` or `"HANDLE::Role"`, default role: `Family`); an object may carry the link's own `attributes`, `citation_list` and `note_list`; see [Link attributes](#link-attributes) |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `citationHandles`, `noteHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Linked object handles |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes, each with optional citations, notes and private flag |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateFamily`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update an existing family.  Same field set as create (all optional), plus
`sort` to put `Events`, `Children`, `Citations` or `Media` in date order; see
[Incremental link updates](#incremental-link-updates). Gramps Web updates the
people's side in the same transaction: a new father, mother or child gets the
family on their record, one replaced or removed loses it, and a father, mother
or new child that does not exist makes it refuse the change, so nothing is
saved. Returns the update header (type, `action: updated`, handle, Gramps ID),
not the changed family; read it back with `get_object`.

---

## Event (`EventTools.cs`) — 2 tools

### C — `CreateEvent`
Create an event.  **Prerequisites:** `gramps://types`, `gramps://input-guide`.
Link to persons/families via their create/update tools' `eventRefs`. The role
is stored on each `eventRefs` entry, not on the event (default `Primary` on a
person and `Family` on a family), and a Birth or Death becomes a person's birth
or death only in the `Primary` role. A dash date such as `1890-1900` is stored
as a range (`between 1890 and 1900`: it happened once, some time within it);
for something that lasted, such as a Residence or Occupation, write
`from 1890 to 1900`. A register that gives both birth and baptism makes two
events, Birth and Baptism. Citations, notes, media, tags and attributes passed
here belong to the event and show for everyone who shares it; one participant's
own details, such as their Age or the citation of the entry that names a
witness, go on that person's `eventRefs` entry (`attributes`, `citation_list`);
see [Link attributes](#link-attributes).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `eventType` | `string` | yes | — | Event type key from tree |
| `date` | `string?` | no | — | Date text |
| `placeHandle` | `string?` | no | — | Place handle |
| `description` | `string?` | no | — | Event description |
| `citationHandles`, `noteHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Linked handles |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes, each with optional citations, notes and private flag |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateEvent`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update an existing event (same field set, all optional). Omit `date` to keep
the current date; an empty string removes it.

---

## Place (`PlaceTools.cs`) — 2 tools

### C — `CreatePlace`
Create a place.  **Prerequisites:** `gramps://types`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `name` | `string` | yes | — | Primary display name |
| `placeType` | `string?` | no | — | Place type key |
| `lat` | `FlexibleString?` | no | — | Latitude in decimal degrees, north positive (JSON string or number, coerced to text) |
| `lon` | `FlexibleString?` | no | — | Longitude in decimal degrees, east positive (JSON string or number, coerced to text) |
| `enclosedBy` | `FlexiblePlaceRefList?` | no | — | Parent place refs + optional dates (`enclosedBy`, not `enclosedByHandles`). Dashes → span (`from…to`); open `1991-` → From. English months OK (`from 1 Oct 1929 to 27 Sep 1937`). Unrecognized dates fail validation. Examples: `[{ref, date:"1708-1927"}]`, `HANDLE::1991-` |
| `nameLang` | `string?` | no | — | Language code for primary name |
| `nameDate` | `string?` | no | — | When the primary name applies, same date rules as `alternateNames` (`from 1937-02-10`, `1918-1937`). Gramps shows the first name, primary first, whose date is empty or matches the event date, so an undated primary name hides dated alternate names |
| `alternateNames` | `FlexiblePlaceNameList?` | no | — | Alternate names `{value, lang?, date?}`. Dashes → span; open `1991-` → From; English months / ISO day ranges / mixed `1703-1914-08-31` supported. Unrecognized dates fail validation |
| `noteHandles`, `citationHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Linked handles |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `code` | `string?` | no | — | Place code / postal reference |
| `isPrivate` | `bool` | no | `false` | Mark private |

The result's header gives the handle, Gramps ID and name, then the stored
`placeType` (Unknown when none was given), `lat`, `lon` and `enclosedBy`
handles, each `none` when empty.

### U — `UpdatePlace`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update a place. Same fields as create (all optional). `enclosedBy` is a link list and follows `linkMode`; `alternateNames` always uses replacement. Use `enclosedBy` (not `enclosedByHandles`) for parent refs and enclosure dates. Omit `nameDate` or `nameLang` to keep the primary name's date or language; an empty string removes it. The same goes for `lat` and `lon`. The result's header shows the place as saved: its name, `placeType`, `lat`, `lon` and `enclosedBy` handles, whether or not the call changed them.

---

## Source (`SourceTools.cs`) — 2 tools

### C — `CreateSource`
Create a source.  Create sources **before** citations.
The arguments split a reference: `title` names the document, such as a parish
register for one year; `author` is who made it; `pubinfo` is for a published
work; `abbrev` is a short title for lists. The archive's shelf mark (fond,
inventory, file) is the call number on `repositoryHandles`, with the media
type the archive holds it in; the page, frame or entry goes on the citation.
Notes and media here describe the whole source; the scan of one entry belongs
on its citation.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `title` | `string` | yes | — | Source title |
| `author` | `string?` | no | — | Author |
| `pubinfo` | `string?` | no | — | Publication info |
| `abbrev` | `string?` | no | — | Abbreviation |
| `repositoryHandles` | `FlexibleRepositoryRefList?` | no | — | Repository refs: handle strings, `"Ref : CallNumber : MediaType"` strings, or `{ref, callNumber, mediaType}` objects (snake_case also accepted); media types are checked against `source_media_types` |
| `noteHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Linked handles |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes: type, value and private only (no citations or notes) |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateSource`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update a source (same field set, all optional).

---

## Citation (`CitationTools.cs`) — 2 tools

### C — `CreateCitation`
Create a citation.  `sourceHandle` must point to an existing source.
Attach to persons/events/places via their `citationHandles`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `sourceHandle` | `string` | yes | — | Source handle |
| `page` | `FlexibleString?` | no | — | Page reference (JSON string or number, coerced to text) |
| `confidence` | `string` | no | `"Normal"` | Very Low / Low / Normal / High / Very High |
| `date` | `string?` | no | — | Access or reference date |
| `noteHandles` | `FlexibleHandleList?` | no | — | Note handles |
| `mediaHandles` | `FlexibleMediaLinkList?` | no | — | Media handles, or `{ref, region, attributes}` objects; see [Image regions](#image-regions) and [Link attributes](#link-attributes) |
| `tagHandles` | `FlexibleHandleList?` | no | — | Tag handles |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes: type, value and private only (no citations or notes) |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateCitation`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update a citation (same field set, all optional). Omit `date` to keep the
current date; an empty string removes it. A change shows on every record that
cites the citation; to cite another page for one record, create a new citation.

---

## Note (`NoteTools.cs`) — 2 tools

### C — `CreateNote`
Create a note.  **Prerequisites:** `gramps://types`.
Link via `noteHandles` on other objects.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `text` | `string` | yes | — | Note body |
| `noteType` | `string` | no | `"General"` | Note type key |
| `format` | `string` | no | `"Plain"` | Plain or Html |
| `tagHandles` | `FlexibleHandleList?` | no | — | Tag handles |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateNote`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update a note (same field set, all optional). `text` replaces the whole body;
`replaceText` with `withText` changes one fragment and `appendText` adds to the
end, both working on the body as stored at the time of the call, so a long
research note can be corrected or extended without the caller sending it back
in full. When both are passed, the fragment is replaced first. A fragment that
is not found, or found more than once, is rejected and nothing is saved.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `handle` | `string` | yes | — | Note handle or Gramps ID |
| `text` | `string?` | no | — | New body; changed text loses the old styling and links |
| `appendText` | `string?` | no | — | Text added on a new line at the end (a line break is put in between unless the body ends with one; start with a line break for an empty line). Keeps the rest of the body, styling and links included. Cannot be combined with `text` |
| `replaceText` | `string?` | no | — | Fragment of the body to replace, exactly as stored (spaces, line breaks, letter case); must occur once. Styling and links after it move with the text, those around it stretch or shrink, those wholly inside it are dropped. Cannot be combined with `text` |
| `withText` | `string?` | no | — | Text put in place of `replaceText`; required with it, an empty string deletes the fragment |
| `noteType` | `string?` | no | — | Note type |
| `format` | `string?` | no | — | Plain or Html |
| `tagHandles` | `FlexibleHandleList?` | no | — | Tag handles |
| `isPrivate` | `bool?` | no | — | Private flag |

---

## Media (`MediaTools.cs`) — 3 tools

Use `get_object(objectType: "media", ...)` for media metadata. It does not
upload or download file bytes. Media byte tools/resources require
`GRAMPS_MEDIA_RESOURCES_ENABLED=true`, respect `GRAMPS_MEDIA_MAX_BYTES`, and
block private media records unless `GRAMPS_MEDIA_ALLOW_PRIVATE=true`.
Uploading with `create_media` or `update_media` requires
`GRAMPS_MEDIA_RESOURCES_ENABLED=true` and, for `filePath`,
`GRAMPS_MEDIA_UPLOAD_DIRS` or, for `file`, `GRAMPS_MEDIA_UPLOAD_HOSTS`, and
respects `GRAMPS_MEDIA_UPLOAD_MAX_BYTES`.

### R — `ReadMedia`
Download media bytes as typed MCP content. Default mode `thumbnail` returns a
JPEG preview (PNG when the image has transparency) rendered by the server from
the original, with EXIF, GPS, and other metadata stripped. Previews can be
rendered from JPEG, PNG, GIF, WebP, BMP, TIFF, TGA, PBM, and QOI originals;
multi-page files use the first page. Non-image media such as PDF, and AVIF,
HEIC/HEIF, JPEG XL, and SVG images, are rejected before download. Mode `file`
returns the original as image, audio, or embedded blob resource content
according to MIME type; images other than JPEG, PNG, GIF, and WebP come back as
an embedded blob with a text hint. Prefer thumbnails before full files.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `handle` | `string` | yes | — | Media handle or Gramps ID |
| `mode` | `string` | no | `thumbnail` | `thumbnail` or `file` |
| `size` | `int?` | no | — | Thumbnail long edge in pixels, 1 to 4096; omitted means 1568, which keeps document scans legible. Images are never upscaled. Must be omitted in file mode |
| `region` | `double[]?` | no | — | Show only this part of the image, `[left, top, right, bottom]` in percent as on a media link (see [Image regions](#image-regions)), at up to `size` pixels on its long edge; a small region is read from the full-resolution original. Thumbnail mode only |

Migration: replace `get_media_thumbnail(handle, size)` with
`read_media(handle, mode: "thumbnail", size: size)` and replace
`get_media_file(handle)` with `read_media(handle, mode: "file")`.
The old tool names are no longer registered. Media resource URIs are unchanged.

### C — `CreateMedia`
Upload a photo, document scan or PDF as a new media record, and show it on
people, families, events, places, sources or citations through `attachTo`.
The file is `filePath`, in an upload folder, or `file`, attached in the chat;
give one of them. Only files inside `GRAMPS_MEDIA_UPLOAD_DIRS` (subfolders
included) can be read by path; symbolic links are resolved first, so a link
cannot lead outside. An attached file is downloaded as described in
[Files attached in the chat](#files-attached-in-the-chat). The type is judged
from the file's first bytes: JPEG, PNG, GIF, WebP,
TIFF, BMP or PDF. Gramps Web does not check uploads for duplicates, so the tool
first looks for a media record with the same MD5 checksum. When it can reuse
the file, it keeps the stored fields, applies `attachTo` and returns
`action: existing`. With `isPrivate: true`, a public record with that checksum
causes a conflict before any attachment. For a new private file the tool saves
the private record and confirms its privacy before sending the bytes. If the
transfer is interrupted, repeat the private upload to fill the missing file on
the same record.
An unreadable date or an unknown `attachTo` record is rejected before anything
is uploaded. Each `attachTo` record gets the media after its existing media,
and a record that already shows it is left unchanged. An `attachTo` entry can
be `{"ref": "I0001", "region": [left, top, right, bottom]}` to show only that
part of the image; see [Image regions](#image-regions). `citationHandles` cite
where the file itself came from; to show a scan as the evidence of a register
entry, attach it to that entry's citation with `attachTo` instead. It is the
only tool that uploads a file: `create_records` takes no media, and a
transcription belongs in a note (`create_note`). Change the record later, or
swap its file, with `update_media`; check a region with `read_media`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `filePath` | `string?` | one of `filePath`, `file` | — | Absolute path inside an upload folder, `~/…`, or a name relative to a folder, such as `scan.jpg`, looked up in each folder in turn |
| `file` | `FileReference?` | one of `filePath`, `file` | — | A file attached in the chat: `{download_url, file_id, mime_type, file_name}`, as ChatGPT passes it |
| `description` | `string?` | no | file name without extension | Description (caption) |
| `date` | `string?` | no | — | Date of the photo or document |
| `attachTo` | `FlexibleMediaLinkList?` | no | — | Records to show the media on: Gramps IDs (`I`, `F`, `E`, `P`, `S`, `C`) or handles, or `{ref, region, attributes}` objects |
| `citationHandles`, `noteHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Links on the media record itself |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes, each with optional citations, notes and private flag |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateMedia`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update media metadata, or replace the stored file with `filePath` from an
upload folder or `file` attached in the chat. The new file is checked like in
`CreateMedia`; a file identical
to the stored one uploads nothing, and a file another media record already
holds is rejected. The date and file are checked before anything is saved.
With `isPrivate: true` the record becomes private before the replacement is
sent. If the transfer fails before Gramps Web stores the new file, the old
file stays on the private record. Repeat the update to finish the replacement.
`attachTo` shows the media on more records, whole or as a region, like in
`CreateMedia`; it works alone, without saving the media record. To take the
media off a record, use that record's update tool with `mediaHandles` and
`linkMode: "remove"`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `handle` | `string` | yes | — | Media handle |
| `description` | `string?` | no | — | Description |
| `date` | `string?` | no | — | Date text; omit to keep the current date, an empty string removes it |
| `noteHandles`, `tagHandles`, `citationHandles` | `FlexibleHandleList?` | no | — | Linked handles |
| `attributes` | `FlexibleAttributeList?` | no | — | Attributes, each with optional citations, notes and private flag |
| `isPrivate` | `bool?` | no | — | Private flag |
| `filePath` | `string?` | no | — | Replacement file inside an upload folder; omit it and `file` to keep the file |
| `attachTo` | `FlexibleMediaLinkList?` | no | — | Records to show the media on, as in `CreateMedia`; not affected by `linkMode` |
| `file` | `FileReference?` | no | — | Replacement file attached in the chat, as in `CreateMedia`; give `filePath` or `file`, not both |

#### Files attached in the chat

`create_media` and `update_media` name `file` in their `openai/fileParams`
metadata. A client that supports it, such as ChatGPT, fills the argument with
the file the user attached in the chat: a temporary `download_url`, a
`file_id`, and usually `mime_type` and `file_name`. The server downloads it
only when `GRAMPS_MEDIA_UPLOAD_HOSTS` allows the link's host (or a parent
domain of it, or an entry with a `*` in its first label matches it), only
over HTTPS, and follows at most 3 redirects, each checked the same way.
It connects only to public addresses, sends no credentials or
cookies, gives up after 60 seconds, and stops reading at
`GRAMPS_MEDIA_UPLOAD_MAX_BYTES`. The type is judged by content, not by
`mime_type`, and the default description is `file_name` without its
extension. Errors name the link's host, never the link, since download links
are signed. With only upload folders set, `file` and `openai/fileParams` are
left out of `tools/list`; with only upload hosts set, `filePath` is left out
and `create_media` requires `file`.

In ChatGPT on the web, `file` works with
`GRAMPS_MEDIA_UPLOAD_HOSTS=oaiusercontent.com,oaisdmntpr*.blob.core.windows.net`:
ChatGPT serves attached files from regional Azure storage hosts that change
from one file to the next.

---

## Repository (`RepositoryTools.cs`) — 2 tools

### C — `CreateRepository`
Create a repository: an archive, library, church, website, or other holder of
sources.  **Prerequisites:** `gramps://types`.  Call `list_objects('repositories')`
first to avoid entering one holder twice, and change an existing repository with
`UpdateRepository`. Sources link to the repository afterwards through
`repositoryHandles` on `CreateSource` or `UpdateSource`, which also carry the
call number. `noteHandles` and `tagHandles` only link existing notes and tags.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `name` | `string` | yes | — | Name |
| `repoType` | `string?` | no | — | Repository type, such as `Archive`, `Library`, `Church`, or `Web site`; Gramps stores `Library` when omitted |
| `address` | `string?` | no | — | Postal address as one line, stored as the street of the repository's address |
| `addresses` | `FlexibleAddressList?` | no | — | Addresses with separate fields (street, locality, city, county, state, postal code, country, phone), in the same forms as on `CreatePerson`; not together with `address` |
| `url` | `string?` | no | — | Website, stored as the repository's Web Home link |
| `urls` | `FlexibleUrlList?` | no | — | Links, each with a type (`Web Home`, `E-mail`, …) and an optional description, in the same forms as on `CreatePerson`; not together with `url` |
| `noteHandles`, `tagHandles` | `FlexibleHandleList?` | no | — | Existing notes and tags to link |
| `isPrivate` | `bool` | no | `false` | Mark private |

### U — `UpdateRepository`
`linkMode: "replace" | "add" | "remove"` applies to supplied link lists; see [Incremental link updates](#incremental-link-updates).

Update a repository (same field set, all optional). `addresses` and `urls`
replace every stored address or link with the ones given, and `[]` removes
them. `address` and `url` each replace every stored address or link with one,
as on create, and an empty string removes them. `address` and `addresses` are
not given together, nor are `url` and `urls`. A change shows on every source
that lists the repository.

---

## Tag (`TagTools.cs`) — 2 tools

Tags have no Gramps ID. Their color is stored as `#rrggbb`, the form Gramps
Web and Gramps desktop read; both tools accept six hex digits with or without
`#` and reject anything else before saving.

### C — `CreateTag`
Create a tag.  Call `list_objects('tags')` first to avoid duplicates, and keep
names distinct: filters such as `HasTag` find tags by name, and `UpdateTag`
rejects a name another tag uses.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `name` | `string` | yes | — | Display name |
| `color` | `string` | no | `"000000"` | RRGGBB, with or without `#`; stored as `#rrggbb` |
| `priority` | `int` | no | `0` | Sort priority |

### U — `UpdateTag`
Rename a tag or change its color or priority; every record carrying the tag
shows the change. Which records carry it is stored on the records and changes
through their `tagHandles`. A name another tag already uses, ignoring case, is
rejected, because Gramps filters such as `HasTag` find tags by name. The
header reports the stored `name`, `color` and `priority`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `handle` | `string` | yes | — | Tag handle or exact name (a name that differs only in case is accepted when one tag matches) |
| `name` | `string?` | no | — | New name; empty is rejected |
| `color` | `string?` | no | — | New color, RRGGBB with or without `#` |
| `priority` | `int?` | no | — | New sort priority |

---

## Record batch (`RecordBatchTools.cs`) — 1 tool

### C — `CreateRecords`
Create many linked records in one call, such as a family from one metric-book
entry: its source and citation, the events, the people and the family. The
tool sends them to Gramps Web's `POST /api/objects/`, which saves them in one
transaction, so either every record is created or none is.
`get_recent_changes` lists the call as `Add multiple objects`, and one
`undo_change` on it removes every record again.

Each record takes the arguments of its create tool, plus an optional `key`:
letters, digits, `_` and `-`, up to 64, unique in the call. Other records of
the call link to it by writing `"#key"` wherever they take a handle: a
citation's `sourceHandle`, an event's `citationHandles` or `placeHandle`, a
person's `eventRefs` (`"#birth"`, `"#marriage::Witness"`), a family's
`fatherHandle`, `motherHandle`, `childRefs` and `eventRefs`, a source's
`repositoryHandles`, a place's `enclosedBy`, and the `citation_list` and
`note_list` of an attribute, a child link or an event link. Existing records
are linked as in the create tools, by handle or, where the create tool takes
one, by Gramps ID. A `"#key"` must name a record of the call of the class the field
links to; media and tags are not created here, so `mediaHandles` and
`tagHandles` take existing handles only.

A key is local to one `create_records` call. To link the new record in a
later call, use the handle returned for that key. For example, pass the
note's returned handle in `update_source.noteHandles`.

People have no `familyHandles` or `parentFamilyHandles`: they join families
through the family's `fatherHandle`, `motherHandle` and `childRefs`. Gramps
Web saves the families after the people and writes the link back to each
father, mother and child, existing people included. A link from an existing
record to a new one, such as a new event on an existing person or a new child
of an existing family, is made afterwards with `update_*` and `linkMode: "add"`.

Every record is checked before anything is saved, with the same checks as its
create tool (types, dates, names, handles), and an error names the record:
`people[1] (key petr): …`. A call holds 1–50 records.

Each new person is checked for duplicates as in `create_person`, but not
against the other people of the call. A possible duplicate of any of them
stops the whole call before saving: the reply header carries `type:
Transaction`, `action: refused` and `duplicates`, then the candidates per
record and the `notDuplicateOf` to add to each record that is someone else.
Existing parents for the same-parents test come from the call's families
that list the person in `childRefs`. Similar people come after the saved
records, with the new person's handle for `merge_objects`. Other record
types are not checked for duplicates.

The reply header carries `type: Transaction`, `action: created` and
`records`. The body lists each record in saving order with its handle, Gramps
ID and key, then the existing people that now link back to a new family, the
events, citations and notes no record of the call links to, and the people in
no new family:

```text
Person: Petrov, Ivan — handle: 19a3c5e0f1d2b4a6c8e0 | gramps_id: I0412 | key: ivan
```

Parameters, each a list of records with the fields of the named create tool
plus `key`:

| Parameter | Records | Notes |
|-----------|---------|-------|
| `repositories` | `create_repository` | — |
| `places` | `create_place` | `enclosedBy` may name a place of the call |
| `sources` | `create_source` | `repositoryHandles` may name repositories of the call |
| `notes` | `create_note` | Linked from other records' `noteHandles` |
| `citations` | `create_citation` | `sourceHandle` may name a source of the call |
| `events` | `create_event` | Linked from people's and families' `eventRefs` |
| `people` | `create_person` | Without `familyHandles` and `parentFamilyHandles`; `notDuplicateOf` per person |
| `families` | `create_family` | Saved after the people, which get the link back |

---

## Search (`SearchTools.cs`) — 2 tools

### R — `Search`
Full-text search across all object types.  Supports `*` wildcards: `Smith*`
also finds `Smithson`. Hits of all types come ranked by relevance; there is no
type filter, so use `ListObjects` for one type. The header
reads `Search Results (Page 1 of 3, Total: 47):`; each row is a one-line
summary such as `Person: …` or `Place: … (City)` followed by
`— handle: … | gramps_id: …`. A page past the last one says so and gives the
total instead of returning nothing.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `query` | `string` | yes | — | Search query (`*` for wildcard) |
| `page` | `int` | no | `1` | 1-based page |
| `pagesize` | `int` | no | `20` | Page size (max 100) |

### R — `ListObjects`
Paginated list of one object type with optional filtering. The header reads
`PEOPLE (Page 1 of 5, Total: 93)`; rows are numbered across pages and use the
same summary and `handle | gramps_id` suffix as `search`. An empty page returns
`No <objectType> found.`

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `objectType` | `string` | yes | — | `people`, `families`, `events`, `places`, `sources`, `citations`, `repositories`, `notes`, `media`, `tags` |
| `page` | `int` | no | `1` | 1-based page |
| `pagesize` | `int` | no | `20` | Page size (max 100) |
| `grampsId` | `string?` | no | — | Filter by Gramps ID (I0001-style); not together with `rules` |
| `sourceHandle` | `string?` | no | — | For citations only: filter by source (handle or Gramps ID); a source the tree lacks returns `Source not found` with a hint instead of an empty list |
| `gql` | `string?` | no | — | Gramps QL expression, only before Gramps Web API 3.26: `=` for equality (`==` is a syntax error), text in double quotes, types as numbers (`type.value = 12` for Birth) |
| `rules` | `object \| array \| string?` | no | — | Gramps filter rules, applied on the server; field values through `MatchesQuery`; not for tags |
| `sort` | `string?` | no | — | Sort field (prefix `-` for descending) |

`rules` selects records with the filter rules of Gramps itself, which can
follow kinship where a field filter cannot: ancestors or descendants of a person,
everyone related to someone, people with no family links. A filter is
`{"function": "and", "invert": false, "rules": [...]}`, where `function` is
`and` (the default), `or` or `one`, `invert: true` keeps the records that do
not match, and each rule is `{"name": "IsAncestorOf", "values": ["I0001", true]}`
with one value per label of the rule, in order, and an optional
`"regex": true`. The array of rules alone, a single rule, and the same JSON as a
string are read too. An item of `rules` can be a nested filter; with
`"namespace"` it matches the records each listed one links to: from people
`Event` or `Family`, from families `Event` or `Person`, from events `Place`,
from citations `Source`, from sources `Repository`. Filters nest at most five
levels deep. A saved filter of the tree is the rule `MatchesFilter` with its
name.

```text
list_objects(objectType: "people", rules: {"rules": [{"name": "Disconnected"}]})
list_objects(objectType: "people", rules: {"invert": true, "rules": [{"name": "IsRelatedWith", "values": ["I0001"]}]})
list_objects(objectType: "people", rules: [{"namespace": "Event", "rules": [{"name": "HasType", "values": ["Residence"]}]}])
```

The shape, keys and namespaces are checked before the request, with the path
of the faulty item (`Invalid rules at rules[0]: …`). A rule name Gramps Web
does not know is named with the closest known one
(`Unknown filter rule: IsRelatedwith for people (did you mean IsRelatedWith?)`),
and a rule Gramps cannot evaluate keeps the server's reason
(`Gramps Web could not apply the rules: …`). Values are not checked: a Gramps
ID, tag or saved filter name the tree does not have matches nothing, so an
empty result with rules says to check those values. Gramps Web reads `true`
and `false` as `1` and `0`. `get_reference(topic: "filter-rules", section: "people")`
lists the rules of a type with their values, and the tree's saved filters.

Field values are filtered with the rule `MatchesQuery` (Gramps Web API 3.23
or later), whose one value is a GOQL expression: Python-like, with `==` for
equality, `and`, `or`, `not`, text in single quotes, `len(list)` for the
length of a list and named constants for types.

```text
list_objects(objectType: "people", rules: [{"name": "MatchesQuery", "values": ["primary_name.first_name == 'Anna' and len(media_list) >= 1"]}])
list_objects(objectType: "events", rules: [{"name": "MatchesQuery", "values": ["type.value == EventType.BIRTH"]}])
```

`gql` is the older field filter, Gramps QL, which Gramps Web API 3.26 removed.
Before 3.26 it is applied together with `rules` and a record must match both;
from 3.26 on the server refuses it and the tool answers with the
`MatchesQuery` form instead of the server's `Unknown field`. The citations
of a source (`sourceHandle`) are filtered with `MatchesQuery`
(`source_handle == '…'`, joined to the caller's rules) from API 3.23, and with
`gql` on older servers.

---

## System (`SystemTools.cs`) — 2 tools

### R — `GetRecentChanges`
Recent transaction history, newest first, under the header
`RECENT CHANGES (20 of 512, newest first)`. Each transaction row shows its UTC
commit time, description, user, an `(undo)` marker for undo transactions, and
`[transaction: id]`, the number `undo_change` takes. Below it, each changed object appears as `Added`,
`Updated`, `Deleted`, or `Changed` with its class and handle, up to 10 objects
per transaction followed by `(+N more changes)`. A link that an edit adds or
removes, which Gramps records as a reference change, appears as
`Added Reference from [handle: …] to [handle: …]`.

With `identifier` it shows one record's own history instead, from its first
save, under the header `RECORD HISTORY (2 of 2 changes, newest first)` and the
record's type, Gramps ID, label and handle. Each change gives its UTC time,
`Added`, `Updated` or `Deleted`, the user and `[transaction: id]`, then up to
12 fields it changed, followed by `… (+N more fields)`:

- an update shows `field: before → after`, such as
  `primary_name.first_name: "John" → "Johann"`; a link list shows
  `added` and `removed` links and `reordered`, a long text the number of
  characters and an excerpt around the first difference, and a change of a
  note's formatting alone `text formatting changed`;
- an added or deleted record lists the fields that hold a value;
- links name the linked record, such as
  `event_ref_list: added Birth — 1890 [handle: …] (role: Primary)`, and the
  path names an event or other linked record by its label, such as
  `event_ref_list[Birth — 1890].role: Primary → Witness`;
- types, gender and confidence show by name, dates as text.

A deleted record keeps its history under its handle (with `objectType`),
which the transaction that deleted it shows; its Gramps ID no longer finds it.
A record without changes in the history gets a message that edits made in
Gramps desktop are not in it. Record history needs Gramps Web API 3.22 or
later; an older server gets a validation error that says so.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | `int` | no | `20` | Number of transactions, or with `identifier` of the record's changes (clamped 1–100) |
| `identifier` | `string` | no | — | Show this record's history instead: a Gramps ID or a handle |
| `objectType` | `string` | no | — | The record's type, needed with a handle or a Gramps ID in a custom format: `person`, `family`, `event`, `place`, `source`, `citation`, `note`, `media`, `repository` or `tag`; only with `identifier` |

### R — `GetBookmarks`
The records bookmarked in the tree, under the header `BOOKMARKS (5)`, with
one section per type that has any (`People (2):`, `Families (1):`, …) and each
record as its one-line summary with `[handle: …]`. Bookmarks belong to the
tree and are shared by all its users; they are set in Gramps Web or Gramps
desktop, not through this server. All bookmarks come in one response, without
paging: types in the order above, records in the tree's bookmark order without
repeats, and a record that cannot be read as its bare handle (as are records
past 200 of one type). A tree without bookmarks gets `No bookmarks
in this tree.`

---

## Undo (`UndoTools.cs`) — 1 tool

### U — `UndoChange`
Undo one transaction of the edit history through Gramps Web's undo endpoint,
named by the number `get_recent_changes` shows as `[transaction: N]`. Records
the transaction added are deleted, records it updated get their earlier version
back, and records it deleted are restored with the same handles and Gramps IDs.
Gramps Web applies the undo as one new transaction, all or nothing, described
as `Undo transaction N: <description>`; `get_recent_changes` lists it, and
`undo_change` can revert it in turn.

Before writing, the tool looks for conflicts, and any conflict refuses the undo
with nothing changed:

- Gramps Web's own check: a record changed or deleted again after the
  transaction, or a deleted record that exists again;
- a record the undo would delete that records outside the transaction now link
  to;
- an earlier version to restore that links a record which no longer exists.

The two link checks run for transactions of up to 200 records; larger ones
rely on Gramps Web's check alone. The refusal names each conflicting record
and advises undoing the later transactions first, newest first, or passing
`force=true` after the user separately confirms. A forced undo overwrites the
later changes to those records and may leave links dangling.

Gramps Web before API 3.23 (images before 26.10) undoes a deletion only with
`force=true`: its check reports the deleted record as changed. The tool reads
the version from `/api/metadata/`; when nothing else conflicts, the refusal
says that `force=true` would apply exactly the listed changes, so the user can
confirm it or update Gramps Web.

With a task queue, Gramps Web runs the undo in the background. The tool waits
up to 45 seconds for the task; a task still running returns `action: pending`
with its `task` id and the advice not to call `undo_change` again for it.

When the client supports MCP elicitation, the user confirms the undo in a
[dialog](#confirmation-dialogs) that lists what it does to each record and,
with `force=true`, the conflicts it overrides. Dry runs and refusals do not
ask.

The reply header carries `type: Transaction`, `action` (`undone`, `checked`
for `dryRun`, `refused`, `pending`, `unchanged` for a transaction that
changed only links, or `declined`, `cancelled` and `not_confirmed` when the
user did not confirm), `transaction`, the undo's own `undo_transaction` once
found, and `conflicts`. The body names the transaction and each change, up to
10 records followed by `(+N more records)`; deleted records are named from
their stored version with their Gramps ID.

```text
undo_change(transactionId: 412, dryRun: true)
undo_change(transactionId: 412)
```

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `transactionId` | `int` | yes | — | The transaction to undo, from `get_recent_changes` |
| `dryRun` | `bool` | no | `false` | List the changes and conflicts without writing |
| `force` | `bool` | no | `false` | Undo despite conflicts, only after a separate confirmation |

---

## Tool count summary

| Domain | R | C | U | D | Total |
|--------|---|---|---|---|-------|
| Timeline | 1 | 0 | 0 | 0 | 1 |
| Person | 2 | 1 | 1 | 0 | 4 |
| Family | 0 | 1 | 1 | 0 | 2 |
| Event | 0 | 1 | 1 | 0 | 2 |
| Place | 0 | 1 | 1 | 0 | 2 |
| Source | 0 | 1 | 1 | 0 | 2 |
| Citation | 0 | 1 | 1 | 0 | 2 |
| Note | 0 | 1 | 1 | 0 | 2 |
| Media | 1 | 1 | 1 | 0 | 3 |
| Repository | 0 | 1 | 1 | 0 | 2 |
| Tag | 0 | 1 | 1 | 0 | 2 |
| RecordBatch | 0 | 1 | 0 | 0 | 1 |
| Object | 1 | 0 | 0 | 1 | 2 |
| Duplicate | 1 | 0 | 0 | 0 | 1 |
| Merge | 0 | 0 | 1 | 0 | 1 |
| Search | 2 | 0 | 0 | 0 | 2 |
| System | 2 | 0 | 0 | 0 | 2 |
| Reference | 1 | 0 | 0 | 0 | 1 |
| Undo | 0 | 0 | 1 | 0 | 1 |
| **Total with media access and upload enabled** | **11** | **11** | **12** | **1** | **35** |

With the default `GRAMPS_MEDIA_RESOURCES_ENABLED=false`, `read_media` and
`create_media` are hidden: the default catalog contains 33 tools in read/write
mode. With media access enabled, `create_media` also needs
`GRAMPS_MEDIA_UPLOAD_DIRS` or `GRAMPS_MEDIA_UPLOAD_HOSTS`. Read-only mode publishes 11 tools
with media access enabled, or 10 with it disabled.

## Prerequisites for write tools

Before calling create/update tools, agents should call discovery tools to
learn valid values.  Type strings are also validated server-side by
`TypeCache`, which returns helpful error messages with suggestions on typos.

| Resource | When useful |
|----------|-------------|
| `gramps://types` | Before setting any type/role/origin string (server validates, but checking first avoids round-trip errors) |
| `gramps://input-guide` | Before any `date`, `Flexible*`, or structured name parameter (covers dates, structured fields, and name schema) |

Clients without MCP resource support can use `get_reference(topic: "types")` or
`get_reference(topic: "input-guide", section: "dates")` instead.
For structured write fields, request only the relevant subsection, such as
`get_reference(topic: "input-guide", section: "structured_fields.addresses")`.

## Delete safety

`delete_object` checks for backlinks before deleting. If the object is
referenced by other objects, deletion is **blocked** unless `force=true`, and
with it Gramps Web removes those links in the same transaction. Only the
places inside a deleted place keep a link to the missing place, so change
their `enclosedBy` with `update_place` before deleting it. A deletion can be
reverted with `undo_change`, which restores the record with its handle, Gramps
ID and its own links, and the links removed from other records. `merge_objects` deletes the duplicate
only after moving every link to the kept record, so it leaves no dangling
references, and `undo_change` with its transaction restores the duplicate.

## Confirmation dialogs

`delete_object`, `merge_objects` and `undo_change` ask the user, not the
model, before they change the tree, through MCP elicitation. The client shows
the question with a single checkbox, `confirm`, unticked by default:

```text
Delete Note N0012: [General] Born in Tver?

The change history keeps it: undo_change can restore it later.
```

```text
Merge Person I0107 into I0042?

  • Keep I0042: Petrova, Anna Ivanovna
  • Merge into it and delete I0107: Petrova, Anna

The kept person keeps their primary name, gender, birth and death; …

The change history keeps the duplicate: undo_change can undo the merge later.
```

Only an accepted dialog with the box ticked goes ahead. Accepting without the
box or declining returns `action: declined`; closing the dialog returns
`action: cancelled`. Both replies say that nothing was changed and tell the
model to wait for the user before calling again. A decline with no answer
that comes back within 250 ms was never shown to the user: some clients
declare elicitation but decline every dialog at once, such as the Code tab of
the Claude desktop app. The server treats such a client as one without
elicitation, so `when-supported` goes ahead and `required` returns
`action: not_confirmed`. The tool reads the record
(both records for a merge, or the transaction's conflicts) again after the
answer, and refuses with `action: refused` if it changed while the user was
deciding. The tools ask only before writing: invalid arguments, a backlink
refusal without `force`, a merge Gramps would refuse, `dryRun` and a conflict
refusal return without a dialog.

`GRAMPS_CONFIRMATION` chooses when to ask:

| Value | Behavior |
|-------|----------|
| `when-supported` (default) | Asks when the client declares form elicitation; otherwise, or when the client declines at once without showing the dialog, the tools work as before and rely on the confirmation in chat. |
| `required` | Asks as above; a client without elicitation, or one that declines at once without showing the dialog, gets `action: not_confirmed` and nothing changes. |
| `off` | Never asks. |

The server logs once per client, at Information, whether it asks, and logs
each answer. Stateless Streamable HTTP (`MCP_STATELESS=true`, the default for
`http`) cannot send requests to the client, so there the server never asks,
and with `required` it refuses every delete, merge and undo; set
`MCP_STATELESS=false` to confirm over HTTP. All three tools also carry the
`anthropic/requiresUserInteraction` tool meta, whatever `GRAMPS_CONFIRMATION`
says, so clients that honor it ask for their own permission first and keep
these tools out of unattended runs;
[`GRAMPS_REQUIRE_USER_INTERACTION=false`](CONFIGURATION.md#confirming-deletes-merges-and-undos)
leaves it out. The tool call lasts until the user answers; if the client
cancels the call first, nothing changes.

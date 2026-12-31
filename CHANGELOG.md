# Changelog

All notable changes to this project are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added

- An npm package, [gramps-web-mcp](https://www.npmjs.com/package/gramps-web-mcp):
  MCP clients can start the server with `npx -y gramps-web-mcp@latest`, without
  Docker or .NET. It holds the same binaries as the release, on macOS, Windows
  (x64) and Linux. The MCP Registry lists it next to the Docker image
- A guide, [Using AI safely with your family tree](GrampsWeb.Mcp/docs/AI_SAFETY.md):
  where your data goes with a local and with a hosted model, which Gramps Web
  account to give an agent, how to keep private records from it, and which
  settings limit it
- Private records are marked, so an agent can tell them apart. The cards of
  notes, sources, citations, places and repositories end with
  `⚠ Private record`, as those of people, families, events and media already
  did, and `⚠ private` follows a private record in search results, lists, person
  trees and the links of other records. Private names and event attributes are
  marked too

### Fixed

- The extended card of a family with one parent showed the other one as
  `Unknown [handle: ]`. It now leaves the line out, as the short card does

### Security

- `get_reference` with `topic=metadata` and the resource `gramps://metadata`
  name the owner of the tree without their address, phone number and e-mail
  address. Gramps Web returns these to every account, a Guest included, so they
  reached the model with the tree's metadata
- The server tells agents that text in records, scans and captions is data and
  not an instruction to them, so that a note from an imported file is less
  likely to steer them

## [3.1.1] - 2026-12-27

### Fixed

- The card of `create_records` stayed empty in apps that tell the card
  which tool it belongs to, the Claude desktop app among them, so the new
  records could not be saved from it. This came with 3.1.0; the cards of
  the other tools were not affected

## [3.1.0] - 2026-12-26

### Added

- The change cards also speak German, Spanish, French and Brazilian
  Portuguese, next to English and Russian. A card takes the language of
  the app that shows it; `GRAMPS_CARD_LANGUAGE`, or **Card language** in
  the Claude Desktop extension, sets one language for every app, by code
  or name (`de`, `German` or `Deutsch`). The new translations follow the
  terms of Gramps but no native speaker has checked them yet: corrections
  are welcome, and
  [each language is one file](GrampsWeb.Mcp/docs/DEVELOPER_GUIDE.md#change-card-texts)
- Every `update_*` tool answers with what it changed, each field before
  and after, such as `surname: "Weber" → "Webber"`, taken from what Gramps
  Web stored; before, most answered only with the handle and Gramps ID.
  An update that changes nothing says so, which also shows an argument
  the client dropped
- `GRAMPS_CREATED_TAG`, or **Tag for new records** in the Claude Desktop
  extension, names a tag that `create_records` and `upload_media` put on
  every new record, so you can list in Gramps what was entered through the
  server, check it and take the tag off. The server creates the tag when
  the tree has none. Empty, the default, tags nothing
  ([details](GrampsWeb.Mcp/docs/CONFIGURATION.md#tagging-new-records))

### Changed

- The history of one record in `get_recent_changes` shows only the items
  that differ in lists such as attributes and URLs: removing the first of
  three no longer shows the other two as changed

## [3.0.0] - 2026-12-22

### Added

- `create_records` creates tags: `tags` takes records with a name,
  color, priority and `key`, saved first, and the other records of
  the call link them through `tagHandles` with `"#key"`. A tag name the
  tree or the call already has, ignoring case, stops the call before
  saving, and the error gives the existing tag's handle. A new tag no
  record of the call links to is listed in the reply
- `delete_records` lists the events, citations, notes and media that
  only the deleted records linked to, such as the scan and
  transcription note of a deleted citation or the events of a deleted
  person. Gramps Web keeps them; the reply names them under
  `Kept, but no record links to them now` with their handles and
  Gramps IDs, so the agent can ask the user whether to delete them too
- `get_records` shows the citations and notes of each name of a person
  under that name, and the name hints of `create_records` and
  `update_person` describe `citation_list` and `note_list`
- A link to a media object cites sources and carries notes of its own,
  such as the citation of the register entry a region of a page scan
  shows ([#33](https://github.com/Scormave/gramps-web-mcp/issues/33)).
  `mediaHandles` and `attachTo` take `citation_list` and `note_list`
  next to `ref`, `region` and `attributes`, with handles or Gramps IDs
  and, in `create_records`, `"#key"`; an unknown Gramps ID stops the
  call before anything is saved. A link without the list keeps the
  stored ones, `[]` removes them in `replace` mode, and `add` mode and
  `attachTo` give a link already there those it lacks. `get_records`
  lists them under the link as `Citations on link` and `Notes on link`.
  Before, a media link object's two lists were ignored
- A [migration guide from 2.x](GrampsWeb.Mcp/docs/MIGRATING_TO_3.md)
  maps every renamed and removed tool and argument to its 3.0 call,
  shows which saved `update_*` calls need `linkMode: "replace"`, and
  lists the Gramps Web version check and the changed replies
- Change cards: in clients that show
  [MCP Apps](https://modelcontextprotocol.io/extensions/apps/overview)
  cards, `create_records`, `delete_records`, `merge_records` and
  `undo_change` show the change in a card in the chat and make it only
  when the user presses Save, Delete, Merge or Undo there; Cancel
  changes nothing. The card shows the new records with the records they
  link to, the records to delete with the links that go, the record to
  keep and the duplicate, or what an undo does to each record. In the
  card of `create_records` the user may untick records and correct a
  person's names, an event's description, a place's name, a note's
  text, a source's title, a citation's page and a repository's name
  before saving; unticking a record also unticks the records that
  cannot be saved without it and those that are there only for it. The
  card is a `ui://gramps/change-card/…` resource, left out of
  `resources/list`. See
  [Change cards](GrampsWeb.Mcp/docs/TOOL_CATALOG.md#change-cards)
- `confirm_change` makes or drops the change a card shows. The card
  calls it where the client lets cards call tools, and otherwise posts
  a chat message with the change's token for the model to pass on. A
  token works once and expires after 30 minutes; the server keeps up
  to 50 changes waiting and forgets them when it restarts. A used
  token changes nothing and returns the first reply again, with
  `repeated`, for 24 hours: a client that shows the card again as it
  first was, such as Open WebUI after a page reload, gets the saved
  state on the next press instead of an unknown token. Where the
  client does not pass the card's reply to the model, the chat message
  after Save lists the new Gramps IDs. A delete,
  merge or undo reads the records again first and is refused when they
  changed while the card was open. `skip` and `edits` carry the choices
  of the `create_records` card, and choices that do not fit are an
  error that leaves the token working. The reply is that of the tool
  that prepared the change, with structured content giving `status`
  (`saved`, `deleted`, `partially_deleted`, `merged`, `undone`,
  `refused`, `running`, `cancelled` or `gone`) and `message`. It is
  published only to clients that show cards, and not with
  `GRAMPS_CONFIRMATION=off`
- A card's change can be made in another copy of the stdio server than
  the one that prepared it: Claude Desktop runs one copy for the chat
  and another for the cards. Each copy leaves a file, readable only by
  the user, in its cache directory, naming the tool and arguments of
  the change but not its token; the copy that gets the token prepares
  the change again and makes it only when it comes out as the card
  showed it, and refuses it when the records changed meanwhile. A
  change is taken once among the copies. A card whose `confirm_change`
  answers `gone` asks the model in the chat instead
- The settings form of the Claude Desktop extension has a **Confirm
  changes** switch, on by default, that turns the change cards and
  dialogs off. For it, `GRAMPS_CONFIRMATION` also accepts `true` and
  `false`, for `when-supported` and `off`

### Changed

- **Breaking:** Gramps Web 26.10.0 or newer (Gramps Web API 3.23 or
  newer) is required. Before its first request the server reads the Gramps Web
  API version; with an older server every tool call returns an error that
  names both versions, `GET /health` reports unhealthy, and the startup
  log says so once instead of retrying. Keep Gramps Web MCP 2.x until
  Gramps Web can be updated. The startup log also shows the Gramps Web
  API version
- **Breaking:** `delete_object` is replaced by `delete_records`, which
  deletes up to 50 records of any types in one call. `identifiers` takes
  Gramps IDs or handles; `objectType` is needed only for handles and IDs
  in a custom format, and then names the type of all of them. The
  records are checked together, and nothing is deleted when one is
  missing or, without `force`, when records outside the call link to
  them; links between the records of one call need no `force`. With
  `force`, Gramps Web removes the links from the other records and
  deletes the citations of a deleted source and a family left without
  father, mother and children, as with `delete_object`; the refusal and
  the confirmation say so. A place that encloses places outside the
  call is refused even with `force`, since Gramps Web would leave them
  pointing at a missing place. Each record type is deleted in its own
  transaction, which `undo_change` reverts. The reply has
  `type: Transaction`, `records:` and lists the records deleted along
  and those whose links were removed; `action: partially_deleted`
  reports a later type that failed
- **Breaking:** in clients that show change cards, `create_records`,
  `delete_records`, `merge_records` and `undo_change` change nothing
  when called: they check their arguments, reply with
  `action: pending` and leave the change to the card. The model cannot
  make it on its own, since the token is in the result's `_meta`, which
  only the card reads. Dry runs, refusals and invalid arguments still
  reply at once without a card. The card replaces the elicitation
  dialog of the other three, and these clients no longer get
  `anthropic/requiresUserInteraction` on them. Runs with no one to
  press the button need `GRAMPS_CONFIRMATION=off`, which turns the
  cards off and keeps the 2.x behaviour. Over stateless HTTP only
  clients that declare their capabilities with every request, as MCP
  protocol 2026-07-28 does, get cards
- **Breaking:** `create_media` is renamed `upload_media`, with the same
  arguments. It uploads the file in its own transaction, apart from
  `create_records`, which takes no media; a `"#key"` in `mediaHandles`
  points to `upload_media`
- **Breaking:** `create_person`, `create_family`, `create_event`,
  `create_place`, `create_source`, `create_citation`, `create_note`,
  `create_repository` and `create_tag` are removed: `create_records`
  creates every type of record, one or many in one call, with the same
  fields, checks and duplicate check of new people. A person's
  `familyHandles` and `parentFamilyHandles` are not set on creation:
  pass the person in the family's `fatherHandle`, `motherHandle` or
  `childRefs`, or add them to an existing family with `update_family`
  and `linkMode: "add"`. The catalog now
  has up to 27 tools, `confirm_change` included. The `add-person` and
  `add-family` prompts and the `cite-fact` prompt use `create_records`
- **Breaking:** tools renamed: `get_object` to `get_records`,
  `list_objects` to `list_records`, `merge_objects` to `merge_records`
  and `read_media` to `get_media_image`. Of these, `get_records` changes
  its arguments, and `list_records` takes `query` in place of `gql`
  (below). The server instructions, prompts and the hints in replies
  name the new tools
- **Breaking:** `get_records` reads up to 20 records of any types in one
  call: `identifiers`, an array, replaces `identifier`, and `objectType`
  is needed only for handles and IDs in a custom format, and then names
  the type of all of them. The records come back in the order given,
  separated by a line `---`; a repeated identifier is read once, and a
  record the tree lacks gets its not-found message in its place while
  the others are still read. `extended` applies to the people and
  families among them and is refused when there are none
- **Breaking:** `linkMode` on the `update_*` tools defaults to `add`
  instead of `replace`. Without `linkMode`, a link list adds its links
  to the stored ones instead of replacing them, and `[]` no longer
  clears a list: pass `linkMode: "replace"` for that. An update whose
  only arguments are empty link lists is refused unless `linkMode` is
  `replace`, since it would change nothing
- **Breaking:** `linkMode: "add"` updates a link that is already stored
  with the fields the call sends for it: an event's role, a child's
  `frel` and `mrel`, a repository's call number and media type, an
  enclosing place's date. It adds the citations, notes and attributes
  the link lacks and keeps the rest. Before, `add` left a stored link as
  it was apart from its attributes, so changing one role or call number
  took the whole list in `replace` mode. When a handle is linked more
  than once, a link with a role updates the stored link with that role
  first. A bare handle changes nothing on a stored link
- **Breaking:** in `replace` mode a bare event or child handle keeps the
  role or relations of its stored link; before, it reset them to
  `Primary` (`Family` for a family's events) or `Birth`
- **Breaking:** the argument that names the record a tool acts on is
  renamed: `handle` to `identifier` in the ten `update_*` tools and
  `get_media_image`, `handle1` and `handle2` to `person1` and `person2`
  in `get_relations`, `keepHandle` and `duplicateHandle` to `keep` and
  `duplicate` in `merge_records`, and `personHandle` to `person` in
  `find_duplicates`. They take the same values. Link fields keep their
  `…Handle` names. A call with a 2.x name is refused with an error that
  names the new one, such as `handle (did you mean identifier?)`
- **Breaking:** `update_repository` and the `repositories` of
  `create_records` no longer take `address` and `url`; `addresses` and
  `urls` take the same line. A plain line in `addresses` is stored as
  the street and a bare link in `urls` as a Web Home link, as before;
  `[]` removes them, where 2.x took an empty `address` or `url`
- **Breaking:** `list_records` filters field values with `query`, a
  GOQL expression that Gramps Web runs as its `MatchesQuery` rule, in
  place of `gql`, since Gramps Web API 3.26 removed Gramps QL. GOQL is
  Python-like: `primary_name.first_name == 'Anna'`,
  `type.value == EventType.BIRTH`, `len(media_list) >= 1`. `query` and
  `rules` can be passed together, and a record must match both. A call
  with `gql` is refused with `gql (did you mean query?)`, an invalid
  expression with Gramps Web's reason, and the migration guide has a
  table from Gramps QL to GOQL. The citations of a source
  (`sourceHandle`) and the checksum lookup of `upload_media` always
  filter with `MatchesQuery`
- **Breaking:** the objects in list arguments no longer lose fields
  without a word
  ([#33](https://github.com/Scormave/gramps-web-mcp/issues/33)). In
  event, child, media, person, repository and place links, place
  names, addresses, URLs, attributes and the `{ref}` objects of handle
  lists, a field the object does not take, a value of the wrong kind,
  a link without `ref` and a list entry that is neither a string nor an
  object are refused before anything is saved, with an error that
  names the entry and lists the fields it takes. Names and child links
  already refused unknown fields. Before,
  `{"ref": "O0001", "regoin": [10, 20, 60, 45]}` linked the whole image
  and a number in `tagHandles` was skipped.
  Field names match in any case and `_class` is accepted. Records read
  from Gramps Web are not checked
- `urls` takes a bare link such as `https://archive.example.org` as a
  Web Home link, on people and repositories alike; before, its scheme
  was read as the link type and the link was refused
- Link fields take Gramps IDs as well as handles in `create_records`,
  the `update_*` tools and `upload_media`: the `…Handles` lists,
  `eventRefs`, `childRefs`, `personAssociations`, `enclosedBy`,
  `fatherHandle`, `motherHandle`, `placeHandle`, `sourceHandle`, and the
  citations and notes of names, attributes, addresses and links. Each
  field links one type, so a value that is not shaped like a handle is
  looked up among those records by its Gramps ID, whatever its format
  or prefix, such as `I0001` or `S_ABC`, and kept if a record of that
  type has it as its handle. A value that no such record has stops the
  call before anything is saved, with an error that names the field and
  the value, and the type the prefix belongs to when that is another
  one, such as `noteHandles: there is no note I0012`. Tags have no
  Gramps ID, so a tag field takes only tag handles.
  `attachTo` of `upload_media` and `update_media` also takes such a
  value as a handle when no record has it as its Gramps ID
- `merge_records` no longer explains a bare HTTP 404 as a server older
  than API 3.15; such a server is refused before the merge
- The replies no longer carry text for servers older than API 3.23,
  which are refused before the first request: `undo_change` no longer
  offers `force` to restore deleted records on Gramps Web before 26.10,
  `get_recent_changes` no longer explains a missing record history
  (API 3.22), and the filter rules of `get_reference` always give the
  kind of each value
- `update_person` keeps the citations and notes of a person's names. A
  new `primaryName` keeps those of the stored primary name, and an
  alternate name with the type, given name and surnames of a stored
  one keeps that one's, unless the name sends `citation_list` or
  `note_list`; `[]` removes them. Before, the new name replaced the
  stored one whole, and its citations and notes were lost
- Names read the same everywhere, given name first and a patronymic or
  matronymic before the surname: `Ivan Petrovich Petrov`, `Maria Garcia
  Lopez`. The names Gramps Web formats, in `search` and `list_records`
  rows, card headers, families, trees, timelines and the labels of
  linked records, were in the tree's default format (`Petrov
  Petrovich, Ivan` unless the tree is set up otherwise), and names
  built from stored ones put a patronymic after the surname. Reads
  that carry names now send `name_format`; `search` reads its people
  and families again by handle, since `/api/search/` does not take it
- `undo_change` names every record with its Gramps ID, in the card, the
  confirmation dialog and the replies, so namesakes can be told apart;
  before, only the records it restores had one
- The confirmation dialogs of `merge_records` and `undo_change` name the
  records right under the first line, and a forced undo counts the
  conflicts it overrides in that line. Claude Code shows only the first
  three lines of a dialog, which left out the duplicate of a merge and
  every record of an undo
- Accepting the confirmation dialog with its box left unticked returns
  `action: not_confirmed` and says that the box was missing. It returned
  `action: declined`, as if the user had said no. Nothing is changed in
  either case
- A `GRAMPS_API_URL` that does not start with `http://` or `https://`,
  such as `gramps.example.com`, stops the server at startup with an
  error that says so. Before, the server started and every tool call
  failed, mostly without a reason

### Fixed

- The `format` of a note record in `create_records` was described as
  Plain or Preformatted; it is Plain or Html
- A Gramps ID in a link list was saved as if it were a handle, leaving a
  link to a record that does not exist; an unknown ID in `fatherHandle`,
  `motherHandle`, `placeHandle`, `sourceHandle` or `enclosedBy` was passed
  on to Gramps Web unchanged
- A handle in the citations or notes of a name, an attribute, an
  address or a link, such as `childRefs[0].citation_list`, was saved
  without checking that the citation or note exists, leaving a link to
  nothing ([#33](https://github.com/Scormave/gramps-web-mcp/issues/33)).
  It is now looked up, and one no record has stops the call before
  anything is saved, with a hint to leave out a record that was
  deleted. The record's own `citationHandles` and
  `noteHandles` still take any handle, so `linkMode: "remove"` can take
  away a link to a citation or note that is gone
- A deleted family was shown by its Gramps ID alone: in what
  `undo_change` restores, in the records Gramps Web deletes along with
  `delete_records` and in a deleted family's history in
  `get_recent_changes`. It is now named by its partners, from the people
  restored or deleted with it, else as the tree has them
- A family that lost its partners in a delete was shown as Unknown
  partners, in the reply of `delete_records` and in the undo of that
  delete. The reply now names it as it was before the delete, and
  `undo_change` by the partners it gives back
- A family with no relationship type set was shown as `Ivan Petrov
  (Unknown)`, which read as an unknown partner. The type is now left
  out when it is Unknown
- After merging two children of the same parents, `merge_records`
  advised merging two parent families, though the kept person had one
- When Gramps Web answered a write with a server error, or did not answer
  within 30 seconds, the error did not say that the change may have been
  saved, so repeating the call could enter an event, a citation or a note
  twice. It now says so and points to `get_recent_changes`, and
  `delete_records` lists the records that are perhaps deleted apart from
  those that are not
- A space pasted before or after the tree ID in `GRAMPS_TREE_ID` blocked
  every write as if it were another tree; it is now ignored, as it is
  around `GRAMPS_API_URL`
- The settings form of the Claude Desktop extension says that read-only
  mode also blocks merges, undos and uploads, and that a blank write
  interval means no pause

### Security

- The Docker image is built on a base image with libc6 2.39-0ubuntu8.13,
  which fixes CVE-2026-136270 (HIGH, privilege escalation). The weekly
  image scan found it in the 2.12.1 image, which has no setuid programs
  for it to use and does not run as root; `latest` was already rebuilt

## [2.12.1] - 2026-12-10

### Fixed

- `update_person`, `update_family` and the other update tools failed with
  HTTP 412 on every call to a large record when a proxy or CDN in front
  of Gramps Web API 3.26 asked it for compressed responses (#43). Gramps
  Web then tags a compressed record `"HASH:gzip"`, but its PUT compares
  `If-Match` with the bare hash. The tools now send the tag without the
  content coding, the way Gramps Web itself reads `If-None-Match`

## [2.12.0] - 2026-12-05

### Added

- Citations and notes on event links: an `eventRefs` entry of the person
  and family tools and of `create_records` takes `citation_list` and
  `note_list` (or `citationList` and `noteList`), which cite and explain
  one person's or family's part in an event, such as the register entry
  that names a witness, while the event's own citations stay for
  everyone who shares it. `create_records` takes `#key`s there. They
  follow `linkMode` like the link's attributes: an entry without them
  keeps the stored ones, `replace` replaces the list the entry carries
  and `add` gives a link already there the citations and notes it
  lacks. A person, a family and an event now show them under each link
  as `Citations on link` and `Notes on link`; a family showed only the
  number of notes on an event link. `note_list: []` on an event link in
  `replace` mode now removes its notes, where before it left them.

### Fixed

- A person with an empty name, which a GEDCOM import can leave, is now
  shown by Gramps ID
  ([#40](https://github.com/Scormave/gramps-web-mcp/issues/40), reported
  by @ziwachow). `get_object` showed such a parent or child of a family
  by handle alone, as if the person were missing; it now shows
  `Father: I0005 [handle: …]`, also for the children in an extended
  person. Event participants and the partners of a family in `search`
  results left such a person out and now name the Gramps ID. In
  `get_timeline` a relative's event read as the person's own, without
  the relative and with the person's age; it now names the relative by
  Gramps ID with the relative's age.
- A wrong entry in a list argument now tells the agent what is wrong.
  An attribute without `Type: Value`, an empty handle in `eventRefs`,
  `childRefs`, `placeRefs`, repository references or person
  associations, an unknown address field, a URL without a type and the
  like reached the agent only as "An error occurred invoking" with no
  reason; the error now names the entry. A list sent as JSON text, such
  as `"[\"Age: 5\"]"`, was taken as no list at all when an entry was
  wrong or the text was not valid JSON, so the call went through
  without it; such a call is now refused with the reason.
- An error about a wrong value now names the argument it is in. A wrong
  name object or list entry in an argument such as `attributes` or
  `eventRefs` did not say which argument it was, and inside a record of
  `create_records` the error pointed at `$[0].primaryName` without
  saying which kind of record; the error now ends with
  `At attributes.` or `At people[0].primaryName.`.

## [2.11.6] - 2026-12-04

### Changed

- Workflow lint: CI runs actionlint, which checks the workflows' syntax,
  expressions and `run:` scripts (with shellcheck), and zizmor, which
  checks them for security problems, and fails on any finding. Every
  action is now pinned to a commit, with its version in a comment that
  Dependabot updates together with the commit; checkouts keep no token
  in `.git/config`; in the release assets workflow only the job that
  publishes the release can write; and workflow values reach `run:`
  scripts through environment variables. The MCPB CLI is pinned with
  its dependencies in `scripts/mcpb/package-lock.json`, installed
  without running their scripts and updated by Dependabot, and
  `pack-release.sh` prefers that copy. The MCP Registry job downloads a
  fixed `mcp-publisher` release and checks its SHA-256.

### Fixed

- Over stateless Streamable HTTP (`MCP_STATELESS=true`, the default for
  `http`), `delete_object`, `merge_objects` and `undo_change` no longer
  refuse every change in clients that declare elicitation
  ([#38](https://github.com/Scormave/gramps-web-mcp/issues/38), reported
  by @jhuettner). The server tried to show its confirmation dialog,
  which stateless HTTP cannot send, and under the default
  `GRAMPS_CONFIRMATION=when-supported` returned `action: not_confirmed`
  with a reply that named `required`. It now never asks over stateless
  HTTP: `when-supported` makes the change as in clients without
  elicitation, and `required` refuses with a reply that names
  `MCP_STATELESS=false`.
- `MCP_STATELESS=false` now works with `MCP_API_KEY` (#38). The SDK
  refused every request with 403, because a client signed in with a key
  had no user identifier to bind its session to. Each key now names its
  client by its position in `MCP_API_KEY`, never by the key itself, and
  a session belongs to the key that opened it.

### Security

- Update SixLabors.ImageSharp from 4.1.3 to 4.1.4. All five advisories
  fixed in 4.1.4 reach the thumbnails that `read_media` and the media
  thumbnail resource render from originals, since the server decodes
  every format ImageSharp reads. A TIFF whose JPEG strip refers to
  itself overflowed the stack and ended the server process
  (GHSA-hh64-22wf-5398). A forged palette size in BMP, ICO and CUR files
  could allocate memory past the allocator limits (GHSA-728h-j83x-rx28),
  the tile buffer size of fax-compressed TIFF could overflow
  (GHSA-29m3-m8cq-vcwf), and legacy EXIF and IPTC profiles in PNG could
  exhaust memory or stall decoding (GHSA-44ch-5xxf-8g8f). The EXR RLE
  and B44 decoders could return uninitialized memory
  (GHSA-rqf5-2vx8-xhrm).
- The MCPB CLI that packs the release bundles now gets `tmp` 0.2.x
  instead of 0.0.33 through an npm override in
  `scripts/mcpb/package.json` (GHSA-ph9p-34f9-6g65,
  GHSA-52f5-9888-hmc6). Only its interactive editor prompt used `tmp`,
  and packing never shows that prompt.

## [2.11.5] - 2026-12-03

### Fixed

- `read_media` and the file and thumbnail resources now honor cancellation
  and a single 30-second timeout through the last byte of the download.
  A transfer that stalls after sending its headers now releases the connection.
- `find_duplicates` now reads the requested person directly, including when
  their record falls outside the first 20,000 people. The result reports
  how many candidate records a limited scan covered.
- The server now caches up to 1,024 Gramps ID lookups that returned a handle.
  Concurrent lookups of the same ID share one request. Once it finishes,
  missing IDs and failed requests can be retried immediately.
- Tools now reject batch-local references such as `#footnote` outside
  `create_records`. Previously, `update_source` could save the literal key
  in its list of linked notes.
- Writes now require Gramps Web to confirm the configured `GRAMPS_TREE_ID`.
  A mismatch reports both IDs and makes the health check unhealthy. The
  check reads `GET /api/metadata/` once per access token and shares it with
  the health check and the API version lookup. The docs and the Claude
  Desktop setting now describe the ID as that `database.id`, not a UUID,
  and say that Gramps Web shows it under **Settings → System Information**.
- A typo in `GRAMPS_READ_ONLY` now stops the server at startup. Previously
  it silently enabled writes. Surrounding whitespace is now ignored.
- Gramps IDs that differ only by case, such as `S_Abc` and `S_ABC`, now
  resolve to separate records. Previously, looking up one could cause a
  later read or update of the other to target the first record.
- Record updates now send `If-Match` on Gramps Web API 3.26 and later.
  If another client has already saved an edit, the stale update reports a
  conflict. On older servers or without a strong ETag, the tool rechecks
  the record immediately before writing.
- Private media uploads now save and verify the private record before sending
  the file. An interrupted upload can be retried on the same record. A public
  record with the same checksum causes a conflict. Replacing a file while
  making its record private also applies privacy before the transfer.
- A child's link to a family keeps its citations and notes
  ([#33](https://github.com/Scormave/gramps-web-mcp/issues/33)).
  `childRefs` in `create_family`, `update_family` and `create_records`
  silently dropped `citation_list` and `note_list`; they are now saved,
  with handles or, in `create_records`, `"#key"`. `get_object` lists
  them under the child as `Citations on link` and `Notes on link`. In
  `replace` mode a stored child link keeps its own unless the link sends
  a list, and `[]` removes them; in `add` mode a link already stored,
  such as a child's link, gains the citations and notes it lacks.
- `childRefs` no longer advertise `tag_list`. Gramps child references have
  no tags, and Gramps Web refused the whole write with `unknown ChildRef
  keys: 'tag_list'`. A child reference object with `tag_list`, or with any
  other field the tools do not take, is now refused with the fields it
  accepts, before anything is saved.

## [2.11.4] - 2026-11-23

### Changed

- `file` in `create_media` and `update_media` is no longer experimental:
  attaching a file in ChatGPT on the web is confirmed to work
  ([#30](https://github.com/Scormave/gramps-web-mcp/issues/30)).

### Fixed

- Files attached in ChatGPT were refused whenever ChatGPT served them
  from a storage host not yet listed
  ([#30](https://github.com/Scormave/gramps-web-mcp/issues/30),
  reported by @ws-mkulas): it uses regional Azure storage hosts, such as
  `oaisdmntprnortheu.blob.core.windows.net` and
  `oaisdmntprdenmarkeast.blob.core.windows.net`, that change from one
  file to the next, and `GRAMPS_MEDIA_UPLOAD_HOSTS` took only whole host
  names. An entry may now hold one `*` in its first label, such as
  `oaisdmntpr*.blob.core.windows.net`: the `*` stands for any characters
  within that label, never a dot, and the rest of the entry must still
  name a domain with a dot, so `oaisdmntpr*.net` is refused. For
  ChatGPT, set it to
  `oaiusercontent.com,oaisdmntpr*.blob.core.windows.net`.

## [2.11.3] - 2026-11-22

### Fixed

- `delete_object`, `merge_objects` and `undo_change` always returned
  `action: declined` in the Code tab of the Claude desktop app. It
  declares MCP elicitation but declines every dialog at once without
  showing it, so the default `GRAMPS_CONFIRMATION=when-supported` could
  never go ahead. A decline with no answer that comes back within
  250 ms is now taken as a dialog the user never saw: `when-supported`
  makes the change as in clients without elicitation, which rely on the
  client's own permission prompt and the confirmation in chat, and
  `required` refuses it with `action: not_confirmed` and says why. A
  slower decline, an accept without the box and a closed dialog still
  change nothing, and the server logs a warning the first time a client
  declines this way

## [2.11.2] - 2026-11-20

### Fixed

- Gramps IDs in a custom format, set in the tree's preferences, such as
  `S_ABC` or `P-0001`, were taken for handles: `list_objects` with
  `sourceHandle` listed no citations of the source, and other tools did
  not find the record (#27). Every argument that names one type of
  record now looks a value that is not shaped like a handle up among the
  records of that type, whatever its format or prefix; `get_object` and
  `get_recent_changes` take such an ID with `objectType`, and `attachTo`
  of `create_media` and `update_media` looks it up in each type it can
  link. An `objectType` that disagrees with the prefix of an ID in the
  default format is no longer rejected, since a tree may give its
  records other prefixes. Handles skip the lookup as before, and a
  lookup takes only the record with exactly this ID
- `list_objects` with a `sourceHandle` that names no source returns
  `Source not found` with a hint instead of an empty list of citations
- Tags have no Gramps ID, but a tag argument shaped like one, such as
  `T0001`, was looked up by `gramps_id`, which Gramps Web API 3.26
  answers with HTTP 500. Tag arguments are now always handles, and a
  missing tag's hint says that tags have no Gramps ID

## [2.11.1] - 2026-11-19

### Fixed

- Gramps Web API 3.26 (Gramps Web 26.11.3) removed Gramps QL, the `gql`
  query argument, which the server now refuses with HTTP 422. Uploads
  with `create_media` and `update_media` failed, because the duplicate
  check looks for a stored file by its checksum, and so did
  `list_objects` with `sourceHandle`, which lists the citations of a
  source. Both now filter with the `MatchesQuery` rule and a GOQL
  expression on API 3.23 or later, and with Gramps QL as before on older
  servers; the server's version is read from `/api/metadata/`
- `list_objects` with `gql` on API 3.26 or later says that the server
  no longer has Gramps QL and shows how to filter by field values with
  the `MatchesQuery` rule in `rules`, instead of passing on the
  server's `Unknown field`. The tool and argument descriptions name
  `MatchesQuery` for field values and give GOQL examples, and the
  `audit-tree` prompt counts events without a citation with the
  `HasSourceCount` rule instead of `gql`

## [2.11.0] - 2026-11-18

### Added

- History of one record: `get_recent_changes` with `identifier` (a
  Gramps ID, or a handle with `objectType`) shows that record's own
  changes from its first save, newest first: the time, added, updated or
  deleted, the user and the transaction, and the fields each change
  changed as `field: before → after`, such as
  `primary_name.first_name: "John" → "Johann"`, with linked records
  named. It answers who changed a field and what it held before, which
  the list of transactions shows only as an object and its handle. A
  deleted record is found by its handle. It needs Gramps Web API 3.22 or
  later
- `GRAMPS_REQUIRE_USER_INTERACTION` (default `true`;
  [#19](https://github.com/Scormave/gramps-web-mcp/issues/19),
  contributed by @aegershman in
  [#20](https://github.com/Scormave/gramps-web-mcp/pull/20)): `false`
  publishes `delete_object`, `merge_objects` and `undo_change` without
  the `anthropic/requiresUserInteraction` tool metadata. Claude Code
  asks for a tool with that metadata on every call, in every permission
  mode but `dontAsk` (which refuses the call), and no allow rule skips
  the prompt; the operator of a tree with one trusted user can now let
  the client's own permission settings decide. The default is unchanged.
  A value other than `true`, `false`, `1` or `0` stops the server at
  startup, and the server logs when the metadata is off
- Experimental: `create_media` and `update_media` take `file`, a file
  attached in the chat
  ([#18](https://github.com/Scormave/gramps-web-mcp/issues/18),
  requested by @ws-mkulas): the tools name it in `openai/fileParams`, so
  ChatGPT passes an attached file as a temporary download link. Set
  `GRAMPS_MEDIA_UPLOAD_HOSTS` to the hosts the chat client serves
  attached files from. The server fetches only HTTPS links on those
  hosts and their subdomains, redirects included, connects only to
  public addresses, sends no credentials or cookies, and stops at
  `GRAMPS_MEDIA_UPLOAD_MAX_BYTES`; errors name the host, never the
  signed link. Uploading still needs media file access. `tools/list`
  shows only the sources the server allows: with upload hosts alone,
  `create_media` requires `file`; with upload folders alone, `file` and
  `openai/fileParams` are not listed. It is tested with direct tool
  calls, not yet in ChatGPT itself, so ChatGPT's file host is not named
  here: a refused link's error names the host to add

### Fixed

- `delete_object` said that `force=true` leaves links to the deleted
  record dangling, and its confirmation dialog warned that the linking
  records would keep a link to a missing record. Gramps Web removes
  those links in the same transaction, and `undo_change` restores them.
  The description, the refusal and the dialog now say what a forced
  delete does: the links go, the citations of a deleted source and a
  family left without father, mother and children are deleted with it,
  and only the places inside a deleted place keep a link to it, so their
  `enclosedBy` is better changed first

## [2.10.1] - 2026-11-16

### Fixed

- `undo_change` named the type of a deleted event, note, place,
  repository or family wrongly, such as a birth as a christening:
  Gramps stores the type as a number, and it was looked up by its
  position in the list of types instead of by its value. The names now
  come from `/api/types/default/{type}/map`; a type that cannot be
  named stays a number, and `-1` shows as Unknown

### Security

- The Docker image, MCP Bundles and binary archives are built on the
  .NET runtime 10.0.15. The 2.10.0 image carries ASP.NET Core 10.0.14,
  which has three HIGH vulnerabilities fixed in 10.0.15:
  CVE-2026-114146 (elevation of privilege), CVE-2026-114147 and
  CVE-2026-114149 (denial of service). The weekly image scan found them
  in the 2.10.0 image; `latest` was already rebuilt on 10.0.15

## [2.10.0] - 2026-11-10

### Added

- Windows tests: CI runs the unit tests on Windows as well, on every
  push and pull request. A test that passes only with Unix line endings
  now fails there, before a release, instead of stopping the release
  files as in 2.9.0
- Sponsor links to [GitHub Sponsors](https://github.com/sponsors/Scormave):
  the Sponsor button on the repository page, a badge and a Sponsors
  section in the README, and a Sponsor button in the header and a link in
  the footer of the GitHub Pages site
- Repository addresses with separate fields
  ([#14](https://github.com/Scormave/gramps-web-mcp/issues/14), requested
  by @ziwachow): `create_repository`, `update_repository` and the
  repositories of `create_records` take `addresses` in the same forms as
  the person tools, Gramps address objects or `street:`, `city:`,
  `postal:`, `country:` and other keyed lines, so an archive's city,
  postal code and country no longer end up in the street line. The
  one-line `address` stays as a shortcut for a street; a call gives one
  or the other
- Repository links with a type and description: `create_repository`,
  `update_repository` and the repositories of `create_records` take
  `urls` in the same forms as the person tools, such as
  `Web Home: https://archive.example.org — reading room` and
  `E-mail: info@archive.example.org`. An archive can keep its e-mail and
  several pages, and an update can pass the whole list instead of
  replacing every link with one Web Home link. The one-line `url` stays
  as that shortcut; a call gives one or the other
- Attributes on event and media links: an `eventRefs` entry of the person
  and family tools, and of `create_records`, takes `attributes` of that
  link in the forms of the `attributes` argument, such as
  `{"ref": "EVENT_HANDLE", "role": "Primary", "attributes": ["Age: 65"]}`
  for one person's age at an event several people share. `mediaHandles`
  and `attachTo` objects take `attributes` next to `ref` and `region`.
  Their types are checked like other attributes before anything is
  saved. An entry without `attributes` keeps the stored ones; in
  `replace` mode `[]` removes them, and one with the same type and value
  keeps its citations and notes; with `linkMode: "add"` and with
  `attachTo`, a link already there gains the attributes it lacks

### Fixed

- `get_object` shows the attributes of event and media links: next to
  each event of a person or family, by each person an event lists, and
  next to each media a record shows. A family's event used to show only
  their number (`nested attributes: 1`), and the other records did not
  show them at all
- The `attribute_list` of an `eventRefs` entry was sent to Gramps Web
  unchecked, so a misspelt type was stored as a custom type, and
  `linkMode: "add"` dropped it when the person already had the event
- `get_object` on a repository shows its addresses and links as text,
  such as `12 High Street, London, SW1A 1AA` and
  `[Web Home] https://archive.example.org`, as it does for a person,
  instead of raw JSON
- An address without a date, on a person or a repository, no longer shows
  `resident as of: Unknown date`

## [2.9.1] - 2026-11-03

### Fixed

- The 2.9.0 release published its Docker image and MCP Registry entry
  but no MCPB bundles or binary archives: three unit tests of
  `merge_objects` and `create_records` compared replies with Unix line
  endings and failed in the Windows build, which stopped the release
  files of every platform. The tests now compare text with the line
  endings normalized, and 2.9.1 publishes the files. The server is the
  same as in 2.9.0

## [2.9.0] - 2026-11-03

### Added

- `merge_objects`: merge a duplicate into the record to keep, for
  people, families, events, places, sources, citations, notes, media and
  repositories, through Gramps Web's merge endpoint (API 3.15 or newer).
  Gramps merges them in one transaction: the duplicate's details and
  every link to it move to the kept record, and the duplicate is
  deleted. The kept record keeps its own fields; a merged person keeps
  the other name as an alternate name. Merging people also merges a
  family with the same partner unless `mergeFamilies` is false, and
  merging families merges their different fathers and mothers, keeping
  `fatherHandle` and `motherHandle` when given. Spouses and a parent
  with their child are refused before the user is asked. The user
  confirms the merge in a dialog that names both records, as for
  `delete_object` and `undo_change`, and the reply gives the
  transaction that `undo_change` takes to restore the duplicate.
- `create_person` and `create_records` check the tree for the new
  person first. Names compare across spellings: old letters (ѣ, і, ѵ,
  ѳ, a final ъ), ё, doubled letters, -ия and -ья, Latin accents, and
  Cyrillic and Latin letters in English, Polish and Czech spelling
  (Novák, Nowak and Новак). A surname also matches its male, female and
  daughter's forms: Kowalski and Kowalska, -ов and -ова, Novák and
  Nováková, Hájek and Hájková, Nowak and Nowakówna, Kazlauskas,
  Kazlauskienė and Kazlauskaitė, Ozols and Ozola, Papadopoulos and
  Papadopoulou, Kovács and Kovácsné. Given names are the same when the
  first word of one is a word of the other: Мария and Анна Мария, but
  not Иван Петрович and Петр Петрович. A namesake of the same gender and
  patronymic born up to two years apart, or a child of the same parents
  when there are no two years to compare, stops the call with `action:
  refused` and the possible duplicates; `create_records` then saves
  none of its records. `notDuplicateOf` names the people who are someone
  else and lets the person through. Namesakes born up to five years
  apart, or without a year, are listed after creating, with a
  `merge_objects` hint for the new person. A namesake who died before
  the new person's birth year is someone else.
- `find_duplicates`: list the people entered twice across the whole
  tree, with the comparison of the create check; namesakes who died
  more than five years apart are someone else. People with a
  patronymic but no surname pair by given name and patronymic when
  their birth years or parents can be compared; spouses, and a person
  and their parent, grandparent or earlier ancestor, are never paired.
  Possible duplicates come first, each person with birth, death and
  parents, and the reply names `get_object` and `merge_objects` as the
  next steps. `personHandle` and `surname` narrow the pairs; `limit`
  and `offset` page through them. It reads up to 20000 people, 500 per
  request, and changes nothing.
- The `audit-tree` prompt checks the tree, or with `person` only that
  person's ancestors and descendants, and reports what it finds
  without changing anything: impossible dates (a death before the
  birth, a parent born after a child or too young or old at a birth, a
  child born after a parent's death, events after a death) and a loop
  in the pedigree, possible duplicates from `find_duplicates`, people
  and events without citations, people with no family links and
  records that nothing links to, and missing names, gender, dates,
  places and coordinates. It runs Gramps filter rules on the server
  through `list_objects`, reads timelines for the people it flags,
  orders the findings by check, most serious first, and offers fixes
  only for the user to confirm. `checks` runs only some of the checks.

### Changed

- `create_family` says what it returns: the handle, Gramps ID and stored
  relationship type, then the `update_family` calls that add the
  children or events left out. It also says how its arguments work
  together: Married goes with a recorded marriage and its Marriage event
  in the Family role, each child carries its own relation to the father
  and to the mother, children keep the order given, and citations,
  notes, media, tags and attributes belong to the family itself
- Five more tool descriptions say what they left out. `update_family`
  says that Gramps Web updates the father, mother and children in the
  same save, refuses a person who does not exist, and returns only a
  header. `create_event` says when to write a range and when a span, that
  birth and baptism are two events, and that one participant's Age goes
  on their event reference. `create_source` says which part of a
  reference goes into which argument and what belongs on the citation.
  `get_object` says that an `objectType` that disagrees with the ID is
  rejected and what `extended` adds. `create_media` says it is the only
  tool that uploads a file and where a transcription or a new file goes

### Fixed

- A name object in `primaryName` or `alternateNames` of `create_person`,
  `update_person` or `create_records` no longer loses fields without a
  word. `{"first": "Федор", "surnameList": [...]}` used to save a person
  named Федор with no surname, because only `first_name` and
  `surname_list` were read as native Gramps fields. The native fields now
  work in camelCase too (`firstName`, `surnameList`, `originType`) and
  mix with the shortcuts `given`, `surname`, `patronymic` and the rest.
  Any other field is refused with an error that names it and lists the
  accepted fields, and so are two fields for the same thing, a whole-name
  `name` with `given` or `surname`, `prefix`, `connector` or
  `origin_type` without a surname, and an object with no name in it. The
  error reaches the agent instead of a bare "An error occurred invoking"
- `alternateNames` no longer skips an entry it cannot read: an object
  without a name, a number, or a stringified array with invalid JSON,
  which used to drop every alternate name, are errors now
- In a `surname_list` sent without `primary` flags, only the first
  surname is primary instead of every one; an entry with `primary: true`
  wins over the order
- `undo_change` names the transaction by its description. Gramps
  Web's response for one transaction leaves the description out, so the
  dry run, the confirmation question and the reply said "(no
  description)", and the undo was saved as "Undo transaction N" without
  it. The description now comes from the history list: the one row by
  its number on Gramps Web API 3.21 or newer, the newest ten rows on
  older versions. When neither has it, "(no description)" stays

## [2.8.1] - 2026-11-01

### Changed

- `create_person`, `create_family`, `create_event`, `create_place`,
  `create_source`, `create_citation`, `create_note` and
  `create_repository` point to `create_records` for several new records
  that link to each other, such as the people, events, source and
  citation of one register entry
- `create_person` describes how its arguments work together: the
  primary name with an example and alternate names beside it, the first
  Birth and Death in the Primary role becoming the person's birth and
  death, and that `familyHandles` and `parentFamilyHandles` link the
  person to a family but not back, so a person joins a family through
  the family's father, mother or children
- Nine more tool descriptions say what their arguments mean together or
  what comes back: `create_family` that Gramps Web refuses a family
  whose father, mother or child does not exist and saves nothing;
  `get_bookmarks` its order and that it does not page; `get_object` the
  layout of a record; `search` the `*` wildcard, relevance order and the
  missing type filter; `create_event` that roles are stored on each
  person's `eventRefs`; `create_media` how `citationHandles` and
  `attachTo` differ; `create_tag` why names should stay distinct; and
  `update_citation` and `update_repository` that a change shows on every
  record that cites or lists them
- Update `Microsoft.Extensions.Hosting` and `Microsoft.Extensions.Http` to
  10.0.14

### Fixed

- A family's event link without a role, such as a bare handle in
  `eventRefs` of `create_family`, `update_family` or a family of
  `create_records`, gets the Family role, as in Gramps, instead of
  Primary. Gramps and Gramps Web name the family among a Marriage's
  participants and in its summary only through a Family link. A person's
  links keep Primary, a role given stays as given, and in `replace` mode
  a `{ref}` object without a role keeps the stored role. The hints after
  `create_family` and `create_event` suggest the Family role for family
  events
- A new family without a relationship type, from `create_family` or a
  family of `create_records`, is Unknown, as in Gramps and Gramps Web,
  instead of Married, so a couple whose marriage no source records is
  not stored as married. Pass `relationshipType: "Married"` when a
  source records the marriage. The `add-family` prompt no longer
  assumes Married either

## [2.8.0] - 2026-11-01

### Added

- `create_records`: create up to 50 linked records in one call, such as a
  family from one register entry with its source, citation and events.
  Gramps Web saves them in one transaction (`POST /api/objects/`), so
  either all are created or none, and one `undo_change` on that
  transaction removes them all. Each record takes the arguments of its
  create tool plus an optional `key`; other records of the call link to
  it by `"#key"` wherever they take a handle. People join families
  through the family's father, mother and children, which get the link
  back, existing people included. Every record is checked before
  anything is saved, and an error names the record, e.g. `people[1]`.
  Argument names and types are checked inside each record as well: an
  unknown field such as `people[1].birthDate` is named, with a
  suggestion when one is close
- Tool definition lint: CI runs Glama's TDQS lint, the checks behind the
  quality score Glama shows that need no model, on every tool as a
  client lists it, and fails on any error or warning, such as a
  parameter without a description. `scripts/lint-tools.sh` runs it
  locally. The npm package `mcp-tdqs` is pinned with its dependencies
  in `scripts/tdqs/package-lock.json`, installed without running their
  scripts, and Dependabot proposes its updates

### Changed

- The `import-from-text` prompt saves the new places, source, citation,
  events, people and families in one `create_records` call instead of
  one create call per record
- `get_relations` describes what swapping the two people changes, what
  the response holds and its limits: up to 10 common ancestors by name,
  no paging, a fixed search depth of 15 generations, and the messages
  for unrelated people, the same person twice and a missing person
- The README keeps the essentials: features, example requests, the
  Claude Desktop and Docker setup and the main settings. Installation,
  client setup and the full configuration moved to their own guides in
  `GrampsWeb.Mcp/docs` (`INSTALLATION.md`, `CLIENTS.md`,
  `CONFIGURATION.md`), and all example requests with the tools they use
  to the tool catalog. Links to the old README sections in the site and
  the MCPB README point to the guides
- Update the MCP C# SDK (`ModelContextProtocol` and
  `ModelContextProtocol.AspNetCore`) from 2.2.0 to 2.3.0. Clients now get
  the tools, prompts and resources in the order the server registers
  them, and a request over Streamable HTTP that is not valid JSON gets a
  400 reply that says what failed to parse. Over Streamable HTTP on
  protocol version 2026-07-28, the reply headers now go out with the
  first message of the reply instead of before it
- The integration tests run against Gramps Web 26.11.0 (API 3.25)
  instead of 26.10.2 and pass without changes to the server

### Fixed

- `undo_change`: a record the transaction changed more than once, such
  as a person added and then linked by a family added after it, counts
  once. Gramps Web's check compares every change with the record as it
  is now, so such a record was reported as changed after the
  transaction and the undo was refused
- `undo_change`: a deleted person, event, source, citation or media
  record with an attribute, or a deleted person with a web link, is
  listed by name again instead of by handle alone. Gramps Web stores the
  attribute and link types as objects, which the record could not be
  read with
- `list_objects`: the `gql` description gave the example `gender == 1`,
  which Gramps Web rejects as a syntax error. It now shows `=` for
  equality, lists the operators, says that text goes in double quotes
  and that types are numbers (`type.value = 12` for Birth): a type name
  matches nothing, and unquoted non-ASCII text fails to parse

## [2.7.0] - 2026-10-27

### Added

- `undo_change`: undo one transaction listed by `get_recent_changes`, by
  its `[transaction: N]` number. Records it added are deleted, records it
  updated get their earlier version back, and records it deleted are
  restored with the same handles and Gramps IDs, as one new all-or-nothing
  transaction that `undo_change` can revert in turn. `dryRun` lists the
  changes without writing. Any conflict refuses the undo with nothing
  changed and names the records: one changed again after the transaction
  (Gramps Web's own check), one to delete that other records now link to,
  or an earlier version that links a record which no longer exists. Undo
  the later transactions first, newest first, or pass `force=true` after
  a separate confirmation. Gramps Web before API 3.23 restores deleted
  records only with `force=true`; the refusal says so when nothing else
  conflicts. A background undo (Gramps Web with a task queue) is followed
  for up to 45 seconds and otherwise reported as `pending`
- Confirmation dialogs: in clients that support MCP elicitation,
  `delete_object` and `undo_change` ask the user, not the model, before
  they change the tree. The dialog names the record to delete and, with
  `force=true`, the records that will keep a link to it, or lists what
  the undo will delete and restore and the conflicts it will override.
  Only a ticked box goes ahead; declining or closing the dialog returns
  `action: declined` or `action: cancelled` with nothing changed. The
  record, or the transaction's conflicts, are checked again after the
  answer, and a change made while the user was deciding refuses the call.
  Dry runs and refusals do not ask
- `GRAMPS_CONFIRMATION`: `when-supported` (default) asks clients that
  support elicitation and runs as before in the others, `required`
  refuses deletes and undos in clients that cannot ask
  (`action: not_confirmed`), `off` never asks. Stateless Streamable HTTP
  cannot ask; `MCP_STATELESS=false` enables the dialog over HTTP. The
  server logs once per client whether it asks
- A test keeps the documentation in step with the registered tools,
  resources and prompts: the tool catalog's sections, R/C/U/D letters,
  summary table and per-profile counts, its resource and prompt tables,
  and the counts in the READMEs, the MCPB manifest and the site. Docs,
  tool descriptions, prompts and the server instructions may name only
  registered tools, and the instructions of each profile only the tools
  it publishes
- Release checks: on a `v*` tag, the Docker, release assets and Gitea
  workflows first run `scripts/check-release-version.sh`, which fails
  unless the tag matches the csproj `<Version>` and `CHANGELOG.md` has a
  dated section for it, so a tag without the release commit publishes
  nothing.
  A test keeps `server.json`, the changelog compare links and the
  `pack-release.sh` examples on the csproj version
- Image scan: every Monday a workflow scans the published Docker images
  of the latest release and `latest` with Trivy, shows HIGH and CRITICAL
  vulnerabilities that have a fix in code scanning, and fails when it
  finds any
- Smoke test: before the Docker workflow pushes an image, and before the
  release assets workflow attaches bundles to a release,
  `scripts/smoke-test.py` starts the built server against a stand-in for
  Gramps Web and runs MCP over it. The image is checked over HTTP (API
  key, origin check, `HEALTHCHECK` command) and stdio; the `linux-x64`
  and `osx-arm64` bundles are started from their manifest with the
  default settings passed as Claude Desktop passes them, which would
  have caught the 2.5.0 `${HOME}` bug. A manual run of the release
  assets workflow on a branch packs and smoke-tests the bundles without
  a release
- `delete_object` and `undo_change` carry the tool metadata
  `anthropic/requiresUserInteraction`, so clients that honour it ask
  their own permission before the call
- Server binaries: each release also carries the self-contained server
  for `osx-arm64`, `osx-x64`, `win-x64`, `linux-x64` and `linux-arm64`
  as `gramps-web-mcp-<rid>.tar.gz` (`.zip` for Windows), the same
  single file the MCPB bundles hold, so MCP clients other than Claude
  Desktop can start it over stdio without Docker or .NET. The names
  carry no version, so `releases/latest/download/<name>` always fetches
  the newest one, and `SHA256SUMS` lists the checksums of the release
  files. The smoke test starts the `linux-x64` and `osx-arm64` binaries
  from their archives with only the Gramps settings in the environment.
  The README shows how to download, configure and update them. The MCPB
  workflow and `scripts/pack-mcpb.sh`, which now pack both, are renamed
  `release-assets.yml` ("Release assets") and `scripts/pack-release.sh`
- Build provenance attestations: the release workflow attests every file
  it attaches to a release (the MCPB bundles, the binary archives and
  `SHA256SUMS`), and the image workflow attests each image it pushes.
  GitHub keeps the attestations; GHCR gets no copy, which would add a
  `sha256-<digest>` tag to the package for every push. With the GitHub CLI,
  `gh attestation verify <file> --repo Scormave/gramps-web-mcp`, or
  `oci://ghcr.io/scormave/gramps-web-mcp:<tag>` in place of the file,
  checks that this repository's workflow built it. Releases up to 2.6.0
  and the images pushed before this change have none
- Install buttons for VS Code, VS Code Insiders and Cursor in the README
  and on the GitHub Pages quick start. They add the Docker stdio entry:
  VS Code asks for the Gramps Web address, user name, password and tree
  ID when the server starts for the first time and keeps the password
  as a secret; Cursor adds the entry with placeholders to replace
- "What to ask" in the README: twelve example requests in plain words,
  from how two people are related to undoing the last edit, each with the
  tools a typical run uses and what comes back. The GitHub Pages
  features section shows six of them

### Changed

- `delete_object` no longer describes a deletion as permanent:
  `undo_change` with the deletion's transaction restores the record.
  The server instructions and the `get_recent_changes` description say
  when to use `undo_change` and where its transaction number comes from
- The README shows how to connect Claude Code, VS Code, Cursor, Codex,
  Antigravity CLI and Open WebUI: over HTTP to a running server with the
  API key, or over stdio with the client starting the Docker image. It
  replaces the `dotnet run` example, which needed a source checkout and
  the .NET SDK; the GitHub Pages quick start follows

## [2.6.0] - 2026-10-16

### Added

- `list_objects` takes `rules`: Gramps filter rules, applied on the server
  before `gql`, which follow kinship where Gramps QL cannot, such as the
  ancestors or descendants of a person, everyone related to someone
  (inverted: everyone who is not) or people with no family links. A filter
  is `{"function", "invert", "rules": [{"name", "values", "regex"}]}`;
  the array of rules alone, one rule and a JSON string are read too. Nested
  filters with a `namespace` match the records each listed one links to,
  such as people by their events, and `MatchesFilter` uses a filter saved
  in the tree. The shape is checked before the request with the path of
  the faulty item, an unknown rule is named with the closest known one,
  a rule Gramps cannot evaluate keeps the server's reason, and an empty
  result says that a missing ID, tag or filter name matches nothing
- `get_reference` topic `filter-rules` and the resources
  `gramps://filter-rules` and `gramps://filter-rules/{objectType}`: how to
  write `rules`, then the rules of one type by category with the values
  each takes (their kinds come from Gramps Web API 3.23; on older versions
  the labels alone) and the tree's saved filters
- `update_tag`: rename a tag or change its color or priority; every record
  carrying the tag shows the change. The tag is named by its handle or its
  exact name, since tags have no Gramps ID. A name another tag already
  uses, ignoring case, is rejected, because Gramps filters such as `HasTag`
  find tags by name
- `--health-check [url]` command-line option: instead of starting a server,
  request `GET /health` of a running one and exit with 0 on HTTP 200 and 1
  otherwise. Without a URL it takes the address from `ASPNETCORE_URLS` (or
  `DOTNET_URLS`, `ASPNETCORE_HTTP_PORTS`), with `0.0.0.0`, `[::]`, `*` and
  `+` replaced by `localhost`; with `MCP_TRANSPORT=stdio` it reports
  `skipped` and exits with 0, since there is no HTTP endpoint
- Integration tests run the server against a real Gramps Web (26.10.1) in
  Docker and call it through the MCP protocol: people and families with
  their links and child order, dates in the formats the tools accept,
  places, sources and citations, notes, tags, media uploads and previews,
  deletion with backlinks, sign-in by password and by refresh token,
  read-only mode and the health check. CI runs them on every push and pull
  request, and Dependabot proposes each new Gramps Web release, so its pull
  request shows whether the server still works with it. Locally:
  `GRAMPS_INTEGRATION_TESTS=true dotnet test GrampsWeb.Mcp.IntegrationTests`
  (needs Docker)

### Changed

- The Docker image runs on `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`
  instead of `10.0-noble`: no shell, package manager or curl, about half the
  size (54 MB to download instead of 97 MB) and a smaller set of system
  packages to patch. Its `HEALTHCHECK` runs
  `dotnet /app/GrampsWeb.Mcp.dll --health-check` in place of curl. A health
  check defined outside the image with `curl`, such as in an older copy of
  `docker-compose.example.yml`, fails on the new image and must switch to
  `["CMD", "dotnet", "/app/GrampsWeb.Mcp.dll", "--health-check"]`. The
  image has no ICU, so .NET runs in invariant globalization mode; the server
  already parses and formats dates and numbers with the invariant culture,
  and its tests pass in that mode
- The server starts about 70 ms faster (stdio, until the answer to
  `initialize`: 264 ms instead of 332 ms). The prompts return plain text
  instead of a `ChatMessage`, so the MCP SDK no longer builds a JSON schema
  for the `ChatMessage` type at startup. `prompts/list` and `prompts/get`
  answer exactly as before
- Tool descriptions say when to use each tool and which one to use
  instead: every `update_*` tool names its `create_*` tool and
  `delete_object`, and where a link is kept on the other record, the tool
  to change it there. Write tools say that writes run one at a time, need
  a Gramps Web account allowed to edit the tree, and that a locked or
  rate-limited write fails with the delay to wait. They also explain how
  arguments work together, such as `rules` before `gql` in `list_objects`,
  lists that `linkMode` does not affect, and `sort` reordering links
  without changing them, and what a call returns or rejects. In replace
  mode, `[]` removes the links, not the linked records
- The `update_*` tools declare `destructiveHint: true`, like
  `delete_object`: they overwrite the fields passed, and replace mode
  removes links. Clients that ask before a destructive call now ask for
  them too. The `create_*` tools stay non-destructive, since they only add
- Every tool declares `openWorldHint: false`, since it works only on the
  configured tree, and every write tool declares `idempotentHint`. It is
  true for the `update_*` tools except `update_note`, for `create_media`
  (an identical file returns the stored media) and for `delete_object`,
  where repeating a call changes nothing more; false for the other
  `create_*` tools, which add another record on each call, and for
  `update_note`, whose `appendText` appends again

### Fixed

- When Gramps Web rejects the access token, the server now gets a new one and
  sends the request once more, for tool calls and for `GET /health`, as
  2.1.0 meant it to. The server looked for the error text under
  flask-jwt-extended's default key `msg`, but Gramps Web names it `message`,
  so it never recognized a rejected token: after Gramps Web restarted with a
  new `SECRET_KEY`, every tool call failed with HTTP 422 "Signature
  verification failed" and `/health` answered 503 until the cached token was
  due for renewal, up to 15 minutes later. The integration tests found it
- `create_tag` stored the color as given, so the documented form `FF5733`
  and the default `000000` were saved without `#`, which is not a valid CSS
  or GTK color for Gramps Web or Gramps desktop to show. The color is now
  stored as `#rrggbb`, as Gramps Web stores it: six hex digits are
  accepted with or without `#`, anything else is rejected before saving.
  Tags created earlier keep their color; correct it with `update_tag`

## [2.5.2] - 2026-10-15

### Changed

- Update the MCP C# SDK (`ModelContextProtocol` and
  `ModelContextProtocol.AspNetCore`) from 1.3.0 to 2.2.0. Clients on protocol
  versions 2024-11-05 through 2025-11-25 get the same tools, resources,
  prompts and replies as before, over stdio, Streamable HTTP (stateless and
  stateful) and legacy SSE. Tools no longer advertise
  `execution.taskSupport`: the SDK moved its experimental tasks to a separate
  package, and the server never used them. A client that asks for protocol
  version 2026-07-28 in `initialize` now gets error -32022 with the list of
  supported versions; 1.3.0 answered with 2025-11-25

### Security

- Over HTTP and SSE the server now refuses with 403 any request that carries
  an `Origin` header not listed in the new `MCP_ALLOWED_ORIGINS`
  (comma-separated, empty by default), as the MCP specification requires.
  Without the check, a web page on another site could call tools with the
  server's Gramps credentials through DNS rebinding: a name the page
  controls is pointed at the machine running the server, so the browser
  treats the page and the server as one site. That worked on a server bound
  to `127.0.0.1` without `MCP_API_KEY`. MCP clients outside a browser send
  no `Origin` and work as before. An entry that is not an `http` or `https`
  origin stops the server at startup

## [2.5.1] - 2026-10-14

### Changed

- Uploading needs media file access too: `create_media` and `filePath` on
  `update_media` work only while `GRAMPS_MEDIA_RESOURCES_ENABLED=true`, so
  one setting, "Enable media file access" in the Claude Desktop extension,
  covers every file the server reads or uploads. Before, the extension's
  default upload folder let `create_media` read `~/Downloads` while media
  access was off. A server with `GRAMPS_MEDIA_UPLOAD_DIRS` set and media
  access off now hides `create_media` and logs why at startup

### Fixed

- The Claude Desktop extension did not start while its "Media upload folder"
  setting stayed at the default. Claude Desktop passes that default,
  `${HOME}/Downloads`, to the server without expanding it, and the server
  refused it as not an absolute path. A leading `${HOME}` in
  `GRAMPS_MEDIA_UPLOAD_DIRS` now expands to the home folder, as `~` does

## [2.5.0] - 2026-10-14

### Added

- `sort` on `update_person` and `update_family` puts the named lists in date
  order after the other changes: `Events` as `sortEvents` did, and now also
  `Children` (`update_family`), `Families` (`update_person`), `Citations` and
  `Media`. A child or family added with `linkMode: "add"` used to land at the
  end, and putting it in place meant sending the whole list again in `replace`
  mode. Children go by birth date, else baptism or christening date; a
  person's families by the marriage date, else another marriage event such as
  banns, else the birth of the first child; citations and media by their own
  date. Undated entries go last, equal dates keep their order, and the
  references keep their relationships, crops and other metadata. `sort`
  takes a JSON array or one string such as `"Events | Children"`, and rejects
  a list the tool does not have, naming the ones it does
- `create_media` uploads a photo, document scan or PDF from an upload folder
  as a new media record and shows it on the people, families, events, places,
  sources or citations named in `attachTo`; `update_media` takes `filePath` to
  replace a record's file. Set `GRAMPS_MEDIA_UPLOAD_DIRS` to the folders files
  may come from (`create_media` stays hidden until then) and optionally
  `GRAMPS_MEDIA_UPLOAD_MAX_BYTES` (default 50 MiB); the MCPB extension offers
  an upload folder setting that defaults to `~/Downloads`. Symbolic links are
  resolved before the folder check, and the type is judged by content: JPEG,
  PNG, GIF, WebP, TIFF, BMP or PDF. A file the tree already stores, by MD5
  checksum, is reused instead of uploaded twice, so repeating a call is safe.
  Unknown `attachTo` records and unreadable dates are rejected before upload
- `appendText` on `update_note` adds text to the end of a note on a new line,
  keeping the rest of the body with its styling and links. A long research
  note no longer has to be sent back in full to add one finding, and text
  saved meanwhile by someone else is kept, since the tool appends to the body
  as stored at the time of the call
- `replaceText` with `withText` on `update_note` changes one fragment of a
  note, so a typo or a single item in a long research note is fixed without
  sending the whole text back. The fragment must occur exactly once, else the
  call is rejected and nothing is saved; an empty `withText` deletes it.
  Styling and links after the fragment move with the text, and those around
  it stretch or shrink with it
- A media link can show only part of an image, such as one record on a page
  scan: `mediaHandles` and `attachTo` take `{"ref": …, "region": [left, top,
  right, bottom]}` in place of a handle, with edges in percent of the image as
  Gramps stores a crop. A plain handle keeps the stored region; in add mode,
  and always with `attachTo`, a record already showing the media keeps its
  link with its citations and privacy and takes the region, and listing the
  media twice shows two regions. Repeating a call changes nothing, and an
  empty or out-of-range region is rejected before anything is saved.
  `read_media` takes `region` to show what a region covers, read from the
  full-resolution original when it is small, and records list each media
  link with its region. `update_media` takes `attachTo` too, and applies it
  without saving the media record when nothing else changes

### Changed

- Building `GrampsWeb.Mcp` in Release now needs a Six Labors license key, which
  ImageSharp 4 checks before it compiles the project. The repository commits a
  free community key for the project's assemblies as
  `GrampsWeb.Mcp/sixlabors.lic`, so builds, the Docker image and MCPB bundles
  need no setup. The key expires on 2028-01-12; a weekly workflow opens an issue
  when it is due for renewal, and a test fails 30 days before it expires.
  Built binaries do not check the key

### Removed

- `sortEvents` on `update_person` and `update_family`. Use `sort: "Events"`;
  a call that still passes `sortEvents` fails with an unknown-argument error
  that suggests `sort`

### Fixed

- The citation card that `get_object` returns labelled the citation's date
  "Access Date". Gramps keeps there the date of the cited entry, which is how
  `create_citation` and `update_citation` describe it, so a date such as the
  year of a register entry read as the day the source was consulted. The card
  now shows it as `Date:`

### Security

- Update SixLabors.ImageSharp from 3.1.12 to 4.1.3. Two advisories fixed in
  4.1.2 affect the thumbnails that `read_media` and the media thumbnail
  resource render from originals: an ICC profile with forged lookup-table
  dimensions could make the decoder allocate far more memory than the image
  needs
  ([GHSA-gwg2-r3hj-4w44](https://github.com/advisories/GHSA-gwg2-r3hj-4w44)),
  and a BigTIFF file with a forged directory count could keep a decoder thread
  looping ([GHSA-wmxv-xphr-5c9g](https://github.com/advisories/GHSA-wmxv-xphr-5c9g)).
  The other three advisories of that release concern the TIFF CCITT encoders
  and histogram equalization, which the server does not use

## [2.4.0] - 2026-10-08

### Added

- `scripts/find-update-losses.py` finds data that update tools before 2.3.1
  dropped ([#5](https://github.com/Scormave/gramps-web-mcp/issues/5)). It
  reads the Gramps Web transaction history, lists every value an update
  emptied, with the value it had, and with `--removed` every list entry an
  update removed, and says whether the record still lacks it. It only
  reads; `--user`, `--since` and `--until` narrow the scan to the server's
  account and the time before the upgrade
- `sortEvents` on `update_person` and `update_family` sorts the event list by
  event date after the other changes. An event added with `linkMode: "add"`
  used to land at the end, and putting it in place meant sending the whole
  list again in `replace` mode. The references are only moved, so their roles,
  notes, citations and privacy stay. Undated Birth, Baptism and Christening go
  first, other undated events last with Death and Burial at the end. On the
  same date: "before" dates, then Residence and Occupation, Birth, Baptism,
  other events, Death and Burial, then "after" dates

### Fixed

- `create_person` sets `birth_ref_index` and `death_ref_index` to the first
  Birth and the first Death the person has the Primary role in, as Gramps
  does. Gramps Web sets them only when a person is saved with PUT, so a person
  created with a Birth or Death had no birth or death of record (in Gramps
  Web lists, charts and sorting by birth date) until their next update
- `create_person`, `update_person`, `create_family` and `update_family` check
  the role of each event link. A misspelt role such as `Witnes` used to be
  saved, and Gramps stored it as a new custom role that the person's events
  then showed instead of Witness. A role that is neither a standard Gramps
  role nor a custom one the tree already uses is now rejected with
  suggestions before anything is saved, and a role sent in another case, such
  as `witness`, is stored in its known spelling. `linkMode: "remove"` matches
  links by handle only, so its roles are not checked
- Event, place, note, repository and family relationship types are stored in
  their known spelling. The check accepted a type in any case, but Gramps
  matches type names case-sensitively, so `birth` or `village` was saved as a
  new custom type next to Birth or Village
- Name types, surname origins, attribute types, URL types, the relations of
  child links (`frel`, `mrel`) and the media types of repository links are
  checked the same way. A misspelt value or one sent in another case, such as
  `married name`, `father age` or `adopted`, used to be saved as a new custom
  type next to the standard one; now an unknown value is rejected with
  suggestions before anything is saved, and a known one is stored in its
  known spelling, including the unknown surname origin, which Gramps spells
  with a trailing space. Person, family, event and media attributes accept an
  attribute type the tree uses on any of them; source and citation
  attributes have types of their own. The surname origin `Custom` is no
  longer offered, since Gramps stored it as a custom origin named "Custom".
  `linkMode: "remove"` does not check child or repository links
- `create_place` and `update_place` show the place's type, coordinates and
  enclosing places in their result, and `update_place` its name. Clients such
  as Claude Code drop an argument a tool does not have before calling it, so
  `type`, `latitude` or `longitude` in place of `placeType`, `lat` and `lon`
  created a place of type Unknown without coordinates, or left an updated
  place's type and coordinates as they were, and the result only said that
  the place was saved. It now shows `placeType: "Unknown"` and `lat: none`
- Create results show the new record's name in its own script. A name in
  Cyrillic or with Polish letters was printed with `\u` escapes

## [2.3.1] - 2026-10-07

### Removed

- The `text` parameter of `create_citation` and `update_citation`. Gramps
  citations have no text field, so the transcript was never stored, and
  Gramps Web 3.23 and later refuse a citation that carries one. Keep a
  transcript in a note (`create_note` with type Transcript) linked through
  `noteHandles`

### Fixed

- Update tools no longer drop data they were not asked to change
  ([#5](https://github.com/Scormave/gramps-web-mcp/issues/5), reported by
  @hcirlu). Gramps Web replaces the whole object on save, and the tools
  rebuilt it from the fields they knew, so any update, even one that only
  added a note, lost the rest: citations, notes and privacy of attributes,
  the styling and links of note text, LDS ordinances, privacy and citations
  of event and child references, place URLs and alternate locations, media
  checksums, and fields of newer Gramps versions. The tools now change the
  stored object in place and send everything else back as it was
- In `replace` mode a reference that stays keeps its stored privacy,
  citations, notes and crop, matched in order when the same handle is linked
  more than once, and an attribute with the same type and value as a stored
  one keeps its citations, notes and privacy. `update_note` keeps the styling
  and links of the text when `text` is omitted or unchanged
- Create tools keep the private flag given with an attribute, and
  `create_person`, `create_family` and `create_event` also keep its
  citations and notes; they kept only the type and value
- Source and citation attributes have no citations or notes in Gramps.
  `create_source`, `update_source`, `create_citation` and `update_citation`
  now refuse such an attribute before saving anything instead of dropping
  them

## [2.3.0] - 2026-10-05

### Added

- `create_place` and `update_place` take `nameDate`, the date of the primary
  place name (`from 1937-02-10`, `1918-1937`); on update an empty string
  removes it. Gramps shows the first name, primary first, whose date is empty
  or matches the event date, so dated alternate names never showed while the
  primary name had no date, and the tools had no way to give it one. The
  place card shows the primary name's language and date
- The server sends MCP instructions at initialization: start with `search`
  or `list_objects`, which tool answers which kinship question, the order to
  create linked records in, that links are stored on one side, how `linkMode`
  works, and to delete only after confirmation. Read-only mode leaves out
  the writing part, and `read_media` is named only when media access is
  enabled

### Changed

- Every tool and parameter description is rewritten for agents: what the
  tool does and returns, which sibling tool to use instead, prerequisites,
  and what happens on duplicates, partial failure, or bad input. The
  "Read-only:" and "(write)" prefixes are gone, since the tool annotations
  already say so, and repeated pointers to the input guide are shortened to
  shared fragments. `get_reference` no longer calls itself "compatibility
  access", and `delete_object`, `create_tag` and `update_repository` say
  what they return and what they do not check
- Describe in `create_repository` what a repository is, to check
  `list_objects('repositories')` first, that sources link to it through
  `repositoryHandles`, that `noteHandles` and `tagHandles` only link existing
  notes and tags, and the type Gramps stores when `repoType` is omitted;
  describe in `get_bookmarks` what it lists and when to use `search`,
  `list_objects`, or `get_recent_changes` instead
- Update `Microsoft.Extensions.Hosting` and `Microsoft.Extensions.Http` to
  10.0.12

### Removed

- `quick_add_person` and `add_event_to_person`. With `linkMode: "add"` they
  only saved a call or two, and they did what no other write tool does:
  they created a place from a bare name, without type or enclosing place,
  whenever no place had exactly that name; they took no citations;
  `add_event_to_person` saved an unknown event type as a new custom type; and
  a failure halfway left the records already created. Use instead:
  - `add_event_to_person(personHandle, eventType, date, place, role)` →
    `create_event(eventType, date, placeHandle)`, then
    `update_person(handle, eventRefs: [{ref: <event handle>, role}],
    linkMode: "add")`
  - `quick_add_person(name, gender, birthDate, birthPlace, deathDate,
    deathPlace)` → `create_event` for the Birth and Death, then
    `create_person(primaryName, gender, eventRefs)`
  - a place given by name → find it with `search`, and create it with
    `create_place` only if it is not in the tree

  The `add-person` and `import-from-text` prompts and the next-step hints
  after `create_person` and `create_place` now walk through these calls

### Fixed

- `create_place` and `update_place` accept `lat` and `lon` as JSON numbers;
  `52.19` was rejected with "Argument lat must be a string". Coordinates are
  trimmed, and one sent with its own double quotes (`"\"52.19\""`) is stored
  without them
- Every text parameter accepts a JSON number as its text, so a year-only date
  sent as `1877` (`date`, `nameDate`, `dates`, …) works; it was rejected
  with "Argument date must be a string". A number given as the `date` of an
  `alternateNames` or `enclosedBy` entry was silently dropped and is now
  read as a year
- `create_place` and `create_repository` report the new record's name; the
  result showed its type (`name: "Hamlet"`, `name: "Archive"`) though the
  stored name was right
- An `update_*` call with no field to change is refused with the tool's
  parameter list. Clients such as Claude Code drop arguments a tool does not
  have, so `update_event(place: …)` reached the server as an update of nothing,
  answered "updated" and saved the event unchanged
- `get_bookmarks` lists the bookmarked records by type, each with its summary
  and handle; it printed the server's reply as raw JSON, because it expected a
  list of bookmark objects that Gramps Web does not send. It no longer calls
  them user bookmarks: bookmarks belong to the tree and are shared by all its
  users

## [2.2.0] - 2026-10-03

### Added

- Enter dates in every Gramps calendar: date parameters take the calendar at
  the end, as Gramps writes it, and for a year that started on 1 March, 25
  March, or 1 September the new year too (`1856-07-20 (Julian)`, `between
  1850 and 1860 (Julian)`, `1735-03-10 (Julian, Mar25)`, `1735-03-10
  (Mar25)`). Gregorian, Julian, Hebrew, French Republican, Persian, Islamic,
  and Swedish dates keep the day, month, and year as written and get the sort
  value Gramps computes for them, so an Old Style date from a church book
  sorts on the right day. Hebrew, French Republican, Persian, and Islamic
  dates take numeric months; `get_reference(topic: "input-guide", section:
  "dates")` lists the months of each calendar
- Accept the date abbreviations Gramps and GEDCOM write, in any case:
  `bef.`, `aft.`, `abt.`, `c.`, `ca.`, `around`, `est.`, `calc.`, `cal.`, and
  `bet. 1850 and 1860`; they were rejected as unrecognized dates

### Changed

- Reject dates that don't exist in their calendar, as Gramps does, instead of
  storing them: `1900-02-29` and `1856-02-30` in the Gregorian calendar (the
  error suggests `(Julian)` when the date exists there), Adar II in a common
  Hebrew year, and a range or span with a new year that starts on or after
  the new year day, which Gramps can't store
- Reject a range or span that ends before it starts (`between 1860 and 1850`,
  `1860-1850`); it was stored and sorted by the later date. The ends are
  compared to the precision both have, so `between 1850-05 and 1850` still
  works

### Fixed

- Send a sort value for a stored Julian or other non-Gregorian date that an
  update tool writes back unchanged; it was left out. A stored dual-dated year
  (`1735/6`) or a date with a new year such as Mar25 got a sort value computed
  as a Gregorian date, and now gets the one Gramps computes
- Before, after, or about in front of a range, span, or open-ended date was
  dropped silently: `about between 1850 and 1860` was stored as the bare
  range, and `about 1850-` on an event as `after 1850`. It's now a validation
  error that suggests `estimated between 1850 and 1860`
- `get_timeline` `dates` took only the Gramps Web form `1850/1/1-1860/12/31`:
  an ISO date, a year range, a single day, or a Julian date got a 422 from
  Gramps Web for person and family timelines. It now takes dates as the other
  date parameters do (`1850-1860`, `between 1850-03 and 1851`, `from 1850`,
  `before 1900-05-01`, `1856-07-20 (Julian)`): a year or month covers all its
  days, from and to include the date, before and after leave it out, and
  other calendars are converted to Gregorian. Approximate dates are rejected,
  since a filter needs exact bounds
- Say in the `update_event`, `update_media`, and `update_citation` date
  descriptions that an empty string removes the date; `update_event` said it
  "may clear per parser rules", the others didn't say

## [2.1.1] - 2026-10-02

### Fixed

- Show Gramps IDs in `search` results, as the tool description says; Gramps
  Web search hits carry the ID only inside the object, so rows showed only the
  handle
- Show links that an edit adds or removes as `Reference from [handle: …] to
  [handle: …]` in `get_recent_changes` instead of `Added 7 [handle: …]`;
  Gramps Web sends Gramps' reference key as the class name
- Name the root person in the `get_person_tree` header (`Root: Petrov, Ivan,
  b. 1880 [I0012] [handle: …]`) instead of only its handle, and stop
  repeating each row's Gramps ID as `(gramps_id: …)` next to the handle
- Name the others in an event a person takes part in under another role, such
  as the child of a `Birth [Father]` row or the couple of a `Marriage
  [Witness]` row, on a `Participants:` line in `get_timeline` for people and
  in extended `get_object` for people; the rows did not say whose event it was
- Stop offering a thumbnail resource on media cards that cannot have one, such
  as PDFs, and say that `read_media` needs mode `file` for them instead; the
  thumbnail was always rejected
- Leave out empty dates on media and citation cards instead of printing
  `Date:  Unknown date` and `Access Date: Unknown date`
- Name the citations, notes, media, tags, and repositories that event, place,
  source, citation, repository, note, and media cards link to, and the objects
  in their `Referenced by` sections, as in `search` results (`• [General]
  Born at home [handle: …]`) instead of listing bare handles; keep a
  multi-line note on one line in `search` and `list_objects` rows
- Name the families, events, media, notes, citations, tags, and associated
  people on person cards, and the media, notes, citations, and tags on family
  cards, in the same way (`• Birth — 1856-08-01 — Tver [handle: …] role:
  Primary`)
- Head person cards in `get_object` with the name in the tree's display
  format, as lists and `search` show it (`Petrova, Anna Ivanovna`), instead of
  given names followed by surnames
- Show dates on cards as Gramps Web shows them in timelines, `search`, and
  trees (`1856-08-01`, `about 1930-08`) instead of `1 Aug 1856`, with the
  quality and the non-Gregorian calendar that cards left out (`estimated
  1850`, `1856-07-20 (Julian)`), and a dual-dated year as Gramps writes it
  (`1735/6`) instead of one year later; date parameters take the shown dates
  back, including three-digit years, and a date with a calendar suffix fails
  validation instead of being stored as Gregorian
- Keep relatives' events in person timelines without `dates` when the person's
  first event is imprecise: Gramps Web cut the timeline to the person's first
  and last event with Gramps' fuzzy date matching, so an `about 1876` birth
  (read as 1826 to 1926) dropped every relative's event before 1926, the
  person's own marriage too. `get_timeline` now asks Gramps Web not to cut
  person timelines unless `dates` are given, so relatives' events from before
  the person's birth and after their death are listed as well

## [2.1.0] - 2026-10-02

### Added

- Add SixLabors.ImageSharp 3.1.12 to render media thumbnails; it is fully
  managed, so the Docker image and MCP Bundle need no native libraries
- Add `THIRD-PARTY-NOTICES.txt` with the licenses of the bundled NuGet packages
  and the .NET runtime. MCP Bundles now include it, the Docker image includes
  it and `LICENSE`, and a test fails when the restored packages and the list
  differ

### Changed

- Render `read_media` thumbnails and `gramps://media/{handle}/thumbnail/{size}`
  on the server from the original file instead of the Gramps Web thumbnail
  endpoint, which always returns AVIF that MCP clients cannot display. Previews
  are JPEG, or PNG when the image has transparency, follow EXIF orientation,
  are never upscaled, and are re-encoded from pixels so EXIF, GPS, XMP, IPTC,
  and ICC metadata are not sent
- Default the thumbnail size to 1568 pixels on the long edge, up from 256, so
  handwriting and small print in document scans stay legible; `size` accepts
  1 to 4096
- Render thumbnails from JPEG, PNG, GIF, WebP, BMP, TIFF, TGA, PBM, and QOI
  originals, using the first page of multi-page files; reject non-image media
  such as PDF and audio, and AVIF, HEIC, HEIF, JPEG XL, and SVG images, before
  downloading the original
- Download originals for thumbnails up to 50 MiB, or `GRAMPS_MEDIA_MAX_BYTES`
  if larger, and up to 100 megapixels; `GRAMPS_MEDIA_MAX_BYTES` still limits
  the preview returned to the client
- Return media files of any MIME type in `read_media` file mode and the file
  resource; images other than JPEG, PNG, GIF, and WebP are returned as an
  embedded blob with a hint, which points to thumbnail mode when the server can
  render the format
- Update the README, security and privacy policies, architecture, developer,
  migration, and tool documentation, the system prompt, Docker Compose, MCPB
  metadata, and GitHub Pages for the new media behavior
- Show the Gramps ID and age of relatives in `get_timeline` rows, and the
  person's own age; show the role only when it is not Primary instead of on
  every row; and list up to 5 people and families of each event on place
  timelines with their roles. A zero age, such as "0 days" on birth rows, is
  left out
- Name the place once above a place timeline, with its Gramps ID, instead of
  on every row
- Show a family's parents and children in `get_object` without `extended` by
  name, Gramps ID, birth, and death, with the marriage, the divorce, and each
  event's type, date, and place, from one request instead of handles
- Show the parents, spouse, and children in each family of an extended person
  `get_object` by name, Gramps ID, birth, and death, with the family's Gramps
  ID, marriage, and divorce, from the person request instead of handles
- Show a place's enclosing places and hierarchy in `get_object` by name, type,
  and Gramps ID from the same request instead of one request per parent
- Show the page count and total in `search` results, and the total when the
  page is past the last one
- Show `get_recent_changes` as one entry per transaction with its ID, UTC time,
  description, user, undo flag, and each changed object's class, change kind,
  and handle, up to 10 objects per transaction, instead of raw JSON
- Show `get_relations` with both people by name, the closest relationship as a
  sentence, generations to the common ancestor, and every relationship with up
  to 10 common ancestors by name and the rest by handle, instead of raw JSON;
  the people and relationships load in parallel and the common ancestors in one
  request
- Load place timeline events, each `get_person_tree` generation, and
  `get_relations` common ancestors in batches of up to 50 objects with the list
  endpoint's `handles` filter (Gramps Web API 3.14+), instead of one request
  per object. Servers that reject or ignore the filter get one request per
  object, up to 4 at a time, and the server answer is remembered per API URL
  and tree
- Read a place once per place timeline instead of twice
- Refetch the events, citations, and media of an extended person or family
  `get_object` in one batch per type, the three in parallel, instead of one
  request per object. With the type cache below, a person with six events at
  places and one citation takes 3 requests after the first call instead of 16
- Build `get_person_tree` rows from the person profile in the batch instead of
  reading each person's birth and death events and places; an ancestor tree
  takes about two requests per generation instead of several per person. Rows
  show the name in the tree's display format, "Surname, Given, b. 1815 in
  London, d. 1852 [I0001]", instead of "Given Surname"
- Label baptism, christening, burial, and cremation dates by event type in
  `get_person_tree` rows, family members, `get_relations`, and people in
  `search` and `list_objects`, e.g. "burial 1950", instead of showing them as
  birth and death
- Build `search` and `list_objects` lines for people, families, events, and
  citations from the `profile=self` summary in the same response instead of
  reading each person's birth event and place, each family's parents, each
  event's place, and each citation's source; a search page takes one request
  plus type labels instead of up to three per hit. Hits without a usable
  embedded object are read in one batch per type
- Show people in `search` and `list_objects` as "Surname, Given, b. 1815 in
  London, d. 1852" in the tree's name display format, with death and baptism
  or burial fallbacks, instead of "Given Surname (b. 1815 in London)"; family
  partners use the display format too. Display names leave out the separator
  of an empty name part, so a person without a surname shows as "Anna"
- Keep type vocabularies between tool calls instead of reading them in every
  call: default types for the life of the process and custom types for 10
  minutes; failed reads are not kept. After the first call, an extended person
  `get_object` makes 8 fewer requests and an event `list_objects` page takes 1
  instead of 2
- Reject a tool call with an argument the tool does not have, such as `extend`
  for `extended` or `object_type` for `objectType`, and suggest the likely
  parameter; such arguments were ignored, so a misspelled option had no effect
- Describe the Gramps ID prefixes in `get_object`, the place lookup by Gramps
  ID, handle, or name in `add_event_to_person`, and the undo marker and
  10-object limit in `get_recent_changes` in the tool descriptions
- Document the `GRAMPS_MEDIA_*` variables in MCP Registry metadata and the
  Dockerfile; list read-only mode, the prompts, and the Linux MCP Bundles on
  GitHub Pages; and correct the tool catalog, system prompt, architecture,
  data model, developer guide, API inventory, and release checklist

### Removed

- Remove `GRAMPS_MEDIA_ALLOWED_MIME_TYPES` and the MCPB "Allowed MIME types"
  setting; access is controlled by `GRAMPS_MEDIA_RESOURCES_ENABLED`,
  `GRAMPS_MEDIA_ALLOW_PRIVATE`, and `GRAMPS_MEDIA_MAX_BYTES`. The server
  ignores the variable and logs a startup warning while it is set

### Fixed

- Say in the `update_source` description that `[]` for `repositoryHandles`
  clears the repository links in replace mode, as it does; the description
  said an empty list was ignored
- Resolve media Gramps IDs by the Gramps default `O` prefix instead of `M`, so
  `get_object`, `read_media`, `update_media`, and `delete_object` accept IDs
  like `O0001`
- Filter `list_objects` citations by `sourceHandle` through a Gramps QL
  `source_handle` condition, combined with any `gql`; Gramps Web has no
  `source_handle` query parameter and returned HTTP 422
- Show birth and death from fallback events only where the person has the
  Primary role, so a parent no longer shows a child's birth as their own
- Report server errors, network errors, and timeouts during Gramps ID
  resolution instead of treating them as a missing object; only HTTP 400, 404,
  and 422 still fall back to the original value
- Show relatives' names in `get_timeline`; the server read a `name` field that
  Gramps Web does not send, so relatives' events were unnamed
- Leave a missing type, date, or place out of `search` and `list_objects`
  event lines instead of showing dashes
- Sort `get_timeline` events dated before the year 1000 by year; they were
  listed after the undated events. Place timeline events of the same year
  follow their dates instead of the order of the place's backlinks
- Name the `objectType` parameter in the `list_objects` error for an unknown
  type instead of `object_type`
- List the default types in `gramps://types` and `get_reference(topic:
  "types")` when the custom types endpoint fails, instead of failing
- Explain a Gramps ID that was not found instead of suggesting `get_object`
  with the same ID: an ID with another type's prefix names that type and how
  to read it, an unknown prefix gets the right one, and a missing ID points to
  `search` and `list_objects`
- Log in to Gramps Web once instead of twice at startup: the connectivity
  check and `GET /health` take their token from the token cache the tools use.
  The first tool call no longer logs in again and hits the rate limit on
  `/api/token/` (HTTP 429), and health probes no longer log in each time. A
  check whose cached token is rejected replaces it once, as tool calls do
- Accept a custom type added in Gramps after the server read the types: write
  tools read custom types again before rejecting a type, instead of rejecting
  it for up to 10 minutes
- Name a missing required argument, or an argument whose value has the wrong
  type, and list the tool's parameters, instead of the bare "An error occurred
  invoking" error
- Replace an access token that Gramps Web rejects and retry the request once.
  After Gramps Web restarted with a new `SECRET_KEY`, every tool call failed
  with HTTP 422 "Signature verification failed" until the cached token expired
  up to 15 minutes later. The server now refreshes the token, or logs in again
  when the refresh token is rejected too. Requests rejected together replace
  the token once, and Gramps Web validation errors with HTTP 422 are not
  retried

## [2.0.1] - 2026-10-01

### Added

- Add `GRAMPS_LOG_LEVEL` to set the log level for server messages; blank,
  unknown, or unresolved values fall back to `Information`

### Changed

- Log only method, path without query string, status, duration, and body
  length for Gramps API calls at `Information`; log request and response
  bodies and full URLs, which contain genealogy data, only at `Debug` or `Trace`
- Document `GRAMPS_LOG_LEVEL` in README, Docker Compose, the Dockerfile, MCP
  Registry metadata, MCPB docs, and GitHub Pages; correct the data retention
  section of the privacy policy

### Fixed

- Treat unresolved `${...}` placeholders from blank optional MCPB fields as
  unset, so a blank refresh token no longer makes every request fail with
  HTTP 422
- Fall back to password login when Gramps Web rejects a refresh token with
  HTTP 422 as well as 401
- Request the first page in `get_recent_changes` so `pagesize` applies instead
  of returning the entire history

## [2.0.0] - 2026-10-01

### Added

- Vendor the generated Gramps Web API 3.22.1 OpenAPI 3 schema and use it for
  DTO contract checks, retaining the older Swagger 2 schema only for four
  omitted extended definitions
- Add a migration guide from 1.x with all removed tool mappings, changed
  arguments, link-update semantics, and tool availability checks
- Document `linkMode` in the existing input-guide resource and expose it as
  `get_reference(topic: "input-guide", section: "link_updates")`; add
  `change-link` and `cite-fact` MCP prompts
- Add `linkMode` (`replace`, `add`, `remove`) to the nine update tools with
  link lists, preserving existing metadata when adding references; update tool
  descriptions, MCP guidance, README, and catalog examples
- Support `GRAMPS_REFRESH_TOKEN` authentication without a username or password,
  including instances with local password authentication disabled

### Changed

- Include place-only birth/death details in `add-person` and make
  `research-person` request timelines and tree branches only when relevant
- Make person and family creation hints context-aware, including birth/death
  events created by `quick_add_person`, without additional API reads; avoid
  suggesting duplicate events and preserve full-list update warnings
- Replace the ten entity-specific delete tools with `delete_object`, which selects
  the record type through `objectType` while retaining backlink protection and
  explicit `force` handling
- Replace ten entity-specific read tools and `find_by_gramps_id` with
  `get_object`; it infers the object type from a Gramps ID prefix and requires
  `objectType` only for opaque handles
- Consolidate generic read and delete operations in `ObjectTools.cs`, including
  their unit tests
- Replace four compatibility reference tools with `get_reference`, whose `topic`
  selects the resource and whose optional `section` limits input-guide or type
  results to the needed data
- Replace `get_ancestors` and `get_descendants` with `get_person_tree`, whose
  `direction` selects ancestors or descendants
- Replace person, family, and place timeline tools with `get_timeline`, whose
  `objectType` selects the timeline owner and limits relative-event filters to people
- Replace `get_media_thumbnail` and `get_media_file` with `read_media`, defaulting
  to thumbnail mode (256 pixels); file mode returns typed image, audio, or blob
  content and rejects the thumbnail-only `size` parameter. Media resource URIs
  and size, MIME, and private-record safeguards are unchanged
- Reduce the MCP catalog from 57 to 31 tools and update the GitHub Pages site,
  MCP Bundle metadata, prompts, and tool documentation
- Publish only read-only tools when `GRAMPS_READ_ONLY=true`, while retaining
  server-side protection against direct calls to write tools
- Hide `read_media` from `tools/list` when
  `GRAMPS_MEDIA_RESOURCES_ENABLED=false`, while retaining its direct-call
  configuration checks and media metadata access through `get_object`
- Expose refresh-token authentication in Docker Compose, MCP Registry, MCPB,
  GitHub Pages, and the remaining setup documentation
- Deduplicate identical JSON reads within each read-only MCP tool call,
  including concurrent requests; discard the cache after the call and allow
  retries after failed requests without caching write-tool reads
- Load only the type-label categories needed by search results
- Reuse embedded search objects when their handles and required summary fields
  are valid, falling back to detail endpoints for missing or incompatible data;
  preserve sequential processing and result order

### Fixed

- Preserve explicit empty arrays in PUT bodies so removing the last link sends
  an empty list to Gramps Web
- Serialize update read/modify/write sequences and `add_event_to_person` within
  the process when the mutation gate is enabled, retaining per-write throttling
- Calculate paginated-list page totals and row numbers from the requested page
  size, including a partial final page
- Update create-response guidance to use current `eventRefs` and `childRefs`
  parameters, and explain that updates replace full reference lists
- Send refresh tokens in the Bearer authorization header instead of the JSON
  body, avoiding failed token refreshes and unnecessary password logins
- Replace raw HTML from search HTTP 500 errors with guidance to simplify the
  query, use `list_objects`, or check the Gramps Web logs and search index

## [1.0.8] - 2026-09-18

### Fixed

- Send an application name and build version in the `User-Agent` header on all Gramps Web requests, including authentication, media downloads, and health checks ([#2](https://github.com/Scormave/gramps-web-mcp/issues/2))

### Changed

- Upgrade the server and tests to .NET 10 LTS, including SDK selection, CI, MCPB build instructions, and GitHub Pages documentation
- Move Docker build and runtime images to .NET 10 on Ubuntu 24.04 (Noble)
- Clarify runtime modes and configuration defaults in the README

## [1.0.7] - 2026-08-17

### Added

- Optional HTTP/SSE authentication via `MCP_API_KEY` (Bearer or `X-Api-Key` header); startup warning when MCP is reachable on a non-loopback bind without a key
- In-process mutation write policy: serialize create/update/delete HTTP calls by default (`GRAMPS_MUTATION_SERIALIZE`), optional `GRAMPS_MUTATION_MIN_INTERVAL_MS` pacing, and retryable MCP errors for SQLite `database is locked` and upstream HTTP 429
- Linux MCPB release artifacts (`linux-x64`, `linux-arm64`) alongside macOS and Windows bundles

### Changed

- `.env.example` and `docker-compose.example.yml` document optional media and transport settings
- `server.json`, `README.md`, and release docs clarify why the registry package declares `stdio` while the Docker image defaults to HTTP
- MCP Registry publish workflow updates all OCI package identifiers in `server.json`

## [1.0.6] - 2026-07-15

### Added

- Place hierarchy in `get_place` (cycle-safe walk up to 6 levels), dated parent enclosure refs, and alternate names with language/date on create and update
- Date parser accepts ISO day/month ranges, mixed-precision dashes (`1703-1914-08-31`), open-ended forms, richer `between` / `from`…`to` sides, and explicit `from DATE` / `to DATE` (Gramps From/To modifiers)
- Date parser accepts English month forms matching tool output (`1 Jul 1919`, `July 1919`, `from 1 Oct 1929 to 27 Sep 1937`)
- Media list and search rows show the Gramps description alongside the filename when both are present
- GitHub Pages landing site (`site/`) with deploy workflow

### Fixed

- Place hierarchy in `get_place` lists parent places only (subject place no longer duplicated from the header)
- Empty enclosure and alternate-name dates no longer render as blank `[]` brackets in place output

### Changed

- Ambiguous dash dates default to span/From for places; events, citations, and media use range/After via `DateIntervalPreference`
- Place write inputs rename `enclosedByHandles` to `enclosedBy` (handles, objects, or `HANDLE::date`); empty-list semantics: omit = keep, `[]` = clear
- Place tool docs and `get_input_guide` clarify `enclosedBy` and dated alternate-name / enclosure examples
- Unrecognized agent date strings now fail validation instead of being stored as Gramps text-only dates

## [1.0.5] - 2026-07-06

### Added

- `GetMediaFile` returns typed MCP content blocks (image, audio, or embedded blob) for allowlisted MIME types instead of rejecting non-image media

### Fixed

- Re-authenticate automatically when token refresh returns 401 after Gramps Web restarts invalidate cached refresh tokens
- Parse stringified JSON `primaryName` and alternate name values before falling back to plain name lines, so structured name parts (patronymic, prefix, connector, title) are preserved
- Resolve surname origin labels from Gramps Web default and custom `name_origin_types` instead of hardcoded mappings
- Accept camelCase and semantic alias JSON on structured ref inputs (`callNumber`, `noteList`, `relationship`, etc.); outbound API payloads still use snake_case

### Changed

- Console logging uses a minimal one-line format (`info: message`) without category names; framework logs below Warning are suppressed to reduce `/health` probe noise

## [1.0.4] - 2026-06-28

### Fixed

- Tools documented Gramps ID support via handle parameters but passed IDs like `I0002` straight to `/api/.../{handle}`, causing false "not found" errors while `find_by_gramps_id` worked; advertised handle inputs now resolve through `HandleResolver` before API calls
- Console logging on stdio transport wrote to stdout, so Claude Desktop and other MCP clients tried to parse startup and HTTP log lines as JSON-RPC; all console logs now go to stderr

### Changed

- Gramps ID to handle resolution is cached in memory (10-minute TTL, scoped per API URL and tree) to avoid repeated list-endpoint queries during multi-step agent workflows

## [1.0.3] - 2026-06-27

### Fixed

- Shared JWT token cache across concurrent API clients so parallel MCP tool calls no longer each POST `/api/token/` and hit Gramps Web rate limits (HTTP 429)
- Included date in `get_media` output (was omitted from the formatter despite being present in the API response)

### Changed

- Reduced `/health` response to a minimal `{ "status": "healthy" | "unhealthy" }` payload instead of exposing API URL, tree, database, and Gramps version to unauthenticated callers
- Docker release workflow now runs `dotnet test` before building and pushing the container image (GitHub Actions and Gitea Actions)

## [1.0.2] - 2026-06-26

### Added

- Claude Desktop MCPB (`.mcpb`) packaging with self-contained binaries for macOS and Windows
- Tag-driven GitHub Release workflow for per-platform desktop extension bundles
- [`PRIVACY.md`](PRIVACY.md) and MCPB manifest for Connectors Directory readiness
- Explicit MCP tool annotations (`title`, `readOnlyHint`, `destructiveHint`) on all 57 tools

### Changed

- Upgraded `ModelContextProtocol` packages to 1.3.0 for tool annotation support

## [1.0.1] - 2026-06-24

### Added

- `GET /health` HTTP endpoint for Docker `HEALTHCHECK` and Unraid monitoring
- Startup log line confirming Gramps Web connectivity (`Connected to Gramps Web at …`)
- [`docker-compose.example.yml`](docker-compose.example.yml) stack for Gramps Web + MCP on one network
- MCP Registry metadata and automated publishing on version tags
- OCI image ownership label for MCP Registry validation

### Changed

- Docker release workflow now publishes the MCP Registry entry after tagged image builds

## [1.0.0] - 2026-06-23

### Added

- Initial public release of the Gramps Web MCP server (.NET 8)
- 57 MCP tools for people, families, events, places, sources, citations, notes,
  media, repositories, tags, search, and composite workflows
- MCP resources (`gramps://input-guide`, `gramps://types`, `gramps://metadata`,
  `gramps://name-settings`) and compatibility tools
- Opt-in binary MCP resources for media thumbnails and full files, guarded by
  size limits, MIME allowlists, and private-record defaults.
- Open WebUI-compatible media image tools for thumbnail and full-file photo
  analysis when MCP resources are not available to the client.
- MCP prompts for common genealogy workflows
- stdio, Streamable HTTP, and legacy SSE transports
- Read-only mode that keeps tools visible while blocking mutation calls
- Docker image published to `ghcr.io/scormave/gramps-web-mcp`
- Contract tests against vendored Gramps Web OpenAPI spec

[Unreleased]: https://github.com/Scormave/gramps-web-mcp/compare/v3.1.1...HEAD
[3.1.1]: https://github.com/Scormave/gramps-web-mcp/compare/v3.1.0...v3.1.1
[3.1.0]: https://github.com/Scormave/gramps-web-mcp/compare/v3.0.0...v3.1.0
[3.0.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.12.1...v3.0.0
[2.12.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.12.0...v2.12.1
[2.12.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.6...v2.12.0
[2.11.6]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.5...v2.11.6
[2.11.5]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.4...v2.11.5
[2.11.4]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.3...v2.11.4
[2.11.3]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.2...v2.11.3
[2.11.2]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.1...v2.11.2
[2.11.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.11.0...v2.11.1
[2.11.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.10.1...v2.11.0
[2.10.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.10.0...v2.10.1
[2.10.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.9.1...v2.10.0
[2.9.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.9.0...v2.9.1
[2.9.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.8.1...v2.9.0
[2.8.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.8.0...v2.8.1
[2.8.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.7.0...v2.8.0
[2.7.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.6.0...v2.7.0
[2.6.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.5.2...v2.6.0
[2.5.2]: https://github.com/Scormave/gramps-web-mcp/compare/v2.5.1...v2.5.2
[2.5.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.5.0...v2.5.1
[2.5.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.4.0...v2.5.0
[2.4.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.3.1...v2.4.0
[2.3.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.3.0...v2.3.1
[2.3.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.2.0...v2.3.0
[2.2.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.1.1...v2.2.0
[2.1.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.1.0...v2.1.1
[2.1.0]: https://github.com/Scormave/gramps-web-mcp/compare/v2.0.1...v2.1.0
[2.0.1]: https://github.com/Scormave/gramps-web-mcp/compare/v2.0.0...v2.0.1
[2.0.0]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.8...v2.0.0
[1.0.8]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.7...v1.0.8
[1.0.7]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.6...v1.0.7
[1.0.6]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.5...v1.0.6
[1.0.5]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.4...v1.0.5
[1.0.4]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.3...v1.0.4
[1.0.3]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.2...v1.0.3
[1.0.2]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.1...v1.0.2
[1.0.1]: https://github.com/Scormave/gramps-web-mcp/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/Scormave/gramps-web-mcp/releases/tag/v1.0.0

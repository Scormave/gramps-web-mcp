using System.ComponentModel;
using System.Text.Json;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Dates;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Serialization;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Resources;

/// <summary>
/// MCP resources with reference/discovery data used by agents before write operations.
/// </summary>
[McpServerResourceType]
public sealed class GrampsResources
{
    [McpServerResource(
        Name = "input-guide",
        UriTemplate = "gramps://input-guide",
        MimeType = "application/json")]
    [Description("Complete write-input reference: date formats, structured fields, link updates, and full Name schema.")]
    public static Task<TextResourceContents> GetInputGuide()
    {
        return Task.FromResult(new TextResourceContents
        {
            Uri = "gramps://input-guide",
            MimeType = "application/json",
            Text = BuildInputGuideText()
        });
    }

    [McpServerResource(
        Name = "types",
        UriTemplate = "gramps://types",
        MimeType = "text/plain")]
    [Description("Read-only type vocabularies (built-in + custom) for validating type/role/origin strings.")]
    public static async Task<TextResourceContents> GetTypes(GrampsApiClient client)
    {
        try
        {
            return new TextResourceContents
            {
                Uri = "gramps://types",
                MimeType = "text/plain",
                Text = await FetchTypesTextAsync(client)
            };
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "metadata",
        UriTemplate = "gramps://metadata",
        MimeType = "text/plain")]
    [Description("Connection and tree metadata (API version, tree id/name, owner, default person, etc.).")]
    public static async Task<TextResourceContents> GetMetadata(GrampsApiClient client)
    {
        try
        {
            return new TextResourceContents
            {
                Uri = "gramps://metadata",
                MimeType = "text/plain",
                Text = await FetchMetadataTextAsync(client)
            };
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "name-settings",
        UriTemplate = "gramps://name-settings",
        MimeType = "text/plain")]
    [Description("Name display format definitions and surname grouping rules configured in this tree.")]
    public static async Task<TextResourceContents> GetNameSettings(GrampsApiClient client)
    {
        try
        {
            return new TextResourceContents
            {
                Uri = "gramps://name-settings",
                MimeType = "text/plain",
                Text = await FetchNameSettingsTextAsync(client)
            };
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "filter-rules",
        UriTemplate = "gramps://filter-rules",
        MimeType = "text/plain")]
    [Description("How Gramps filter rules select records in list_records, with the number of rules and the saved filters of each type.")]
    public static async Task<TextResourceContents> GetFilterRules(GrampsApiClient client)
    {
        try
        {
            return new TextResourceContents
            {
                Uri = "gramps://filter-rules",
                MimeType = "text/plain",
                Text = await FetchFilterRulesTextAsync(client)
            };
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "filter-rules-of-type",
        UriTemplate = "gramps://filter-rules/{objectType}",
        MimeType = "text/plain")]
    [Description("The Gramps filter rules of one type (people, families, events, places, citations, sources, repositories, media or notes) with their values, and its saved filters.")]
    public static async Task<TextResourceContents> GetFilterRulesOfType(string objectType, GrampsApiClient client)
    {
        try
        {
            return new TextResourceContents
            {
                Uri = $"gramps://filter-rules/{Uri.EscapeDataString(objectType)}",
                MimeType = "text/plain",
                Text = await FetchFilterRulesTextAsync(client, objectType)
            };
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "media-file",
        UriTemplate = "gramps://media/{handle}/file",
        MimeType = "application/octet-stream")]
    [Description(
        "Opt-in original media file bytes, limited by GRAMPS_MEDIA_MAX_BYTES. " +
        "Prefer the thumbnail resource for AI analysis when the original is not required.")]
    public static async Task<BlobResourceContents> GetMediaFile(
        string handle,
        GrampsApiClient client,
        GrampsConfig config,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var mediaFile = await ReadMediaAsync(handle, client, config, cancellationToken);

            return BlobResourceContents.FromBytes(
                mediaFile.Binary.Bytes,
                mediaFile.ResourceUri,
                mediaFile.MimeType);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerResource(
        Name = "media-thumbnail",
        UriTemplate = "gramps://media/{handle}/thumbnail/{size}",
        MimeType = "image/*")]
    [Description(
        "Opt-in JPEG preview (PNG when transparent) rendered from an image original, at most {size} pixels on the long edge " +
        "(1 to 4096; 1568 keeps document scans legible). Metadata such as EXIF GPS is stripped. " +
        "Recommended before requesting full-resolution genealogy media.")]
    public static async Task<BlobResourceContents> GetMediaThumbnail(
        string handle,
        int size,
        GrampsApiClient client,
        GrampsConfig config,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var thumbnail = await ReadMediaAsync(handle, client, config, cancellationToken, thumbnailSize: size);

            return BlobResourceContents.FromBytes(
                thumbnail.Binary.Bytes,
                thumbnail.ResourceUri,
                thumbnail.MimeType);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    internal static async Task<string> FetchTypesTextAsync(GrampsApiClient client, string? section = null)
    {
        // An explicit listing should show custom types added since the cached read.
        var types = await TypeCache.GetTypesAsync(client, reloadCustom: true);

        if (string.IsNullOrWhiteSpace(section))
            return TypesFormatter.FormatTypesResponse(types);

        var normalizedSection = section.Trim();
        var category = types.FirstOrDefault(pair =>
            string.Equals(pair.Key, normalizedSection, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(category.Key))
        {
            var available = string.Join(", ", types.Keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase));
            throw McpToolErrors.ValidationError(
                $"Unknown types section '{section}'. Available sections: {available}.");
        }

        return TypesFormatter.FormatTypesResponse(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [category.Key] = category.Value
            });
    }

    internal static async Task<string> FetchMetadataTextAsync(GrampsApiClient client)
    {
        var metadata = await client.GetAsync<JsonElement>("/api/metadata/");
        string? defaultPersonFullName = null;
        if (metadata.TryGetProperty("default_person", out var defaultPersonEl)
            && defaultPersonEl.ValueKind == JsonValueKind.String)
        {
            var handle = defaultPersonEl.GetString();
            if (!string.IsNullOrEmpty(handle))
            {
                try
                {
                    var person = await client.GetAsync<GrampsPerson>(
                        $"/api/people/{Uri.EscapeDataString(handle)}");
                    if (person.PrimaryName != null)
                        defaultPersonFullName = GrampsValueFormatter.FormatName(person.PrimaryName);
                }
                catch
                {
                    // Keep handle-only output if the person cannot be loaded.
                }
            }
        }

        return SystemFormatter.FormatMetadata(metadata, defaultPersonFullName);
    }

    internal static async Task<string> FetchNameSettingsTextAsync(GrampsApiClient client, string? section = null)
    {
        var normalizedSection = section?.Trim().ToLowerInvariant();
        if (normalizedSection is not (null or "" or "formats" or "groups"))
        {
            throw McpToolErrors.ValidationError(
                $"Unknown name-settings section '{section}'. Available sections: formats, groups.");
        }

        if (normalizedSection == "formats")
        {
            var formatsOnly = await client.GetAsync<dynamic>("/api/name-formats/");
            return $"NAME FORMATS\n{new string('=', 60)}\n\n{JsonResponseFormatter.FormatDynamic(formatsOnly)}";
        }

        if (normalizedSection == "groups")
        {
            var groupsOnly = await client.GetAsync<dynamic>("/api/name-groups/");
            return $"NAME GROUPS\n{new string('=', 60)}\n\n{JsonResponseFormatter.FormatDynamic(groupsOnly)}";
        }

        var formatsTask = client.GetAsync<dynamic>("/api/name-formats/");
        var groupsTask = client.GetAsync<dynamic>("/api/name-groups/");
        await Task.WhenAll(formatsTask, groupsTask);
        var formats = await formatsTask;
        var groups = await groupsTask;
        return $"NAME FORMATS\n{new string('=', 60)}\n\n{JsonResponseFormatter.FormatDynamic(formats)}\n\n" +
               $"NAME GROUPS\n{new string('=', 60)}\n\n{JsonResponseFormatter.FormatDynamic(groups)}";
    }

    /// <summary>
    /// The filter overview of every type, or the rules of one type when <paramref name="section"/> names it
    /// (an object type such as people, or a Gramps namespace such as Person).
    /// </summary>
    internal static async Task<string> FetchFilterRulesTextAsync(GrampsApiClient client, string? section = null)
    {
        if (string.IsNullOrWhiteSpace(section))
            return FilterRulesFormatter.FormatOverview(await client.GetAsync<JsonElement>("/api/filters/"));

        var normalizedSection = section.Trim();
        var objectType = FilterRules.Namespaces
            .FirstOrDefault(pair =>
                string.Equals(pair.Key, normalizedSection, StringComparison.OrdinalIgnoreCase)
                || string.Equals(pair.Value, normalizedSection, StringComparison.OrdinalIgnoreCase))
            .Key;
        if (objectType == null)
            throw McpToolErrors.ValidationError(
                $"Unknown filter-rules section '{section}'. Available sections: {string.Join(", ", FilterRules.Namespaces.Keys)}.");

        return FilterRulesFormatter.FormatType(
            objectType,
            await client.GetAsync<JsonElement>($"/api/filters/{objectType}"));
    }

    /// <summary>Reads the original under a single deadline, then renders a local preview when requested.</summary>
    internal static async Task<MediaBinaryDownload> ReadMediaAsync(
        string handle, GrampsApiClient client, GrampsConfig config, CancellationToken cancellationToken,
        int? thumbnailSize = null, MediaRegion? region = null, bool resolveGrampsId = false)
    {
        EnsureMediaResourcesEnabled(config);
        EnsureMediaHandle(handle);
        if (thumbnailSize.HasValue)
            MediaPreviewRenderer.EnsureValidSize(thumbnailSize.Value);

        var (media, original, uri) = await client.WithMediaReadTimeoutAsync(async token =>
        {
            // ID lookups can be shared by other calls. Cancel only this caller's wait.
            var resolved = resolveGrampsId
                ? await HandleResolver.ResolveToHandleAsync(handle, client, "media").WaitAsync(token)
                : handle;
            var path = $"media/{Uri.EscapeDataString(resolved)}";
            var metadata = await client.GetOrNullIfNotFoundAsync<GrampsMedia>($"/api/{path}", token)
                ?? throw McpToolErrors.ValidationError($"Media not found: {resolved}");
            EnsurePrivateAllowed(metadata, config);
            var maxBytes = config.MediaMaxBytes;
            if (thumbnailSize.HasValue)
            {
                MediaPreviewRenderer.EnsurePreviewableMime(NormalizeMimeType(metadata.Mime));
                maxBytes = Math.Max(maxBytes, MediaPreviewRenderer.SourceMaxBytes);
            }

            var binary = await client.ReadMediaBytesAsync($"/api/{path}/file", maxBytes, token);
            return (metadata, binary, $"gramps://{path}");
        }, cancellationToken);

        if (thumbnailSize is not { } size)
            return new MediaBinaryDownload(media, original, EffectiveMimeType(original.MimeType, media.Mime), $"{uri}/file");

        cancellationToken.ThrowIfCancellationRequested();
        var preview = MediaPreviewRenderer.Render(original.Bytes.Span, size, region);
        if (preview.Bytes.Length > config.MediaMaxBytes)
            throw McpToolErrors.ValidationError(
                $"Thumbnail is {preview.Bytes.Length} bytes, exceeding the configured limit of {config.MediaMaxBytes} bytes (GRAMPS_MEDIA_MAX_BYTES). Request a smaller size.");

        return new MediaBinaryDownload(media, new GrampsBinaryResponse(preview.Bytes, preview.MimeType),
            preview.MimeType, $"{uri}/thumbnail/{size}");
    }

    internal static void EnsureMediaHandle(string handle)
    {
        if (string.IsNullOrWhiteSpace(handle))
            throw McpToolErrors.ValidationError("Media handle must not be empty.");
    }

    internal static void EnsureMediaResourcesEnabled(GrampsConfig config)
    {
        if (!config.MediaResourcesEnabled)
            throw McpToolErrors.ValidationError(
                "Media file resources are disabled. Set GRAMPS_MEDIA_RESOURCES_ENABLED=true to expose media bytes.");
    }

    internal static void EnsurePrivateAllowed(GrampsMedia media, GrampsConfig config)
    {
        if (media.Private && !config.MediaAllowPrivate)
            throw McpToolErrors.ValidationError(
                "Media file resources are blocked for private media records. Set GRAMPS_MEDIA_ALLOW_PRIVATE=true to allow them.");
    }

    internal static string EffectiveMimeType(string? responseMimeType, string? fallbackMimeType)
    {
        return NormalizeMimeType(responseMimeType)
               ?? NormalizeMimeType(fallbackMimeType)
               ?? "application/octet-stream";
    }

    /// <summary>
    /// Image types MCP vision clients accept as image content; other images are returned as blobs.
    /// </summary>
    private static readonly HashSet<string> ClientImageMimeTypes = new(StringComparer.Ordinal)
    {
        "image/jpeg",
        "image/png",
        "image/gif",
        "image/webp"
    };

    internal static IReadOnlyList<ContentBlock> ToMediaFileContentBlocks(MediaBinaryDownload mediaFile)
    {
        var bytes = mediaFile.Binary.Bytes;
        var mimeType = mediaFile.MimeType;

        if (ClientImageMimeTypes.Contains(mimeType))
            return [ImageContentBlock.FromBytes(bytes, mimeType)];

        if (mimeType.StartsWith("audio/", StringComparison.Ordinal))
            return [AudioContentBlock.FromBytes(bytes, mimeType)];

        var blob = new EmbeddedResourceBlock
        {
            Resource = BlobResourceContents.FromBytes(bytes, mediaFile.ResourceUri, mimeType)
        };
        if (!mimeType.StartsWith("image/", StringComparison.Ordinal))
            return [blob];

        var hint = $"'{mimeType}' is returned as an embedded resource because MCP clients cannot display it as an image.";
        if (MediaPreviewRenderer.CanRenderMime(mimeType))
            hint += " Use get_media_image with mode thumbnail for a viewable JPEG or PNG preview.";
        return [blob, new TextContentBlock { Text = hint }];
    }

    internal static CallToolResult ToMediaFileCallToolResult(MediaBinaryDownload mediaFile)
    {
        return new CallToolResult
        {
            Content = [.. ToMediaFileContentBlocks(mediaFile)]
        };
    }

    private static string? NormalizeMimeType(string? mimeType)
    {
        var normalized = mimeType?.Split(';', 2)[0].Trim().ToLowerInvariant();
        return string.IsNullOrWhiteSpace(normalized)
            ? null
            : normalized;
    }

    internal sealed record MediaBinaryDownload(
        GrampsMedia Media,
        GrampsBinaryResponse Binary,
        string MimeType,
        string ResourceUri);

    internal static string BuildInputGuideText(string? section = null)
    {
        var dates = BuildDateInputGuidePayload();
        var structuredFields = BuildStructuredFieldInputGuidePayload();
        var nameSchema = BuildNameSchemaPayload();
        var linkUpdates = BuildLinkUpdatesGuidePayload();
        var guide = new
        {
            dates,
            structured_fields = structuredFields,
            name_schema = nameSchema,
            link_updates = linkUpdates
        };
        if (string.IsNullOrWhiteSpace(section))
            return JsonSerializer.Serialize(guide, new JsonSerializerOptions { WriteIndented = true });

        var normalizedSection = section.Trim().ToLowerInvariant();
        object? selected = normalizedSection switch
        {
            "dates" => dates,
            "structured_fields" => structuredFields,
            "name_schema" => nameSchema,
            "link_updates" => linkUpdates,
            "structured_fields.names" => new Dictionary<string, object>
            {
                ["structured_fields"] = new Dictionary<string, object>
                {
                    ["names"] = GetStructuredFieldsSection(structuredFields, "names")
                }
            },
            "structured_fields.attributes" => BuildStructuredFieldsSection(structuredFields, "attributes"),
            "structured_fields.urls" => BuildStructuredFieldsSection(structuredFields, "urls"),
            "structured_fields.addresses" => BuildStructuredFieldsSection(structuredFields, "addresses"),
            "structured_fields.person_associations" => BuildStructuredFieldsSection(structuredFields, "person_associations"),
            "structured_fields.repository_refs" => BuildStructuredFieldsSection(structuredFields, "repository_refs"),
            _ => null
        };
        if (selected is null)
        {
            throw McpToolErrors.ValidationError(
                $"Unknown input-guide section '{section}'. Available sections: dates, name_schema, link_updates, structured_fields, structured_fields.names, structured_fields.attributes, structured_fields.urls, structured_fields.addresses, structured_fields.person_associations, structured_fields.repository_refs.");
        }

        return JsonSerializer.Serialize(
            new Dictionary<string, object> { [normalizedSection] = selected },
            new JsonSerializerOptions { WriteIndented = true });
    }

    private static object BuildLinkUpdatesGuidePayload() => new
    {
        applies_to = "Link-list parameters on update_person, update_family, update_event, update_place, update_source, update_citation, update_note, update_media, and update_repository. Names, attributes, addresses, and URLs always use replacement semantics; an attribute with the same type and value as a stored one keeps its citations, notes, and privacy. A new primary name keeps the stored one's citations and notes, and an alternate name keeps those of the stored alternate name with the same type, given name, and surnames, unless it sends citation_list or note_list ([] removes them). The attributes of event and media links follow linkMode with their link.",
        link_mode = new
        {
            add = "Default. Appends each reference whose handle is not linked yet, once. A reference already stored takes the fields the call sends for it (role, frel and mrel, call number, media type, date, region) and gains the citations, notes, and attributes it lacks, such as a citation on a child's link to the family or on a witness's link to an event; everything else stays. A bare handle changes nothing on a stored reference: its default role or Birth relations apply only to a new one. When a handle is linked more than once, a reference with a role updates the stored one with that role first, otherwise the first one the call has not updated. [] changes nothing.",
            remove = "Remove every reference matching each supplied handle; other references and metadata stay unchanged. Reference fields in the call are ignored. [] changes nothing.",
            replace = "Each supplied link list replaces the entire existing list; [] clears it. A reference that stays keeps its stored privacy, citations, notes, crop, and other metadata; fields the call sends overwrite them, and a bare handle keeps the stored role or relationship. Several references to the same handle are matched in order. List every reference that should stay."
        },
        rules = new[]
        {
            "Omit a link-list parameter to leave that list unchanged. One linkMode applies to every supplied link list in the call.",
            "Give an existing record by handle or Gramps ID, a tag by handle. A Gramps ID is looked up among the records the list links; " +
            "an unknown one is an error that names the field, and nothing is changed. Resolve an ambiguous name before changing links.",
            "For an event, child, repository, or place reference, include role or relationship metadata when adding if it is known. To change metadata on a stored link, pass that link with the new values in add mode; metadata the call does not send stays.",
            "An update whose only arguments are empty link lists is refused unless linkMode is replace, since it would change nothing.",
            "Add and remove in one workflow require separate calls. Concurrent edits by other Gramps Web clients or server processes are not locked by this MCP server."
        },
        examples = new[]
        {
            "update_person(identifier: \"PERSON_HANDLE\", noteHandles: [\"NOTE_HANDLE\"], linkMode: \"add\")",
            "update_person(identifier: \"PERSON_HANDLE\", eventRefs: [{ref: \"EVENT_HANDLE\", role: \"Primary\", attributes: [\"Age: 65\"]}], linkMode: \"add\")",
            "update_person(identifier: \"PERSON_HANDLE\", eventRefs: [{ref: \"EVENT_HANDLE\", role: \"Witness\", citation_list: [\"CITATION_HANDLE\"]}], linkMode: \"add\")",
            "update_family(identifier: \"FAMILY_HANDLE\", childRefs: [\"CHILD_HANDLE\"], linkMode: \"remove\")",
            "update_event(identifier: \"EVENT_HANDLE\", citationHandles: [\"CITATION_HANDLE\"], linkMode: \"add\")",
            "update_family(identifier: \"F0023\", childRefs: [\"I0045\"])",
            "update_family(identifier: \"F0023\", childRefs: [{ref: \"I0045\", frel: \"Adopted\", citation_list: [\"C0012\"]}])",
            "update_person(identifier: \"PERSON_HANDLE\", eventRefs: [\"EVENT_HANDLE::Witness\"])"
        }
    };

    private static object BuildStructuredFieldsSection(object structuredFields, string section) =>
        new Dictionary<string, object>
        {
            ["structured_fields"] = new Dictionary<string, object>
            {
                [section] = GetStructuredFieldsSection(structuredFields, section)
            }
        };

    private static object GetStructuredFieldsSection(object structuredFields, string section)
    {
        var root = JsonSerializer.SerializeToElement(structuredFields);
        if (section == "names")
        {
            return new Dictionary<string, JsonElement>
            {
                ["primary_and_alternate_names"] = root.GetProperty("primary_and_alternate_names").Clone()
            };
        }

        return root.GetProperty(section).Clone();
    }

    internal static object BuildStructuredFieldInputGuidePayload() => new
    {
        overview =
            "Create/update tools accept either JSON arrays of Gramps-shaped objects or simpler strings. " +
            "A parameter may be a JSON array, a single JSON string with multiple lines or | separators, or (where noted) a string starting with [ containing a JSON array.",
        primary_and_alternate_names = new
        {
            primary = new
            {
                grammar =
                    "Accepts a string or an object. " +
                    "(1) Simple string — optional 'NameType:: given|surname' or 'given surname' (last word is surname). " +
                    "Plain strings only split into given + surname and cannot create structured name parts like patronymic, prefix, connector, origin_type, title, suffix, call, nick, or famnick. " +
                    "(2) Object with the fields below, freely mixed with the native Gramps name fields " +
                    "(first_name, surname_list, date, citation_list, note_list, group_as, sort_as, display_as; see name_schema); " +
                    "citation_list and note_list (handles or Gramps IDs) cite and explain the name itself, such as the record that gives this spelling. " +
                    "Field names may be snake_case or camelCase (firstName, surnameList, originType). " +
                    "Any other field is rejected with an error that names it, so a misspelt field is never dropped silently; " +
                    "so are two fields for the same thing (given and first_name) and an object with no name in it. " +
                    "Prefer a JSON object argument, not a quoted JSON string; stringified JSON objects are also accepted for compatibility.",
                object_fields = new
                {
                    given       = "Given/first name(s) (aliases: first, first_name)",
                    surname     = "Primary surname value (aliases: last, family_name)",
                    prefix      = "Particle before surname: von, de, van, del… (alias: surname_prefix). Needs surname or name",
                    connector   = "Connector between compound surnames: - or y (alias: surname_connector). Needs surname or name",
                    origin_type = "Gramps OriginType of primary surname (alias: surname_origin). " +
                                  "Values: Inherited, Given, Taken, Patronymic, Matronymic, Feudal, " +
                                  "Pseudonym, Patrilineal, Matrilineal, Occupation, Location, Unknown. Needs surname or name",
                    patronymic  = "Shortcut: creates a separate surname entry with OriginType=Patronymic, " +
                                  "primary only when the name has no other surname; also appended after surname_list",
                    matronymic  = "Shortcut: creates a separate surname entry with OriginType=Matronymic, " +
                                  "primary only when the name has no other surname; also appended after surname_list",
                    title       = "Name title: Dr., Prof., Sir, Count…",
                    suffix      = "Name suffix: Jr., Sr., III, PhD…",
                    call        = "Preferred call name (different from nick)",
                    nick        = "Nickname (alias: nickname)",
                    famnick     = "Family nickname (alias: family_nick)",
                    type        = "Name type: Birth Name, Married Name, Also Known As, Patronymic… " +
                                  "See gramps://types for full list",
                    name        = "Shortcut: the whole name as one string, parsed as 'given surname' or 'NameType:: given|surname' " +
                                  "(aliases: text, full, full_name). Cannot be combined with given, surname or surname_list; " +
                                  "patronymic, title and the other fields still apply, and a type field wins over the NameType prefix.",
                    surname_list = "Native list of surname entries {surname, prefix, connector, origintype (or origin_type), primary} " +
                                   "for several surnames. An entry without primary is the primary surname only when it comes first " +
                                   "and no entry says primary: true. Cannot be combined with surname, prefix, connector or origin_type."
                },
                examples = new[]
                {
                    "John|Doe",
                    "Birth Name:: Anna|Kovacs",
                    "{\"given\":\"Ludwig\",\"surname\":\"Beethoven\",\"prefix\":\"van\",\"type\":\"Birth Name\"}",
                    "{\"given\":\"Ivan\",\"surname\":\"Petrov\",\"patronymic\":\"Petrovich\",\"type\":\"Birth Name\"}",
                    "{\"title\":\"Dr.\",\"given\":\"John\",\"surname\":\"Smith\",\"suffix\":\"Jr.\",\"call\":\"Jack\"}",
                    "{\"first_name\":\"John\",\"surname_list\":[{\"surname\":\"Doe\",\"primary\":true}]}",
                    "{\"firstName\":\"Fyodor\",\"surnameList\":[{\"surname\":\"Probnyakin\"},{\"surname\":\"Ivanovich\",\"originType\":\"Patronymic\"}]}"
                },
                tools = "create_records (people[].primaryName, required), update_person (primaryName optional; the stored name's citations and notes stay unless the new name sends citation_list or note_list)"
            },
            alternate_names = new
            {
                grammar =
                    "JSON array where each item uses the same formats as primaryName (a string or an object with the same fields). " +
                    "One multiline string: separate names with newlines — do not use | between names (| separates given|surname within one name).",
                examples = new[]
                {
                    "[\"Also Known As:: Sue|Smith\", \"Nickname:: Red\"]",
                    "Married Name:: Jane|Roe\\nAlso Known As:: Jane Doe",
                    "[{\"given\":\"Johnny\",\"surname\":\"Smith\",\"type\":\"Also Known As\"}]",
                    "[{\"given\":\"Ivan\",\"patronymic\":\"Petrovich\",\"type\":\"Patronymic\"}]"
                },
                tools = "create_records (people[].alternateNames), update_person"
            }
        },
        attributes = new
        {
            grammar = "Type: Value - only the first colon separates type from value; the value may contain more colons.",
            examples = new[] { "Nickname: Joe", "Occupation: Farmer" },
            forms = new[]
            {
                "JSON array of objects {\"type\":\"T\",\"value\":\"V\",\"citation_list\":[\"handle\"],\"note_list\":[\"handle\"],\"private\":true} (only type and value are required)",
                "JSON array of strings [\"Nick: Joe\"]",
                "One JSON string: \"Line1\\nLine2\" or \"A: 1|B: 2\""
            },
            sources_and_citations = "Source and citation attributes take only type, value and private; citation_list or note_list on them is rejected.",
            links = "An eventRefs or mediaHandles/attachTo object may carry \"attributes\" of that link in these forms, such as one person's Age at a shared event: {\"ref\":\"EVENT_HANDLE\",\"role\":\"Primary\",\"attributes\":[\"Age: 65\"]}. Omitted keeps the link's stored attributes; [] removes them in replace mode; add mode adds the missing ones to a link already there.",
            tools = "create_records (people, events, families, sources, citations), update_person, update_event, update_family, update_source, update_citation, update_media"
        },
        urls = new
        {
            grammar =
                "Type: URL - first colon separates type from path. Optional description after path: em dash - or ASCII \" - \" (space hyphen space). " +
                "A bare link such as https://x.org, with no type, is a Web Home link.",
            examples = new[] { "Web Home: http://example.com", "Web Home: https://x.org - my site", "https://x.org" },
            forms = new[]
            {
                "JSON array of objects {\"type\",\"path\",\"desc\"}",
                "JSON array of strings or one multiline / |-separated string"
            },
            tools = "create_records (people, repositories), update_person, update_repository"
        },
        addresses = new
        {
            shortcut = "A single line without key: prefix sets street only (e.g. \"123 Main St\").",
            keyed = "Multiple lines per address: street:, locality:, city:, county:, state:, postal: or zip:, country:, phone: (case-insensitive keys).",
            multiple = "Separate addresses with a blank line or a line containing only ---.",
            forms = new[]
            {
                "JSON array of Gramps address objects",
                "JSON array of strings (each string is one address block)",
                "One multiline JSON string with blocks separated by blank line or ---"
            },
            tools = "create_records (people, repositories), update_person, update_repository"
        },
        person_associations = new
        {
            grammar =
                "HANDLE:: relationship - double colon after the related person's handle; relationship text is free-form (may include spaces).",
            examples = new[]
            {
                "a1b2c3d4e5f678901234567890abcd:: Godfather",
                "[{\"ref\":\"handle\",\"relationship\":\"Godfather\"}]"
            },
            forms = new[]
            {
                "JSON array of objects {\"ref\":\"handle\",\"rel\":\"relationship\",...} (rel or relationship; snake_case or camelCase list fields)",
                "JSON array of strings or one multiline / |-separated string"
            },
            tools = "create_records (people[].personAssociations), update_person only (person_ref_list)"
        },
        repository_refs = new
        {
            grammar =
                "Repository refs accept full GrampsRepositoryRef objects or simple strings: \"Ref : CallNumber : MediaType\". " +
                "CallNumber and MediaType are optional: \"Ref : CallNumber\" and \"Ref :: MediaType\" are valid.",
            examples = new[]
            {
                "REPO123",
                "REPO123 : A-1",
                "REPO123 :: Book",
                "REPO123 : A-1 : Book",
                "[{\"ref\":\"REPO123\",\"call_number\":\"A-1\",\"media_type\":\"Book\"}]",
                "[{\"ref\":\"REPO123\",\"callNumber\":\"A-1\",\"mediaType\":\"Book\"}]"
            },
            forms = new[]
            {
                "JSON array of objects {\"ref\",\"call_number\"|\"callNumber\",\"media_type\"|\"mediaType\",\"note_list\"|\"noteList\",\"private\"}",
                "JSON array of strings [\"REPO123 : A-1 : Book\"]",
                "One multiline / |-separated string with one repository ref per segment"
            },
            tools = "create_records (sources[].repositoryHandles), update_source (reporef_list)"
        }
    };

    internal static object BuildDateInputGuidePayload() => new
    {
        overview =
            "MCP tools take human-readable date strings. The server still receives Gramps Date JSON with dateval; the MCP layer parses your string.",
        preferred_iso = new[] { "yyyy-MM-dd", "yyyy-MM", "yyyy" },
        examples_iso = new[] { "1990-03-15", "1990-03", "1920" },
        tool_output =
            "Tools show dates as Gramps Web does: ISO with modifiers and quality (1856-08-01, estimated about 1930-08, " +
            "between 1850 and 1860, 1856-07-20 (Julian)). Pass them back as is, calendar included. Dual years (1735/6) " +
            "and B.C.E. dates can't be entered.",
        calendars = new
        {
            usage =
                "Add the calendar in parentheses once, at the end of the whole date: 1856-07-20 (Julian), " +
                "between 1850 and 1860 (Julian), about 1700-03 (Swedish). Without it the date is Gregorian. The day, " +
                "month, and year are stored as written; Gramps converts them only to sort and compare dates.",
            names = GrampsCalendars.Names,
            old_style =
                "Enter a date from a record kept in the Julian calendar (Old Style), such as a Russian Orthodox church " +
                "book before 1918, as written with (Julian) instead of converting it to the Gregorian calendar.",
            new_year =
                "For a year that started on 1 March, 25 March, or 1 September, add Mar1, Mar25, or Sep1 after the " +
                "calendar, or alone for a Gregorian date: 1735-03-10 (Julian, Mar25), 1735-03-10 (Mar25). The year is " +
                "stored as written; Gramps sorts dates from the new year day on with the previous year. Only " +
                "Gregorian, Julian, and Swedish dates take a new year, and a range or span with one must start before " +
                "the new year day.",
            months = new
            {
                note =
                    "Hebrew, French Republican, Persian, and Islamic dates take numeric months only: 5600-01-15 (Hebrew). " +
                    "Gregorian, Julian, and Swedish dates also take English month names: 20 Jul 1856 (Julian).",
                hebrew =
                    "1 Tishri, 2 Heshvan, 3 Kislev, 4 Tevet, 5 Shevat, 6 AdarI (Adar in a common year), " +
                    "7 AdarII (leap years only), 8 Nisan, 9 Iyyar, 10 Sivan, 11 Tammuz, 12 Av, 13 Elul",
                french_republican =
                    "1 Vendémiaire, 2 Brumaire, 3 Frimaire, 4 Nivôse, 5 Pluviôse, 6 Ventôse, 7 Germinal, 8 Floréal, " +
                    "9 Prairial, 10 Messidor, 11 Thermidor, 12 Fructidor, 13 Extra (complementary days)",
                persian =
                    "1 Farvardin, 2 Ordibehesht, 3 Khordad, 4 Tir, 5 Mordad, 6 Shahrivar, 7 Mehr, 8 Aban, 9 Azar, " +
                    "10 Dey, 11 Bahman, 12 Esfand",
                islamic =
                    "1 Muharram, 2 Safar, 3 Rabi`al-Awwal, 4 Rabi`ath-Thani, 5 Jumada l-Ula, 6 Jumada t-Tania, 7 Rajab, " +
                    "8 Sha`ban, 9 Ramadan, 10 Shawwal, 11 Dhu l-Qa`da, 12 Dhu l-Hijja"
            },
            years =
                "French Republican years are years of the Republic and may be short: 12-03-15 (French Republican) is " +
                "15 Frimaire an XII. Other calendars need the full year in day-first or month-first dates.",
            examples = new[]
            {
                "1856-07-20 (Julian)", "1735-03-10 (Julian, Mar25)", "5600-01-15 (Hebrew)",
                "12-03-15 (French Republican)", "1300-01-15 (Persian)", "1250-09-01 (Islamic)", "1712-02-30 (Swedish)"
            },
            validation =
                "A date that doesn't exist in its calendar fails validation: 1900-02-29 in the Gregorian calendar " +
                "(1900-02-29 (Julian) exists), AdarII in a common Hebrew year, Esfand 30 outside a Persian leap year."
        },
        english_months = new
        {
            forms = new[] { "1 Jul 1919", "5 July 1944", "1 July, 1919", "Jul 1919", "October 1929" },
            note =
                "Day-month-year with English abbreviated or full month names. US month-first forms like July 1, 1919 are rejected."
        },
        date_component_order = new
        {
            Iso =
                "Default parser behavior in MCP write tools. Use hyphenated ISO for full dates. Slash or dot triplets (e.g. 15/03/1990 or 15.03.1990) are not accepted and produce validation errors.",
            DayMonthYear = "dd/MM/yyyy, dd-MM-yyyy, dd.MM.yyyy - day first.",
            MonthDayYear = "MM/dd/yyyy, MM-dd-yyyy, MM.dd.yyyy - US style."
        },
        modifiers = new
        {
            prefixes = new[] { "before ", "after ", "about ", "circa " },
            example = "before 1 Apr 1920",
            qualities = new[] { "estimated ", "calculated " },
            quality_example = "estimated about 1930-08",
            abbreviations =
                "Gramps and GEDCOM abbreviations work in any case: bef., aft., abt., c., ca., around, est., calc., " +
                "cal., and bet. 1850 and 1860.",
            single_date =
                "Before, after, and about take a single date, not a range, span, or open-ended date. For an " +
                "uncertain range write estimated between 1850 and 1860."
        },
        year_ranges = new
        {
            dash_default =
                "Ambiguous dashes are spans (from…to) for places; events/citations/media treat dashes as ranges (between…and)",
            dash_between_years = "1800-1850 (both parts 3-4 digit years)",
            iso_day_range = "1914-08-31-1924-01-26 (yyyy-MM-dd-yyyy-MM-dd)",
            iso_month_range = "1914-08-1924-01 (yyyy-MM-yyyy-MM)",
            mixed_precision = "1703-1914-08-31 (year to full ISO, or reverse)",
            english_dash = "1 Oct 1929-5 Jul 1944 (English month sides)",
            between =
                "between 1800 and 1850 (always range; sides may be ISO or English months)",
            span = "from 1 Oct 1929 to 27 Sep 1937 (always span; sides may be ISO or English months)",
            open_ended_year =
                "1991- / from 1991 (From for places; After for events/citations/media dashes); -1722 / to 1722 (To vs Before)",
            open_ended_iso = "1924-01-26- or from 1924-01-26; -1914-08-31 or to 1914-08-31",
            open_ended_english = "5 Jul 1944- or from 5 Jul 1944; -1 Apr 1920 or to 1 Apr 1920",
            explicit_from_to = "from DATE and to DATE always map to Gramps From/To modifiers",
            order =
                "Put the earlier date first: between 1860 and 1850 fails validation. Ends are compared to the " +
                "precision both have, so between 1850-05 and 1850 is accepted."
        },
        tools = new
        {
            events = "create_records events[] / update_event - date (dashes → range/After)",
            citations = "create_records citations[] / update_citation - date (dashes → range/After)",
            media = "update_media - date (dashes → range/After)",
            places =
                "create_records places[] / update_place - nameDate / enclosedBy / alternateNames dates (dashes → span/From; parameter is enclosedBy, not enclosedByHandles)",
            persons =
                "create_records people[] / update_person - gender: Female, Male, or Unknown"
        },
        validation =
            "Unrecognized date strings fail validation (no text-only dates from agent input). Fix the format and retry; see examples above."
    };

    internal static object BuildNameSchemaPayload() => new
    {
        name_object = new
        {
            type = "Object",
            description =
                "Represents a person's name in Gramps Web. On Person objects use primary_name plus optional alternate_names array. " +
                "Use this object form, AI-friendly object fields, or surname_list when you need structured name parts; plain full-name strings only split into given + surname.",
            fields = new
            {
                type = new
                {
                    type = "string",
                    description = "Name type from name_types (see gramps://types). Examples: 'Birth Name', 'Married Name', 'Also Known As', 'Patronymic'",
                    examples = new[] { "Birth Name", "Married Name", "Also Known As" }
                },
                first_name = new
                {
                    type = "string",
                    description = "Given names (all of them together). Example: 'Edwin Jose'",
                    examples = new[] { "Edwin Jose", "John", "Mary Anne" }
                },
                call = new
                {
                    type = "string",
                    description = "The name by which the person is commonly called. Example: 'Jose' when first_name is 'Edwin Jose'",
                    examples = new[] { "Jose", "Bob", "Betty" }
                },
                nick = new
                {
                    type = "string",
                    description = "Nickname or short form. Example: 'Ed' for Edwin",
                    examples = new[] { "Ed", "Liz", "Rob" }
                },
                famnick = new
                {
                    type = "string",
                    description = "Family nickname. Example: 'Underhills'",
                    examples = new[] { "Underhills", "The Smiths" }
                },
                title = new
                {
                    type = "string",
                    description = "Title prefix. Example: 'Dr.', 'Rev.', 'Sir', 'Count'",
                    examples = new[] { "Dr.", "Rev.", "Sir", "Count" }
                },
                suffix = new
                {
                    type = "string",
                    description = "Suffix after name. Example: 'Jr.', 'III', 'Sr.', 'Ph.D.'",
                    examples = new[] { "Jr.", "III", "Sr.", "Ph.D." }
                },
                surname_list = new
                {
                    type = "Array of Surname",
                    description = "One or more surnames. Most people have one primary surname, but Gramps allows multiples.",
                    constraint = "Must have at least one surname",
                    example_structure = "See surname_object schema below"
                }
            }
        },
        surname_object = new
        {
            type = "Object",
            description = "Represents a single surname within a Name object.",
            fields = new
            {
                surname = new
                {
                    type = "string",
                    description = "The surname itself. Examples: 'Smith', 'van der Berg', 'O'Brien'",
                    examples = new[] { "Smith", "van der Berg", "O'Brien" }
                },
                prefix = new
                {
                    type = "string",
                    description = "Prefix not used for sorting. Examples: 'von', 'de', 'van', 'von der'",
                    examples = new[] { "von", "de", "van", "von der" }
                },
                connector = new
                {
                    type = "string",
                    description = "Connector between surnames. Examples: 'and', 'y', '-'",
                    examples = new[] { "and", "y", "-" }
                },
                origintype = new
                {
                    type = "string",
                    description = "Origin of surname. Standard Gramps values: " +
                                  "Inherited, Given, Taken, Patronymic, Matronymic, Feudal, " +
                                  "Pseudonym, Patrilineal, Matrilineal, Occupation, Location, Unknown",
                    examples = new[] { "Inherited", "Patronymic", "Matronymic", "Patrilineal", "Matrilineal", "Taken", "Occupation" }
                },
                primary = new
                {
                    type = "boolean",
                    description = "Is this the primary surname for sorting/display? Usually true for the first surname. " +
                                  "When sent through a name argument, an entry without primary is primary only if it comes first " +
                                  "and no entry says primary: true.",
                    examples = new[] { "true", "false" }
                }
            }
        },
        parsing_example = new
        {
            full_name_text = "Dr. Edwin Jose von der Smith and Weston Wilson Sr. (Jose) - Underhills",
            parsed = new
            {
                title = "Dr.",
                first_name = "Edwin Jose",
                call = "Jose",
                nick = "",
                famnick = "Underhills",
                suffix = "Sr.",
                surname_list = new object[]
                {
                    new
                    {
                        surname = "Smith and Weston",
                        prefix = "von der",
                        connector = "and",
                        origintype = "Inherited",
                        primary = true
                    },
                    new
                    {
                        surname = "Wilson",
                        prefix = "",
                        connector = "",
                        origintype = "Patronymic",
                        primary = false
                    }
                }
            }
        }
    };
}

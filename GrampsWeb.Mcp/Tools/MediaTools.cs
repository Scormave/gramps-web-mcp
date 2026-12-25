using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Dates;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Models;
using GrampsWeb.Mcp.Requests;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Resources;
using GrampsWeb.Mcp.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace GrampsWeb.Mcp.Tools;

/// <summary>
/// MCP tools for Media objects—images, audio, and other digital files: reading them, uploading photos and
/// scans from the server's upload folders, and changing their records.
/// </summary>
[McpServerToolType]
public static class MediaTools
{
    [Description(
        "Read-only: media object metadata (path, MIME, checksum, description). " +
        "For Open WebUI vision access, use get_media_image with mode thumbnail or file. " +
        "Full MCP clients may also read resources gramps://media/{handle}/thumbnail/{size} or gramps://media/{handle}/file.")]
    internal static async Task<string> ReadMediaAsync(
        [Description("Media handle. " + ToolDescriptionFragments.HandleDiscovery)]
        string handle,
        GrampsApiClient client)
    {
        try
        {
            var resolvedHandle = await HandleResolver.ResolveToHandleAsync(handle, client, "media");
            var media = await client.GetOrNullIfNotFoundAsync<GrampsMedia>(
                $"/api/media/{Uri.EscapeDataString(resolvedHandle)}");
            if (media == null)
                return NotFoundHelper.NotFoundMessage("Media", handle);
            var backlinks = await BacklinkCollector.CollectAsync(client, "media", resolvedHandle);
            return await MediaFormatter.FormatMediaFull(media, client, backlinks);
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerTool(Title = "Get Media Image", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description(
        "Download a media file's bytes so you can see it. Default mode thumbnail renders a JPEG preview (PNG when transparent) from an image original " +
        "as MCP image content, 1568 pixels on the long edge unless size is given; EXIF and other metadata are stripped. " +
        "Prefer it for reading photos and document scans; region shows one part of an image, as a media link with that region does. " +
        "Use mode file only when the original is needed: returns image, audio, " +
        "or embedded blob resource content according to MIME type. " +
        "Requires GRAMPS_MEDIA_RESOURCES_ENABLED=true and respects size and private-record safeguards. " +
        "For the media record itself (path, description, links) use get_records; to change it use update_media.")]
    public static async Task<CallToolResult> GetMediaImage(
        [Description("The media object to show. " + ToolDescriptionFragments.HandleDiscovery)]
        string identifier,
        [Description("Download mode: thumbnail | file. Default thumbnail. Use file only when a preview is insufficient.")]
        string mode = "thumbnail",
        [Description("Thumbnail long edge in pixels, 1 to 4096; default 1568, which keeps handwriting and small print legible. " +
                     "Use 512 or less for a quick look at photos. Images are never upscaled. Only valid for mode thumbnail; omit for mode file.")]
        int? size = null,
        GrampsApiClient client = null!,
        GrampsConfig config = null!,
        [Description("Show only this part of the image, at up to size pixels on its long edge: [left, top, right, bottom] in percent of the image " +
                     "width and height, 0 to 100, from the top-left corner, as stored on a media link. Use it to check a region before saving it " +
                     "in mediaHandles or attachTo, or to read one record on a page scan. Only valid for mode thumbnail.")]
        double[]? region = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            GrampsResources.EnsureMediaResourcesEnabled(config);
            GrampsResources.EnsureMediaHandle(identifier);
            var normalizedMode = mode?.Trim().ToLowerInvariant();
            if (normalizedMode is not ("thumbnail" or "file"))
                throw McpToolErrors.ValidationError("Invalid mode. Must be thumbnail or file.");
            if (normalizedMode == "file" && size.HasValue)
                throw McpToolErrors.ValidationError("size is only supported for mode thumbnail; omit it for mode file.");
            if (normalizedMode == "thumbnail" && size.HasValue)
                MediaPreviewRenderer.EnsureValidSize(size.Value);
            if (normalizedMode == "file" && region != null)
                throw McpToolErrors.ValidationError("region is only supported for mode thumbnail; omit it for mode file.");
            MediaRegion? crop = null;
            if (region != null)
            {
                if (!MediaRegion.TryCreate(region, out crop, out var regionError))
                    throw McpToolErrors.ValidationError($"region: {regionError} {MediaRegion.DescriptionHint}");
                if (crop.IsWholeImage)
                    crop = null;
            }

            var media = await GrampsResources.ReadMediaAsync(identifier, client, config, cancellationToken,
                thumbnailSize: normalizedMode == "file" ? null : size ?? MediaPreviewRenderer.DefaultSize,
                region: crop, resolveGrampsId: true);
            return GrampsResources.ToMediaFileCallToolResult(media);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    private const string AttachToDescription =
        "Records to show the media on, each getting a link after its existing media: Gramps IDs (I0001, F0001, E0001, P0001, S0001, C0001) " +
        "or handles of people, families, events, places, sources or citations. JSON array, one value, or a comma-separated string. " +
        "To show only part of the image, such as one record on a page scan, give an object {\"ref\":\"I0001\",\"region\":[left, top, right, bottom]} " +
        "in place of the ID. " + MediaRegion.DescriptionHint + " A record already showing the media keeps its link and takes the region; " +
        "list a record twice to show two regions. Check a region with get_media_image first. " +
        "The object may also carry \"attributes\" of the link (not of the media), such as [\"Page: 12\"], and the link's own " +
        "\"citation_list\" and \"note_list\" (citation and note handles or Gramps IDs, such as the citation of the record " +
        "the region shows); a link already there gains the ones it lacks.";

    private const string AttachedFileDescription =
        "A file the user attached in the chat, as clients that support file arguments (openai/fileParams, such as ChatGPT) pass it: " +
        "{\"download_url\": …, \"file_id\": …, \"mime_type\": …, \"file_name\": …}. The server downloads it over HTTPS " +
        "from the hosts GRAMPS_MEDIA_UPLOAD_HOSTS allows and judges its type by content; the default description is file_name without its extension.";

    private const string CreateRetry =
        "Repeat upload_media with the same arguments to find the record by checksum and add the missing links.";

    /// <summary>The records Gramps lets show media, by Gramps ID prefix.</summary>
    private static readonly MediaOwnerType[] OwnerTypes =
    [
        new('I', "person", "people"),
        new('F', "family", "families"),
        new('E', "event", "events"),
        new('P', "place", "places"),
        new('S', "source", "sources"),
        new('C', "citation", "citations"),
    ];

    [McpServerTool(Title = "Upload Media", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [McpMeta(FileReference.FileParamsMeta, "", JsonValue = FileReference.FileParamsJson)]
    [Description(
        "Upload a photo, document scan or PDF as a new media record, from the server's upload folder (filePath) or, " +
        "where the server allows it, attached in the chat (file), and show it on " +
        "people, families, events, places, sources or citations with attachTo, whole or as a region such as one record on a page scan. " +
        "Only files inside GRAMPS_MEDIA_UPLOAD_DIRS can be uploaded by path, and a relative filePath is looked up in each of them in turn; " +
        "the type (" + MediaUploadFile.SupportedTypes + ") is judged by content. " +
        "citationHandles cite where the file itself came from, while attachTo shows it on the records it documents, " +
        "such as a citation with the region of its entry. " +
        "With isPrivate=true the record is private before the file is sent, and a public record with the same MD5 checksum causes a conflict. " +
        "If the tree already stores an identical file with compatible privacy, that record is returned with action existing, " +
        "its fields stay as they are and only attachTo is applied, so repeating a call is safe. " +
        "Returns the handle and Gramps ID; an unreadable date or unknown attachTo record is rejected before anything is uploaded. " +
        "It is the only tool that uploads a file: create_records takes no media, and a transcription of a document " +
        "belongs in a note (create_records), not here. Change the record later, or swap its file, with update_media; " +
        "check what a region shows with get_media_image. " +
        ToolDescriptionFragments.WriteAccess + " " + ToolDescriptionFragments.InputGuide)]
    public static async Task<string> UploadMedia(
        [Description("A file in the server's upload folder: an absolute path inside an upload folder, ~/…, or a name relative to the folder, " +
                     "e.g. scan.jpg. Give filePath or file.")]
        string? filePath = null,
        [Description(AttachedFileDescription + " Give file or filePath.")]
        FileReference? file = null,
        [Description("Description (caption). Default: the file name without its extension.")]
        string? description = null,
        [Description("Date of the photo or document. " + ToolDescriptionFragments.DateText)]
        string? date = null,
        [Description(AttachToDescription)]
        FlexibleMediaLinkList? attachTo = null,
        [Description("Citations for the media itself. " + FlexibleHandleList.DescriptionHint)]
        FlexibleHandleList? citationHandles = null,
        [Description("Notes. " + FlexibleHandleList.DescriptionHint)]
        FlexibleHandleList? noteHandles = null,
        [Description("Tags. " + FlexibleHandleList.TagHint)]
        FlexibleHandleList? tagHandles = null,
        [Description("Attributes. " + FlexibleAttributeList.DescriptionHint)]
        FlexibleAttributeList? attributes = null,
        [Description("Mark the media private (default false).")]
        bool isPrivate = false,
        GrampsApiClient client = null!,
        GrampsConfig config = null!,
        MediaDownloader downloader = null!)
    {
        try
        {
            var upload = (await ReadFileAsync(filePath, file, config, downloader, required: true))!;
            var mediaDate = AgentDateParser.ToDateRequestOrNull(date, DateComponentOrder.Iso, DateIntervalPreference.Range);
            await KnownTypes.CheckAttributesAsync(attributes, client);
            await KnownTypes.CheckMediaLinksAsync(attachTo, client, argument: "attachTo");
            await new LinkIds()
                .Handles("citationHandles", citationHandles, "citations")
                .Handles("noteHandles", noteHandles, "notes")
                .Handles("tagHandles", tagHandles, "tags")
                .Attributes("attributes", attributes)
                .MediaLinks("attachTo", attachTo, refs: false)
                .ResolveAsync(client, "Nothing was uploaded.");
            using var updateLease = await client.BeginUpdateAsync();
            var owners = await ResolveOwnersAsync(attachTo, client, "Nothing was uploaded.");

            var existing = await FindByChecksumAsync(upload.Checksum, client, requirePrivate: isPrivate);
            if (existing?.Handle is { Length: > 0 } existingHandle)
            {
                var restored = existing.Private && await StorePrivateFileAsync(existingHandle, upload, client, existingRecord: true);
                var linked = await AttachAsync(owners, existingHandle, existing.GrampsId, client, CreateRetry);
                return ResponseEnvelope.FoundExisting("Media", existingHandle, existing.GrampsId, existing.Description,
                    (restored ? "The missing file was uploaded to the existing private record. " :
                        $"{Path.GetFileName(upload.Path)} is already stored as this media record (same MD5 checksum), so nothing was uploaded. ") +
                    "Its description, date, notes, tags, citations, attributes and privacy were left as they are; change them with update_media." +
                    (owners.Count > 0 ? " attachTo was applied." : ""),
                    [new("mime", ResponseEnvelope.HeaderValue(existing.Mime)), new("attached_to", ResponseEnvelope.HeaderValue(linked))]);
            }

            var createdTag = await CreatedTag.GetAsync(client);
            tagHandles = createdTag?.AddTo(tagHandles) ?? tagHandles;
            var mediaDescription = string.IsNullOrWhiteSpace(description) ? upload.DefaultDescription : description;
            string? handle, grampsId;
            if (isPrivate)
            {
                handle = Guid.NewGuid().ToString("N");
                var record = new
                {
                    _class = "Media", handle, @private = true, checksum = upload.Checksum,
                    path = PrivateFilePath(handle, upload), mime = upload.MimeType,
                    desc = mediaDescription, date = mediaDate, citation_list = citationHandles?.Handles,
                    note_list = noteHandles?.Handles, tag_list = tagHandles?.Handles,
                    attribute_list = attributes is null ? null : GrampsAttributeJson.ToNode(attributes.Items)
                };
                (_, grampsId) = await client.PostMutationAsync("/api/objects/", new[] { record }, "Media");
                await StorePrivateFileAsync(handle, upload, client, existingRecord: false);
            }
            else
            {
                (handle, grampsId) = await UploadAsync(() => client.PostMediaFileAsync(upload.Bytes, upload.MimeType), upload);
                if (string.IsNullOrWhiteSpace(handle))
                    throw new McpException(
                        $"{Path.GetFileName(upload.Path)} was uploaded, but Gramps Web returned no handle for the new media record. " +
                        "Run upload_media again with the same file: it finds the stored record by checksum instead of uploading it twice.");

                var mediaPath = $"/api/media/{Uri.EscapeDataString(handle)}";
                try
                {
                    var media = await GrampsObjectPatch.LoadAsync(client, mediaPath)
                        ?? throw new InvalidOperationException("Gramps Web did not find the record it had just created.");
                    media.Set("desc", mediaDescription);
                    media.Set("date", mediaDate);
                    media.ReplaceAttributes(attributes);
                    media.ApplyHandles("citation_list", citationHandles, "replace");
                    media.ApplyHandles("note_list", noteHandles, "replace");
                    media.ApplyHandles("tag_list", tagHandles, "replace");
                    await media.SaveAsync(client);
                    grampsId = media.GrampsId ?? grampsId;
                }
                catch (Exception ex) when (ex is not McpException)
                {
                    throw new McpException(
                        $"{Path.GetFileName(upload.Path)} was uploaded as media {grampsId ?? handle}, but saving its description and links failed: {ex.Message} " +
                        $"Do not upload it again: set them with update_media(identifier: \"{handle}\").", ex);
                }
            }

            var attached = await AttachAsync(owners, handle, grampsId, client, CreateRetry);
            List<KeyValuePair<string, string>> stored =
                [new("mime", ResponseEnvelope.HeaderValue(upload.MimeType)), new("attached_to", ResponseEnvelope.HeaderValue(attached))];
            if (createdTag is not null)
                stored.Add(createdTag.HeaderLine);
            var reply = ResponseEnvelope.CreateSuccess("Media", handle, grampsId, mediaDescription,
                owners.Count == 0 ? ResponseEnvelope.MediaCreateNextSteps(handle) : null, stored);
            return createdTag is null
                ? reply
                : reply.TrimEnd() + Environment.NewLine + Environment.NewLine + createdTag.Describe("It carries") + Environment.NewLine;
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    [McpServerTool(Title = "Update Media", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [McpMeta(FileReference.FileParamsMeta, "", JsonValue = FileReference.FileParamsJson)]
    [Description(
        "Change an existing media record's description, date, attributes or links to notes, tags and citations, " +
        "or replace its file with filePath from the server's upload folder (GRAMPS_MEDIA_UPLOAD_DIRS) " +
        "or, where the server allows it, with file attached in the chat. " +
        "With isPrivate=true, the record becomes private before the replacement file is sent. " +
        "attachTo shows the media on people, families, events, places, sources or citations, whole or as a region; " +
        "to take it off a record, use that record's update tool with mediaHandles and linkMode remove. " +
        "For a new media record use upload_media; to remove one, delete_records. " +
        ToolDescriptionFragments.UpdateSemantics + " " +
        ToolDescriptionFragments.UpdateReply + "a missing media object returns a not-found message, and an unreadable date or file is rejected before anything is saved. " +
        ToolDescriptionFragments.WriteAccess + " " + ToolDescriptionFragments.InputGuide)]
    public static async Task<string> UpdateMedia(
        [Description("The media object to change. " + ToolDescriptionFragments.HandleDiscovery)]
        string identifier,
        [Description("New description (caption). " + ToolDescriptionFragments.OmitToKeepScalar)]
        string? description = null,
        [Description("New date. Omit to keep the current date; pass an empty string to remove it. " + ToolDescriptionFragments.DateText)]
        string? date = null,
        [Description("Notes. " + ToolDescriptionFragments.LinkListOnUpdate + " " + FlexibleHandleList.DescriptionHint)]
        FlexibleHandleList? noteHandles = null,
        [Description("Tags. " + ToolDescriptionFragments.LinkListOnUpdate + " " + FlexibleHandleList.TagHint)]
        FlexibleHandleList? tagHandles = null,
        [Description("Citations. " + ToolDescriptionFragments.LinkListOnUpdate + " " + FlexibleHandleList.DescriptionHint)]
        FlexibleHandleList? citationHandles = null,
        [Description("Attributes. " + ToolDescriptionFragments.ReplacedListOnUpdate + " " + FlexibleAttributeList.DescriptionHint)]
        FlexibleAttributeList? attributes = null,
        [Description("true makes the record private, false public. " + ToolDescriptionFragments.OmitToKeepScalar)]
        bool? isPrivate = null,
        GrampsApiClient client = null!,
        [Description(LinkUpdates.Description)]
        string linkMode = "add",
        [Description("Replace the stored file with this one: an absolute path inside an upload folder, ~/…, or a name relative to the folder. " +
                     "Accepts " + MediaUploadFile.SupportedTypes + ", judged by content; a file another media record already holds is rejected. " +
                     "Give filePath or file; omit both to keep the file.")]
        string? filePath = null,
        GrampsConfig config = null!,
        [Description(AttachToDescription + " Not affected by linkMode.")]
        FlexibleMediaLinkList? attachTo = null,
        [Description("Replace the stored file with one attached in the chat. " + AttachedFileDescription +
                     " The same checks apply as for filePath. Give file or filePath; omit both to keep the file.")]
        FileReference? file = null,
        MediaDownloader downloader = null!)
    {
        try
        {
            LinkUpdates.Validate(linkMode);
            var upload = await ReadFileAsync(filePath, file, config, downloader, required: false);
            var mediaDate = date is null ? null : AgentDateParser.ToDateRequestOrNull(date, DateComponentOrder.Iso, DateIntervalPreference.Range);
            await KnownTypes.CheckAttributesAsync(attributes, client);
            await KnownTypes.CheckMediaLinksAsync(attachTo, client, argument: "attachTo");
            await new LinkIds()
                .Handles("citationHandles", citationHandles, "citations")
                .Handles("noteHandles", noteHandles, "notes")
                .Handles("tagHandles", tagHandles, "tags")
                .Attributes("attributes", attributes)
                .MediaLinks("attachTo", attachTo, refs: false)
                .ResolveAsync(client, "Nothing was changed.");
            using var updateLease = await client.BeginUpdateAsync();
            var resolvedHandle = await HandleResolver.ResolveToHandleAsync(identifier, client, "media");
            var mediaPath = $"/api/media/{Uri.EscapeDataString(resolvedHandle)}";
            var owners = await ResolveOwnersAsync(attachTo, client, "Nothing was changed.");
            var editFields = description != null || date != null || noteHandles != null || tagHandles != null
                || citationHandles != null || attributes != null;

            List<KeyValuePair<string, string>> stored = [];
            List<RecordChange?> saves = [];
            var fileReplaced = false;
            GrampsMedia? current = null;
            if (upload is not null || (!editFields && isPrivate == null))
            {
                current = await client.GetOrNullIfNotFoundAsync<GrampsMedia>(mediaPath);
                if (current == null)
                    return NotFoundHelper.NotFoundMessage("Media", identifier);
            }

            if (upload is not null && current is not null)
            {
                var identical = string.Equals(current.Checksum, upload.Checksum, StringComparison.OrdinalIgnoreCase);
                var privateFile = isPrivate ?? current.Private;
                if (!identical || privateFile)
                {
                    var holder = await FindByChecksumAsync(upload.Checksum, client, privateFile, resolvedHandle);
                    if (!identical && holder is not null && holder.Handle != current.Handle)
                        throw McpToolErrors.ValidationError(
                            $"{Path.GetFileName(upload.Path)} is already stored as media {holder.GrampsId ?? holder.Handle}; " +
                            "link that record instead of storing the file twice. Nothing was changed.");
                }
                if (!identical)
                {
                    if (privateFile)
                    {
                        if (!current.Private)
                        {
                            var media = await GrampsObjectPatch.LoadAsync(client, mediaPath);
                            if (media is null)
                                return NotFoundHelper.NotFoundMessage("Media", identifier);
                            media.Set("private", true);
                            saves.Add(await media.SaveAsync(client));
                        }
                        await ConfirmPrivateMediaAsync(resolvedHandle, current.Checksum, client);
                        // Privacy is already saved. A failed file transfer leaves the old file private.
                        isPrivate = null;
                    }
                    fileReplaced = await UploadAsync(() => client.PutMediaFileAsync(resolvedHandle, upload.Bytes, upload.MimeType,
                        expectedChecksum: current.Checksum), upload);
                }
                stored.Add(new("file", fileReplaced ? "replaced" : "unchanged (identical)"));
                stored.Add(new("mime", ResponseEnvelope.HeaderValue(upload.MimeType)));
            }

            var (savedHandle, savedId) = (current?.Handle ?? resolvedHandle, current?.GrampsId);
            if (editFields || isPrivate != null)
            {
                // Loaded after the file is replaced, so the save keeps the new checksum, path and MIME type.
                var media = await GrampsObjectPatch.LoadAsync(client, mediaPath);
                if (media == null)
                    return NotFoundHelper.NotFoundMessage("Media", identifier);

                media.Set("desc", description);
                if (date != null)
                    media.SetOrRemove("date", mediaDate);
                media.ReplaceAttributes(attributes);
                media.ApplyHandles("citation_list", citationHandles, linkMode);
                media.ApplyHandles("note_list", noteHandles, linkMode);
                media.ApplyHandles("tag_list", tagHandles, linkMode);
                media.Set("private", isPrivate);

                saves.Add(await media.SaveAsync(client));
                (savedHandle, savedId) = (media.Handle ?? savedHandle, media.GrampsId ?? savedId);
            }

            if (owners.Count > 0)
            {
                var attached = await AttachAsync(owners, savedHandle, savedId, client,
                    $"Run update_media(identifier: \"{savedHandle}\") again with the same attachTo: it adds only the missing links.");
                stored.Add(new("attached_to", ResponseEnvelope.HeaderValue(attached)));
            }

            return await UpdateReply.FormatAsync(client, "Media", savedHandle, savedId, saves, stored,
                otherChanges: fileReplaced || owners.Count > 0);
        }
        catch (Exception ex)
        {
            throw McpToolErrors.ToMcpException(ex);
        }
    }

    /// <summary>
    /// The file to upload: <paramref name="filePath"/> from an upload folder or <paramref name="file"/> attached in
    /// the chat, never both. Null when neither is given and the file is not <paramref name="required"/>.
    /// </summary>
    private static async Task<MediaUploadFile?> ReadFileAsync(
        string? filePath, FileReference? file, GrampsConfig config, MediaDownloader downloader, bool required)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            filePath = null;
        if (filePath is not null && file is not null)
            throw McpToolErrors.ValidationError(
                "Give filePath or file, not both: filePath is a file in the server's upload folder, file one attached in the chat.");
        if (file is not null)
            return await downloader.ReadAsync(file, config);
        if (filePath is null && !required)
            return null;
        if (filePath is null && config.MediaUploadFromLinksEnabled)
            throw McpToolErrors.ValidationError(config.MediaUploadFromFoldersEnabled
                ? "Give the file to upload: filePath for a file in the server's upload folder, or file for one attached in the chat."
                : "Give the file to upload in file: the file object the chat client passes for a file attached in the chat.");
        return await MediaUploadFile.ReadAsync(filePath ?? "", config);
    }

    /// <summary>A stored media record whose file has this MD5 checksum, or null.</summary>
    private static async Task<GrampsMedia?> FindByChecksumAsync(string checksum, GrampsApiClient client,
        bool requirePrivate = false, string? targetHandle = null)
    {
        var rules = FilterRules.WithMatchesQuery(null, "media", $"checksum == '{checksum}'");
        // Omitting page returns every match, including public aliases that sort after a private record.
        var paging = requirePrivate ? "" : "&page=1&pagesize=1";
        var found = await client.GetPagedListAsync<GrampsMedia>($"/api/media/?rules={Uri.EscapeDataString(rules.Json)}{paging}");
        if (requirePrivate && found.Objects?.FirstOrDefault(m => !m.Private && (targetHandle is null || m.Handle != targetHandle)) is { } duplicate)
            throw McpToolErrors.ValidationError(
                $"Privacy conflict: public media {duplicate.GrampsId ?? duplicate.Handle} already has this checksum. Nothing was changed.");
        return found.Objects?.FirstOrDefault();
    }

    private static string PrivateFilePath(string handle, MediaUploadFile upload) =>
        handle + "." + upload.MimeType.Split('/')[1];

    private static async Task<GrampsMedia> ConfirmPrivateMediaAsync(string handle, string? expectedChecksum, GrampsApiClient client)
    {
        var record = await client.GetAsync<GrampsMedia>($"/api/media/{Uri.EscapeDataString(handle)}");
        if (!record.Private || record.Handle != handle || !string.Equals(record.Checksum, expectedChecksum, StringComparison.OrdinalIgnoreCase))
            throw McpToolErrors.ValidationError(
                $"Gramps Web did not confirm a private media record with the expected checksum at {handle}. No file was sent.");
        return record;
    }

    private static async Task<bool> StorePrivateFileAsync(string handle, MediaUploadFile upload, GrampsApiClient client, bool existingRecord)
    {
        var record = await ConfirmPrivateMediaAsync(handle, upload.Checksum, client);
        if (existingRecord && await client.MediaFileExistsAsync(handle))
            return false;
        // An imported missing file may share its path with another record. Only resume uploads we prepared.
        if (record.Path != PrivateFilePath(handle, upload))
            throw McpToolErrors.ValidationError($"Private media {record.GrampsId ?? handle} has an unexpected file path. No file was sent.");
        try
        {
            return await client.PutMediaFileAsync(handle, upload.Bytes, upload.MimeType, uploadMissing: true, expectedChecksum: upload.Checksum);
        }
        catch (Exception ex)
        {
            throw new McpException($"Uploading to private media {record.GrampsId ?? handle} did not complete: {ex.Message} " +
                "Retry upload_media with the same file and isPrivate=true to reuse the record.", ex);
        }
    }

    /// <summary>Runs an upload, explaining a lost answer: Gramps Web may have stored the file all the same.</summary>
    private static async Task<T> UploadAsync<T>(Func<Task<T>> upload, MediaUploadFile file)
    {
        try
        {
            return await upload();
        }
        catch (GrampsApiException ex) when (ex.OutcomeUnknown)
        {
            throw new McpException(
                $"Uploading {Path.GetFileName(file.Path)} ({file.Bytes.Length} bytes) failed: {ex.Message}\nGramps Web may have stored it anyway. " +
                "Run the same call again: an identical stored file is found by checksum instead of being uploaded twice.", ex);
        }
    }

    /// <summary>
    /// Finds each attachTo record before anything is uploaded or saved, so a typo costs nothing.
    /// Gramps IDs are looked up by their prefix; a handle is tried as each record type in turn.
    /// <paramref name="nothingDone"/> ends the not-found errors.
    /// </summary>
    private static async Task<List<MediaAttachment>> ResolveOwnersAsync(MediaLink[]? links, GrampsApiClient client, string nothingDone)
    {
        FlexibleMediaLinkList.EnsureValid(links, "attachTo");
        var attachments = new List<MediaAttachment>();
        var resolved = new Dictionary<string, MediaOwner>(StringComparer.Ordinal);
        foreach (var link in links ?? [])
        {
            var value = link.Ref?.Trim() ?? "";
            if (value.Length == 0)
                continue;
            if (!resolved.TryGetValue(value, out var owner))
            {
                owner = await ResolveOwnerAsync(value, client, nothingDone);
                resolved[value] = owner;
            }

            var same = attachments.FindIndex(a => a.Owner.Handle == owner.Handle && a.Region == link.Region);
            if (same < 0)
                attachments.Add(new MediaAttachment(owner, link.Region, link.Attributes, link.Citations, link.Notes));
            else
                attachments[same] = attachments[same].Join(link);
        }

        return attachments;
    }

    private static async Task<MediaOwner> ResolveOwnerAsync(string value, GrampsApiClient client, string nothingDone)
    {
        if (HandleResolver.MayBeGrampsId(value))
        {
            // The type of the default prefix first; in a tree with custom ID formats the ID can name any owner type.
            var prefixType = HandleResolver.LooksLikeGrampsId(value)
                ? OwnerTypes.FirstOrDefault(t => t.Prefix == value[0])
                : null;
            foreach (var type in OwnerTypes.OrderBy(t => t == prefixType ? 0 : 1))
            {
                var resolved = await HandleResolver.ResolveToHandleAsync(value, client, type.Endpoint);
                if (resolved != value && await LoadOwnerAsync(type, resolved, client) is { } owner)
                    return owner;
            }

            if (prefixType is not null)
                throw McpToolErrors.ValidationError($"attachTo: there is no {prefixType.Kind} {value}. {nothingDone}");
            if (HandleResolver.LooksLikeGrampsId(value))
                throw McpToolErrors.ValidationError(
                    $"attachTo: {value} is not a person, family, event, place, source or citation; media can be shown only on those. {nothingDone}");
        }

        // A handle, or a value outside the default ID format that no owner has as its Gramps ID.
        foreach (var type in OwnerTypes)
        {
            if (await LoadOwnerAsync(type, value, client) is { } owner)
                return owner;
        }

        var what = HandleResolver.LooksLikeHandle(value) ? "handle" : "the Gramps ID or handle";
        throw McpToolErrors.ValidationError(
            $"attachTo: no person, family, event, place, source or citation has {what} {value}. {nothingDone}");
    }

    private static async Task<MediaOwner?> LoadOwnerAsync(MediaOwnerType type, string handle, GrampsApiClient client)
    {
        var path = $"/api/{type.Endpoint}/{Uri.EscapeDataString(handle)}";
        var stored = await client.GetJsonOrNullIfNotFoundAsync(path);
        if (stored is null)
            return null;
        var grampsId = stored.Value.TryGetProperty("gramps_id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString()
            : null;
        return new MediaOwner(type, path, handle, grampsId);
    }

    /// <summary>
    /// Adds the media after each owner's existing media (<see cref="GrampsObjectPatch.ApplyMediaLinks"/>, add mode),
    /// saving only owners whose links change. Returns the owners' Gramps IDs (handles when an ID is missing),
    /// each followed by the region it shows. <paramref name="retry"/> ends the error when an owner fails.
    /// </summary>
    private static async Task<List<string>> AttachAsync(
        IReadOnlyList<MediaAttachment> attachments, string mediaHandle, string? mediaGrampsId, GrampsApiClient client, string retry)
    {
        var attached = new List<string>();
        foreach (var group in attachments.GroupBy(a => a.Owner.Handle, StringComparer.Ordinal))
        {
            var owner = group.First().Owner;
            try
            {
                var patch = await GrampsObjectPatch.LoadAsync(client, owner.Path)
                    ?? throw new InvalidOperationException($"the {owner.Type.Kind} no longer exists.");
                var before = patch.Root["media_list"]?.ToJsonString();
                patch.ApplyMediaLinks(group.Select(a => a.ToLink(mediaHandle)).ToArray(), "add", "attachTo");
                if (patch.Root["media_list"]?.ToJsonString() != before)
                    await patch.SaveAsync(client);
                attached.AddRange(group.Select(a => a.Label));
            }
            catch (Exception ex) when (ex is not McpException)
            {
                var done = attached.Count > 0 ? $" and shown on {string.Join(", ", attached)}" : "";
                throw new McpException(
                    $"Media {mediaGrampsId ?? mediaHandle} is stored{done}, but showing it on {owner.Type.Kind} {owner.Label} failed: {ex.Message} {retry}", ex);
            }
        }

        return attached;
    }

    private sealed record MediaOwnerType(char Prefix, string Kind, string Endpoint);

    private sealed record MediaOwner(MediaOwnerType Type, string Path, string Handle, string? GrampsId)
    {
        public string Label => GrampsId ?? Handle;
    }

    /// <summary>
    /// One attachTo entry: the record, the region it shows (null keeps a stored region) and the attributes, citations
    /// and notes of its link.
    /// </summary>
    private sealed record MediaAttachment(
        MediaOwner Owner,
        MediaRegion? Region,
        GrampsAttribute[]? Attributes = null,
        string[]? Citations = null,
        string[]? Notes = null)
    {
        /// <summary>This entry with the attributes, citations and notes of another link to the same record and region.</summary>
        public MediaAttachment Join(MediaLink link) => this with
        {
            Attributes = link.Attributes is null ? Attributes : [.. Attributes ?? [], .. link.Attributes],
            Citations = link.Citations is null ? Citations : [.. (Citations ?? []).Union(link.Citations, StringComparer.Ordinal)],
            Notes = link.Notes is null ? Notes : [.. (Notes ?? []).Union(link.Notes, StringComparer.Ordinal)]
        };

        public MediaLink ToLink(string mediaHandle) =>
            new(mediaHandle, Region, Attributes: Attributes, Citations: Citations, Notes: Notes);

        public string Label => Region switch
        {
            null => Owner.Label,
            { IsWholeImage: true } => $"{Owner.Label} (whole image)",
            _ => $"{Owner.Label} region {Region}"
        };
    }
}

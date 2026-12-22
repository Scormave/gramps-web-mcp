using System.Net;
using System.Text.Json;
using GrampsWeb.Mcp.Models;
using Xunit;

namespace GrampsWeb.Mcp.IntegrationTests;

/// <summary>
/// Servers with their own configuration: how they sign in to Gramps Web and what they do when it
/// rejects their credentials or tokens.
/// </summary>
[Collection(GrampsWebCollection.Name)]
public sealed class AuthenticationTests(GrampsWebFixture gramps)
{
    [IntegrationFact]
    public async Task SharedServer_SignedInOnce()
    {
        await gramps.Session.CallAsync("get_bookmarks");

        Assert.Equal(["/api/token/"], gramps.Session.TokenRequests.Paths);
    }

    [IntegrationFact]
    public async Task RefreshTokenOnly_SignsInWithoutPassword()
    {
        await using var session = await gramps.StartSessionAsync(
            gramps.Config with { Password = "", RefreshToken = gramps.RefreshToken });

        var found = await session.CallAsync("get_records", new { identifiers = new[] { "I9999" } });

        Assert.Contains("Person not found", found);
        Assert.Equal(["/api/token/refresh/"], session.TokenRequests.Paths);
    }

    [IntegrationFact]
    public async Task WrongPassword_FailsToolCallsAndHealth()
    {
        await using var session = await gramps.StartSessionAsync(gramps.Config with { Password = "wrong-password" });

        var error = await session.CallErrorAsync("search", new { query = "anything" });
        Assert.NotEmpty(error);

        using var health = await session.Http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
        Assert.Contains("unhealthy", await health.Content.ReadAsStringAsync());
    }

    [IntegrationFact]
    public async Task Health_IsHealthy()
    {
        using var health = await gramps.Session.Http.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Contains("\"healthy\"", await health.Content.ReadAsStringAsync());
    }

    public static TheoryData<string> RejectedTokens => ["expired", "foreign key"];

    /// <summary>
    /// Gramps Web answers 401 for an expired access token and 422 for one signed with another key,
    /// e.g. after its SECRET_KEY changed. The server refreshes the token and repeats the call once.
    /// </summary>
    [IntegrationTheory]
    [MemberData(nameof(RejectedTokens))]
    public async Task RejectedAccessToken_IsRefreshedAndTheCallRepeated(string kind)
    {
        await using var session = await StartWithRejectedTokenAsync(kind);

        var person = await session.CreateAsync("people", new { primaryName = new { first = "Ivan", surname = TestNames.Surname() } });

        Assert.Equal("created", person.Action);
        Assert.Equal(["/api/token/", "/api/token/refresh/"], session.TokenRequests.Paths);
    }

    [IntegrationTheory]
    [MemberData(nameof(RejectedTokens))]
    public async Task RejectedAccessToken_IsRefreshedByHealthCheck(string kind)
    {
        await using var session = await StartWithRejectedTokenAsync(kind);

        using var health = await session.Http.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(["/api/token/", "/api/token/refresh/"], session.TokenRequests.Paths);
    }

    [IntegrationFact]
    public async Task WritesRequireTheConfiguredTree()
    {
        var wrongId = Guid.NewGuid().ToString();
        await using var wrongTree = await gramps.StartSessionAsync(gramps.Config with { TreeId = wrongId });
        var api = gramps.Session.GrampsApi;
        var before = await api.GetAsync<JsonElement[]>("/api/notes/?keys=handle");
        var text = TestNames.Unique("TreeCheck");
        var rejected = await wrongTree.CallToolAsync("create_records", new { notes = new[] { new { key = "note", text } } });
        var after = await api.GetAsync<JsonElement[]>("/api/notes/?keys=handle");
        Assert.Equal(before.Length, after.Length);
        Assert.True(rejected.IsError, McpSession.TextOf(rejected));
        Assert.Contains(wrongId, McpSession.TextOf(rejected));
        Assert.Contains(gramps.TreeId, McpSession.TextOf(rejected));
        using var unhealthy = await wrongTree.Http.GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unhealthy.StatusCode);

        var note = await gramps.Session.CreateAsync("notes", new { text });
        var updateError = await wrongTree.CallErrorAsync("update_note", new { identifier = note.Handle, appendText = "Wrong tree edit" });
        Assert.Contains(gramps.TreeId, updateError);
        var saved = await api.GetAsync<GrampsNote>($"/api/notes/{note.Handle}");
        Assert.Equal(text, saved.Text);
        var read = await wrongTree.CallAsync("get_records", new { identifiers = new[] { note.Handle }, objectType = "note" });
        Assert.Contains(text, read);
    }

    [IntegrationFact]
    public async Task ReadOnly_OffersNoWriteTools()
    {
        await using var session = await gramps.StartSessionAsync(gramps.Config with { ReadOnly = true });

        var tools = (await session.Client.ListToolsAsync()).Select(tool => tool.Name).ToArray();

        Assert.Contains("get_records", tools);
        Assert.Contains("get_media_image", tools);
        Assert.DoesNotContain(tools, name => name.StartsWith("create_", StringComparison.Ordinal)
                                             || name.StartsWith("update_", StringComparison.Ordinal)
                                             || name.StartsWith("upload_", StringComparison.Ordinal)
                                             || name.StartsWith("delete_", StringComparison.Ordinal));
        Assert.Contains("Person not found", await session.CallAsync("get_records", new { identifiers = new[] { "I9999" } }));
    }

    private Task<McpSession> StartWithRejectedTokenAsync(string kind)
    {
        var token = kind switch
        {
            "expired" => TestTokens.Expired(gramps.SecretKey),
            "foreign key" => TestTokens.ForeignKey(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
        };
        return gramps.StartSessionAsync(gramps.Config, () => new AccessTokenSwap(token));
    }
}

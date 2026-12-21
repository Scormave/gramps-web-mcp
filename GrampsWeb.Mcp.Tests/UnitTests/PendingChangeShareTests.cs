using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Tools;
using ModelContextProtocol.Protocol;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>
/// Changes waiting in cards, shared through files between copies of the server: Claude Desktop runs one for the
/// chat and one for the cards.
/// </summary>
public sealed class PendingChangeShareTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "gramps-web-mcp-tests", Guid.NewGuid().ToString("N"));

    private readonly ManualTime _time = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private static GrampsConfig Config(string tree = "tree", string user = "user") =>
        new("https://gramps.test", user, "pass", tree);

    private PendingChangeShare Share(GrampsConfig? config = null) => new(_directory, config ?? Config());

    private PendingChanges Copy(GrampsConfig? config = null) => new(_time, Share(config));

    private static PendingChange Change(string name, string? fingerprint = "notes/n1|1") => new(
        "delete_records", "delete", 1, (_, _) => Task.FromResult(new CallToolResult()), name)
    {
        Fingerprint = fingerprint
    };

    private static JsonObject Arguments() => new() { ["identifiers"] = new JsonArray("N0001") };

    [Fact]
    public void A_Change_Is_Shared_As_The_Call_That_Prepared_It()
    {
        var token = Copy().Add(Change("cancelled"), Arguments());

        var shared = Copy().FindShared(token);

        Assert.NotNull(shared);
        Assert.Equal("delete_records", shared.Tool);
        Assert.Equal(1, shared.Count);
        Assert.Equal("cancelled", shared.CancelledText);
        Assert.Equal(Arguments().ToJsonString(), shared.Arguments.ToJsonString());
        Assert.Equal(SharedChange.Hash("notes/n1|1"), shared.Fingerprint);
        Assert.Equal(_time.GetUtcNow() + PendingChanges.Lifetime, shared.Expires);
        Assert.NotNull(Copy().FindShared($" {token}\n"));
    }

    /// <summary>A file names the SHA-256 of its token and holds neither the token nor the fingerprint's text.</summary>
    [Fact]
    public void A_File_Keeps_The_Token_And_The_Fingerprint_To_Itself()
    {
        var token = Copy().Add(Change("cancelled", "secret fingerprint"), Arguments());

        var file = Assert.Single(Directory.GetFiles(_directory));
        Assert.Equal(SharedChange.Hash(token) + ".json", Path.GetFileName(file));
        var text = File.ReadAllText(file);
        Assert.DoesNotContain(token, text);
        Assert.DoesNotContain("secret fingerprint", text);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(_directory));
        }
    }

    /// <summary>
    /// Only a change with a fingerprint and the arguments of its call is shared; others wait in the copy that
    /// prepared them.
    /// </summary>
    [Fact]
    public void A_Change_Without_A_Fingerprint_Or_Arguments_Is_Not_Shared()
    {
        var copy = Copy();
        var unmarked = copy.Add(Change("unmarked", fingerprint: null), Arguments());
        var direct = copy.Add(Change("direct"));

        Assert.Null(Copy().FindShared(unmarked));
        Assert.Null(Copy().FindShared(direct));
        Assert.False(Directory.Exists(_directory) && Directory.GetFiles(_directory).Length > 0);
        Assert.Equal("unmarked", copy.Take(unmarked)?.CancelledText);
        Assert.Equal("direct", copy.Take(direct)?.CancelledText);
    }

    /// <summary>
    /// Copies of the server for another Gramps Web server, tree or user, such as a test server next to the real
    /// one, do not see the change.
    /// </summary>
    [Theory]
    [InlineData("other tree", "user")]
    [InlineData("tree", "other user")]
    public void Another_Tree_Or_User_Does_Not_See_The_Change(string tree, string user)
    {
        var token = Copy().Add(Change("cancelled"), Arguments());

        Assert.Null(Copy(Config(tree, user)).FindShared(token));
        Assert.False(Copy(Config(tree, user)).TakeShared(token));
        Assert.NotNull(Copy().FindShared(token));
    }

    [Fact]
    public void A_Shared_Change_Is_Taken_Once_Among_The_Copies()
    {
        var shown = Copy();
        var token = shown.Add(Change("change"), Arguments());
        var other = Copy();

        Assert.True(other.TakeShared(token));
        Assert.False(other.TakeShared(token));
        Assert.Null(other.FindShared(token));
        Assert.Null(shown.Find(token));
        Assert.Null(shown.Take(token));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    /// <summary>The copy that prepared the change takes it from the others too.</summary>
    [Fact]
    public void The_Copy_That_Prepared_The_Change_Takes_It_From_The_Others()
    {
        var shown = Copy();
        var token = shown.Add(Change("change"), Arguments());

        Assert.Equal("change", shown.Take(token)?.CancelledText);
        Assert.Null(Copy().FindShared(token));
        Assert.False(Copy().TakeShared(token));
    }

    /// <summary>A change prepared again in another copy waits there under the same token, taken once among all.</summary>
    [Fact]
    public void An_Adopted_Change_Is_Taken_Once_Among_The_Copies()
    {
        var shown = Copy();
        var token = shown.Add(Change("shown"), Arguments());
        var other = Copy();
        var shared = other.FindShared(token)!;

        other.Adopt(token, Change("prepared again"), shared);

        Assert.Equal("prepared again", other.Find(token)?.CancelledText);
        Assert.Equal("prepared again", other.Take(token)?.CancelledText);
        Assert.Null(shown.Take(token));
        Assert.Null(other.Take(token));
    }

    [Fact]
    public void A_Shared_Change_Expires_After_Its_Lifetime()
    {
        var token = Copy().Add(Change("change"), Arguments());

        _time.Advance(PendingChanges.Lifetime - TimeSpan.FromSeconds(1));
        Assert.NotNull(Copy().FindShared(token));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(Copy().FindShared(token));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    /// <summary>Files of changes long past their lifetime, such as those of a copy that stopped, are deleted.</summary>
    [Fact]
    public void Old_Files_Are_Deleted_When_Another_Change_Is_Shared()
    {
        var old = Copy().Add(Change("old"), Arguments());
        var file = Assert.Single(Directory.GetFiles(_directory));
        File.SetLastWriteTimeUtc(file, (_time.GetUtcNow() - TimeSpan.FromHours(2)).UtcDateTime);
        File.WriteAllText(Path.Combine(_directory, "left.json.0123456789abcdef.tmp"), "{");
        File.SetLastWriteTimeUtc(Path.Combine(_directory, "left.json.0123456789abcdef.tmp"),
            (_time.GetUtcNow() - TimeSpan.FromHours(2)).UtcDateTime);

        var token = Copy().Add(Change("new"), Arguments());

        Assert.Equal(SharedChange.Hash(token) + ".json", Path.GetFileName(Assert.Single(Directory.GetFiles(_directory))));
        Assert.Null(Copy().FindShared(old));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"version": 2}""")]
    public void A_File_That_Does_Not_Fit_Is_No_Change(string text)
    {
        var token = Copy().Add(Change("change"), Arguments());
        File.WriteAllText(Assert.Single(Directory.GetFiles(_directory)), text);

        Assert.Null(Copy().FindShared(token));
    }

    /// <summary>A file naming a tool that shows no card is no change, whatever it says.</summary>
    [Fact]
    public void A_File_Naming_Another_Tool_Is_No_Change()
    {
        var token = Copy().Add(Change("change"), Arguments());
        var file = Assert.Single(Directory.GetFiles(_directory));
        File.WriteAllText(file, File.ReadAllText(file).Replace("delete_records", "update_person"));

        Assert.Null(Copy().FindShared(token));
    }

    /// <summary>A directory others may open is not used: changes then wait in the copy that prepared them.</summary>
    [Fact]
    public void A_Directory_Open_To_Others_Is_Not_Used()
    {
        if (OperatingSystem.IsWindows())
            return;
        Directory.CreateDirectory(_directory);
        File.SetUnixFileMode(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                                         UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        var copy = Copy();
        var token = copy.Add(Change("change"), Arguments());

        Assert.Empty(Directory.GetFiles(_directory));
        Assert.Null(Copy().FindShared(token));
        Assert.Equal("change", copy.Take(token)?.CancelledText);
    }

    [Fact]
    public void Without_A_Share_Nothing_Is_Shared()
    {
        var copy = new PendingChanges(_time);
        var token = copy.Add(Change("change"), Arguments());

        Assert.Null(copy.FindShared(token));
        Assert.False(copy.TakeShared(token));
        Assert.Equal("change", copy.Take(token)?.CancelledText);
    }
}

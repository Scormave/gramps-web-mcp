using System.ComponentModel;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GrampsWeb.Mcp.Client;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Input;
using GrampsWeb.Mcp.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Server;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

/// <summary>What update tools answer: the header, then each changed field before and after.</summary>
public class UpdateReplyTests
{
    private const string PersonPath = "/api/people/h-person-00000001";

    /// <summary>Stands for the request that reads several events at once.</summary>
    private const string EventsPath = "/api/events/";

    private const string PersonHeader =
        "---\ntype: Person\naction: updated\nhandle: h-person-00000001\ngramps_id: I0042\n---\n";

    private const string NothingChanged = "Nothing changed: the record already had the values that arrived.";

    private static readonly FlexibleGrampsName Webber = JsonSerializer.Deserialize<FlexibleGrampsName>("\"Anna Webber\"")!;

    private static string Person(string surname = "Weber", string events = "", int birth = -1, int death = -1,
        string extra = "") => $$"""
        {
          "_class": "Person", "handle": "h-person-00000001", "gramps_id": "I0042", "change": 100, "gender": 0,
          "private": false,
          "primary_name": {
            "_class": "Name", "first_name": "Anna",
            "surname_list": [{"_class": "Surname", "surname": "{{surname}}", "prefix": "", "primary": true, "connector": ""}]
          },
          "event_ref_list": [{{events}}], "birth_ref_index": {{birth}}, "death_ref_index": {{death}}{{extra}}
        }
        """;

    private static string EventRef(string handle, int role = 1) =>
        $$$"""{"_class": "EventRef", "ref": "{{{handle}}}", "role": {"_class": "EventRoleType", "value": {{{role}}}, "string": ""}}""";

    private static RecordChange Change(string old, string @new) =>
        new(JsonDocument.Parse(old).RootElement.Clone(), JsonDocument.Parse(@new).RootElement.Clone());

    /// <summary>The reply to one save of a person that turned <paramref name="old"/> into <paramref name="new"/>.</summary>
    private static async Task<string> Reply(string old, string @new, FakeGramps? server = null) =>
        Unix(await UpdateReply.FormatAsync((server ?? new FakeGramps()).Client(), "Person", "h-person-00000001", "I0042",
            [Change(old, @new)]));

    private static string Unix(string text) => text.Replace("\r\n", "\n");

    [Fact]
    public async Task An_Update_Answers_With_The_Changed_Field_Before_And_After()
    {
        var server = new FakeGramps { Records = { [PersonPath] = Person() } };

        var result = await PersonTools.UpdatePerson("h-person-00000001", primaryName: Webber, client: server.Client());

        Assert.Equal(PersonHeader + "\nChanged:\n- surname: \"Weber\" → \"Webber\"\n", Unix(result));
    }

    [Fact]
    public async Task An_Update_Shows_What_Gramps_Stored_Not_What_Was_Sent()
    {
        var server = new FakeGramps
        {
            Records = { [PersonPath] = Person() },
            Store = sent => sent["private"] = false
        };

        var result = await PersonTools.UpdatePerson("h-person-00000001", isPrivate: true, client: server.Client());

        Assert.True(server.Saved!["private"]!.GetValue<bool>());
        Assert.Contains(NothingChanged, result);
    }

    [Fact]
    public async Task An_Update_That_Changes_Nothing_Says_So_And_Is_Still_Saved()
    {
        var server = new FakeGramps { Records = { [PersonPath] = Person() } };

        var result = Unix(await PersonTools.UpdatePerson("h-person-00000001", isPrivate: false, client: server.Client()));

        Assert.NotNull(server.Saved);
        Assert.StartsWith(PersonHeader + "\n" + NothingChanged, result);
        Assert.DoesNotContain("Changed:", result);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("OK")]
    [InlineData("""[{"_class": "Person", "handle": "h-person-00000001", "type": "update", "old": null, "new": {}}]""")]
    [InlineData("""[{"_class": "Family", "handle": "h-other", "type": "update", "old": {"private": false}, "new": {"private": true}}]""")]
    public async Task An_Answer_Without_The_Record_Leaves_The_Changes_Out(string answer)
    {
        var server = new FakeGramps { Records = { [PersonPath] = Person() }, Answer = answer };

        var result = await PersonTools.UpdatePerson("h-person-00000001", primaryName: Webber, client: server.Client());

        Assert.Equal(PersonHeader, Unix(result));
    }

    [Fact]
    public void A_Record_Saved_Twice_Counts_From_The_First_Old_To_The_Last_New_Version()
    {
        var change = GrampsMutationParser.ExtractChange("""
            [
              {"handle": "f1", "old": {"n": 1}, "new": {"n": 2}},
              {"handle": "p1", "old": {"n": 10}, "new": {"n": 20}},
              {"handle": "f1", "old": {"n": 2}, "new": {"n": 3}}
            ]
            """, "f1");

        Assert.NotNull(change);
        Assert.Equal(1, change.Old.GetProperty("n").GetInt32());
        Assert.Equal(3, change.New.GetProperty("n").GetInt32());
    }

    [Fact]
    public async Task Linked_Records_And_Types_Show_By_Name()
    {
        var server = new FakeGramps
        {
            Records =
            {
                [EventsPath] = $"[{Event("e1", "Birth", 1872)},{Event("e2", "Census", 1895)}]",
                ["/api/types/default/event_role_types/map"] = """{"0": "Custom", "1": "Primary", "7": "Witness"}"""
            }
        };

        var result = await Reply(Person(events: EventRef("e2")), Person(events: EventRef("e1") + "," + EventRef("e2", 7)), server);

        Assert.EndsWith("Changed:\n- events: added Birth — 1872 [handle: e1] (role: Primary)\n" +
                        "- events[Census — 1895].role: Primary → Witness\n", result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_Name_Lookup_That_Fails_Leaves_Handles_And_The_Update_Succeeds(bool timesOut)
    {
        var server = new FakeGramps { LookupsTimeOut = timesOut };

        var result = await Reply(Person(), Person(events: EventRef("e1")), server);

        Assert.StartsWith(PersonHeader, result);
        Assert.Contains("- events: added ", result);
        Assert.Contains("e1", result);
    }

    [Fact]
    public async Task An_Event_That_Moves_The_Birth_Index_Does_Not_Change_The_Birth_Event()
    {
        var result = await Reply(
            Person(events: EventRef("e1") + "," + EventRef("e2"), birth: 1),
            Person(events: EventRef("e2"), birth: 0));

        Assert.Equal(1, result.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal)));
        Assert.Contains("- events: removed ", result);
        Assert.DoesNotContain("index", result);
    }

    [Fact]
    public async Task Another_Birth_Or_Death_Event_Shows_As_The_Event()
    {
        var events = EventRef("e1") + "," + EventRef("e2");

        var result = await Reply(Person(events: events, birth: 0), Person(events: events, birth: 1, death: 0));

        Assert.Matches("- birth event: .*e1.* → .*e2", result);
        Assert.Matches(@"- death event: \(none\) → .*e1", result);
        Assert.DoesNotContain("index", result);
    }

    [Theory]
    [InlineData("""{"primary_name": {"first_name": "Ana"}}""", """{"primary_name": {"first_name": "Anna"}}""", "- given name: \"Ana\" → \"Anna\"")]
    [InlineData("""{"primary_name": {"call": "Ana"}}""", """{"primary_name": {"call": "Anna"}}""", "- name.call name: \"Ana\" → \"Anna\"")]
    [InlineData("""{"primary_name": {"surname_list": [{"surname": "A"}, {"surname": "B"}]}}""",
        """{"primary_name": {"surname_list": [{"surname": "A"}, {"surname": "C"}]}}""", "- surname[2]: \"B\" → \"C\"")]
    [InlineData("""{"name": {"value": "Lindau", "lang": ""}}""", """{"name": {"value": "Lindau am See", "lang": ""}}""", "- name: \"Lindau\" → \"Lindau am See\"")]
    [InlineData("""{"long": "9.6"}""", """{"long": "9.7"}""", "- lon: \"9.6\" → \"9.7\"")]
    [InlineData("""{"pubinfo": "a"}""", """{"pubinfo": "b"}""", "- publication info: \"a\" → \"b\"")]
    [InlineData("""{"urls": []}""", """{"urls": [{"path": "https://archive.example.org"}]}""", "- urls: added {path: \"https://archive.example.org\"}")]
    public async Task Fields_Show_In_Plain_Words(string old, string @new, string line)
    {
        Assert.Contains(line + "\n", await Reply(old, @new));
    }

    [Fact]
    public async Task Changes_Past_The_Limit_Are_Counted()
    {
        static string Fields(string value) => "{" + string.Join(",", Enumerable.Range(0, RecordHistoryFormatter.MaxUpdateLines + 3)
            .Select(i => $"\"field{i:00}\": \"{value}\"")) + "}";

        var result = await Reply(Fields("a"), Fields("b"));

        Assert.Equal(RecordHistoryFormatter.MaxUpdateLines, result.Split('\n').Count(line => line.StartsWith("- ", StringComparison.Ordinal)));
        Assert.EndsWith("… (+3 more changes)\n", result);
    }

    [Fact]
    public async Task Several_Saves_Of_One_Record_Join_Their_Changes()
    {
        var result = Unix(await UpdateReply.FormatAsync(new FakeGramps().Client(), "Media", "m1", "O0001",
        [
            Change("""{"private": false}""", """{"private": true}"""),
            Change("""{"desc": "Scan"}""", """{"desc": "Scan of f. 12"}""")
        ]));

        Assert.EndsWith("Changed:\n- private: false → true\n- description: \"Scan\" → \"Scan of f. 12\"\n", result);
    }

    [Fact]
    public async Task A_Change_The_Header_Names_Is_Not_Reported_As_Nothing_Changed()
    {
        var client = new FakeGramps().Client();

        Assert.DoesNotContain("changed", await UpdateReply.FormatAsync(client, "Media", "m1", "O0001", [], otherChanges: true));
        Assert.Contains(NothingChanged, await UpdateReply.FormatAsync(client, "Media", "m1", "O0001", []));
    }

    [Fact]
    public void Every_Update_Tool_Tells_That_It_Shows_The_Changes()
    {
        var descriptions = typeof(PersonTools).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(method => method.GetCustomAttribute<McpServerToolAttribute>()?.Title?.StartsWith("Update ", StringComparison.Ordinal) == true)
            .ToDictionary(method => method.Name, method => method.GetCustomAttribute<DescriptionAttribute>()!.Description);

        Assert.Equal(10, descriptions.Count);
        Assert.All(descriptions, tool =>
            Assert.Contains("each changed field before and after, or that nothing changed", tool.Value));
    }

    private static string Event(string handle, string type, int year) => $$$"""
        {"handle": "{{{handle}}}", "gramps_id": "E0001", "type": "{{{type}}}", "description": "",
         "date": {"dateval": [0, 0, {{{year}}}, false], "text": ""}}
        """;

    /// <summary>
    /// A Gramps Web stand-in: serves <see cref="Records"/>, answers a PUT with the record before and after it, and
    /// everything else with 404.
    /// </summary>
    private sealed class FakeGramps : HttpMessageHandler
    {
        public Dictionary<string, string> Records { get; } = new();

        /// <summary>Changes the record that was sent before it is stored.</summary>
        public Action<JsonObject>? Store { get; init; }

        /// <summary>The answer to a PUT instead of the changed records.</summary>
        public string? Answer { get; init; }

        public bool LookupsTimeOut { get; init; }

        public JsonObject? Saved { get; private set; }

        public GrampsApiClient Client()
        {
            // A distinct URL per server keeps the type labels and Gramps IDs cached by one test out of the next.
            var config = new GrampsConfig($"https://{Guid.NewGuid():N}.test", "user", "pass", "tree");
            var http = new HttpClient(this);
            var tokens = new GrampsAuthTokenProvider(http, config, NullLogger<GrampsAuthTokenProvider>.Instance);
            return new GrampsApiClient(http, config, NullLogger<GrampsApiClient>.Instance, tokens);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            if (path.StartsWith("/api/token/", StringComparison.Ordinal))
                return Json("""{"access_token":"token","refresh_token":"refresh","expires_in":900}""");
            if (request.Method == HttpMethod.Put)
            {
                Saved = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                var stored = Saved.DeepClone().AsObject();
                Store?.Invoke(stored);
                return Json(Answer ?? new JsonArray(new JsonObject
                {
                    ["_class"] = stored["_class"]?.DeepClone(), ["handle"] = stored["handle"]?.DeepClone(), ["type"] = "update",
                    ["old"] = JsonNode.Parse(Records[path]), ["new"] = stored
                }).ToJsonString());
            }

            if (LookupsTimeOut)
                throw new TaskCanceledException("timeout", new TimeoutException());
            if (path.StartsWith(EventsPath + "?", StringComparison.Ordinal))
                path = EventsPath;
            return Records.TryGetValue(path, out var record) ? Json(record) : new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

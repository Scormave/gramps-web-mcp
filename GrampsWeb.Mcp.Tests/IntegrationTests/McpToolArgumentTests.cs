using System.ComponentModel;
using System.Text;
using System.Text.Json;
using GrampsWeb.Mcp.Config;
using GrampsWeb.Mcp.Exceptions;
using GrampsWeb.Mcp.Formatters;
using GrampsWeb.Mcp.Hosting;
using GrampsWeb.Mcp.Input;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Xunit;

namespace GrampsWeb.Mcp.Tests.IntegrationTests;

public class McpToolArgumentTests
{
    [Theory]
    [InlineData("""{"identifier":"I0001","extended":true}""", false, "probe I0001 True")]
    [InlineData("""{"identifier":"I0001","pagesize":"5"}""", false, "probe I0001 False 5")]
    [InlineData("""{"identifier":"I0001","date":1877}""", false, "probe I0001 False date 1877")]
    [InlineData("""{"identifier":1877}""", false, "probe 1877 False")]
    [InlineData("""{"id":"I0001"}""", true,
        "An error occurred invoking 'argument_probe': Unknown argument: id. Missing required argument: identifier. " +
        "Parameters: identifier (string, required), extended (boolean), pagesize (integer), date (string).")]
    [InlineData("""{"identifier":"I0001","extend":true}""", true,
        "An error occurred invoking 'argument_probe': Unknown argument: extend (did you mean extended?).")]
    [InlineData("""{"identifier":"I0001","extended":"yes"}""", true,
        "An error occurred invoking 'argument_probe': Argument extended must be a boolean, not the string")]
    [InlineData("""{"identifier":"I0001","extended":1}""", true,
        "An error occurred invoking 'argument_probe': Argument extended must be a boolean, not the number 1.")]
    public async Task McpPipeline_Explains_Wrong_Arguments(string arguments, bool isError, string text)
    {
        var (error, content) = await CallAsync("argument_probe", arguments);

        Assert.Equal(isError, error);
        Assert.StartsWith(text, content);
    }

    [Theory]
    [InlineData("""{"identifier":"E0001","date":"1877"}""", false, "updated E0001 1877")]
    [InlineData("""{"identifier":"E0001","linkMode":"add","isPrivate":false}""", false, "updated E0001  False")]
    [InlineData("""{"identifier":"E0001"}""", true,
        "An error occurred invoking 'update_probe': Nothing to update: the call gives no field to change. " +
        "If you passed one, check its name; clients drop arguments a tool does not have. " +
        "Parameters: identifier (string, required), date (string), isPrivate (boolean), linkMode (string).")]
    [InlineData("""{"identifier":"E0001","linkMode":"add","date":null}""", true,
        "An error occurred invoking 'update_probe': Nothing to update")]
    public async Task McpPipeline_Refuses_An_Update_With_Nothing_To_Change(string arguments, bool isError, string text)
    {
        var (error, content) = await CallAsync("update_probe", arguments);

        Assert.Equal(isError, error);
        Assert.StartsWith(text, content);
    }

    [Theory]
    [InlineData("""{"name":{"first":"Федор","surnameList":[{"surname":"Пробнякин"}]}}""", false, "name Федор Пробнякин", null)]
    [InlineData("""{"name":{"given":"Anna","maidenName":"Holm"}}""", true,
        "An error occurred invoking 'name_probe': Unknown field \"maidenName\" in name object. Accepted fields: given", "name")]
    [InlineData("""{"people":[{"key":"p","primaryName":{"given":"Anna","maidenName":"Holm"}}]}""", true,
        "An error occurred invoking 'name_probe': Unknown field \"maidenName\" in name object. Accepted fields: given",
        "people[0].primaryName")]
    public async Task McpPipeline_Explains_A_Wrong_Name_Object(string arguments, bool isError, string text, string? at)
    {
        var (error, content) = await CallAsync("name_probe", arguments);

        Assert.Equal(isError, error);
        Assert.StartsWith(text, content);
        AssertPlace(at, content);
    }

    [Theory]
    [InlineData("""{"attributes":"Age: 5","eventRefs":"e1::Primary","citationHandles":"c1, c2"}""", false, "lists 1 1 2", null)]
    [InlineData("""{"attributes":"no colon"}""", true,
        "An error occurred invoking 'list_probe': Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"", "attributes")]
    [InlineData("""{"attributes":["Age: 5","no colon"]}""", true,
        "An error occurred invoking 'list_probe': Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"", "attributes")]
    [InlineData("""{"eventRefs":"::Primary"}""", true,
        "An error occurred invoking 'list_probe': Event handle cannot be empty. Line: \"::Primary\"", "eventRefs")]
    // The argument that fails is named, not the first one sent.
    [InlineData("""{"attributes":"Age: 5","eventRefs":"::Primary"}""", true,
        "An error occurred invoking 'list_probe': Event handle cannot be empty. Line: \"::Primary\"", "eventRefs")]
    [InlineData("""{"attributes":"[\"no colon\"]"}""", true,
        "An error occurred invoking 'list_probe': Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"", "attributes")]
    [InlineData("""{"citationHandles":"[\"c1\", \"c2\""}""", true,
        "An error occurred invoking 'list_probe': Invalid JSON for list: ", "citationHandles")]
    [InlineData("""{"people":[{"key":"p","primaryName":"Anna Holm","attributes":"no colon"}]}""", true,
        "An error occurred invoking 'list_probe': Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"",
        "people[0].attributes")]
    [InlineData("""{"people":[{"key":"p","primaryName":"Anna Holm"},{"key":"q","primaryName":"Anna Holm","attributes":"no colon"}]}""", true,
        "An error occurred invoking 'list_probe': Attribute entry must use \"Type: Value\" (colon). Got: \"no colon\"",
        "people[1].attributes")]
    public async Task McpPipeline_Explains_A_Wrong_List(string arguments, bool isError, string text, string? at)
    {
        var (error, content) = await CallAsync("list_probe", arguments);

        Assert.Equal(isError, error);
        Assert.StartsWith(text, content);
        AssertPlace(at, content);
    }

    /// <summary>The error ends with the argument it is about, and only an error says where.</summary>
    private static void AssertPlace(string? at, string? content)
    {
        if (at is null)
            Assert.DoesNotContain(" At ", content);
        else
            Assert.EndsWith($" At {at}.", content);
    }

    [Theory]
    [InlineData("""{"mediaHandles":["m1",{"Ref":"m2","region":[0,0,50,50]}],"tagHandles":"t1, t2","addresses":[{"City":"Novi Sad"}]}""", false,
        "links m1 m2 | t1 t2 | Novi Sad")]
    [InlineData("""{"mediaHandles":[{"ref":"m1","regoin":[0,0,50,50]}]}""", true,
        "An error occurred invoking 'link_probe': Unknown field \"regoin\" in media link 1. Accepted fields: ref (handle, id)")]
    [InlineData("""{"mediaHandles":"[{\"ref\":\"m1\",\"regoin\":[0,0,50,50]}]"}""", true,
        "An error occurred invoking 'link_probe': Unknown field \"regoin\" in media link 1. Accepted fields: ref (handle, id)")]
    [InlineData("""{"mediaHandles":[{"ref":"m1","attributes":[{"type":"Age","valeu":"35"}]}]}""", true,
        "An error occurred invoking 'link_probe': Unknown field \"valeu\" in attribute 1 of media link 1.")]
    [InlineData("""{"tagHandles":["t1",2]}""", true,
        "An error occurred invoking 'link_probe': Handle list entry 2 must be a string or an object, not a number.")]
    [InlineData("""{"addresses":[{"town":"Novi Sad"}]}""", true,
        "An error occurred invoking 'link_probe': Unknown field \"town\" in address 1.")]
    [InlineData("""{"addresses":"town: Novi Sad"}""", true,
        "An error occurred invoking 'link_probe': Unknown address field \"town\".")]
    public async Task McpPipeline_Explains_A_Link_It_Would_Read_Only_In_Part(string arguments, bool isError, string text)
    {
        var (error, content) = await CallAsync("link_probe", arguments);

        Assert.Equal(isError, error);
        Assert.StartsWith(text, content);
    }

    [Fact]
    public async Task McpPipeline_Explains_An_Unsupported_Server()
    {
        var (error, content) = await CallAsync("old_server_probe", "{}");

        Assert.True(error);
        Assert.Equal("An error occurred invoking 'old_server_probe': This Gramps Web server is too old.", content);
    }

    private static async Task<(bool IsError, string? Text)> CallAsync(string tool, string arguments)
    {
        var config = new GrampsConfig("https://gramps.test", "user", "pass", "tree");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddGrampsMcpCore(config);
        builder.Services.AddMcpServer()
            .WithHttpTransport(o => o.Stateless = true)
            .WithGrampsToolProfile(config)
            .WithTools<ProbeTools>();
        await using var app = builder.Build();
        app.MapMcp("/mcp");
        await app.StartAsync();
        using var http = app.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""",
                Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadAsStringAsync();
        var data = body.Split('\n').Single(line => line.StartsWith("data:", StringComparison.Ordinal))[5..];
        var result = JsonDocument.Parse(data).RootElement.GetProperty("result");
        await app.StopAsync();
        return (result.TryGetProperty("isError", out var error) && error.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    public class ProbeTools
    {
        [McpServerTool(Name = "argument_probe", ReadOnly = true)]
        [Description("Echoes its arguments.")]
        public static string Probe(string identifier, bool extended = false, int? pagesize = null, string? date = null) =>
            $"probe {identifier} {extended} {pagesize}".TrimEnd() + (date == null ? "" : $" date {date}");

        [McpServerTool(Name = "name_probe", ReadOnly = true)]
        [Description("Echoes a name.")]
        public static string NameProbe(FlexibleGrampsName? name = null, PersonRecord[]? people = null) =>
            $"name {((name ?? people?[0].PrimaryName)?.Name is { } n ? GrampsValueFormatter.FormatName(n) : "")}";

        [McpServerTool(Name = "list_probe", ReadOnly = true)]
        [Description("Counts list entries.")]
        public static string ListProbe(FlexibleAttributeList? attributes = null, FlexibleEventRefList? eventRefs = null,
            FlexibleHandleList? citationHandles = null, PersonRecord[]? people = null) =>
            $"lists {attributes?.Items.Length} {eventRefs?.Items.Length} {citationHandles?.Handles.Length}";

        [McpServerTool(Name = "update_probe")]
        [Description("Echoes an update.")]
        public static string UpdateProbe(string identifier, string? date = null, bool? isPrivate = null, string linkMode = "replace") =>
            $"updated {identifier} {date} {isPrivate}".TrimEnd();

        [McpServerTool(Name = "link_probe", ReadOnly = true)]
        [Description("Echoes link lists.")]
        public static string LinkProbe(
            FlexibleMediaLinkList? mediaHandles = null, FlexibleHandleList? tagHandles = null, FlexibleAddressList? addresses = null) =>
            $"links {string.Join(" ", mediaHandles?.Items.Select(link => link.Ref) ?? [])} | " +
            $"{string.Join(" ", tagHandles?.Handles ?? [])} | {string.Join(" ", addresses?.Items.Select(address => address.City) ?? [])}";

        [McpServerTool(Name = "old_server_probe", ReadOnly = true)]
        [Description("Fails as on a server that is too old.")]
        public static string OldServerProbe() =>
            throw new UnsupportedGrampsServerException("This Gramps Web server is too old.");
    }
}

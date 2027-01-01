using KleeneStar.Mcp.Test.Fixture;
using KleeneStar.Mcp.WebMcp;
using System.Text.Json;

namespace KleeneStar.Mcp.Test.WebMcp
{
    /// <summary>
    /// Tests of the protocol: revisions, headers, errors, scopes and the installation switch.
    /// </summary>
    [Collection("NonParallelTests")]
    public class UnitTestMcpServer
    {
        /// <summary>
        /// The tools that change content. A tool added here has to be a deliberate decision:
        /// none may change structure, configuration or administration.
        /// </summary>
        private static readonly string[] _writes =
        [
            "add_attachment", "add_comment", "add_relation", "add_tags", "bulk_update_objects", "create_appointment", "create_object", "create_poll", "decide_approval", "delete_comment",
            "delete_object", "move_object", "remove_relation", "remove_tags", "transition_object", "update_object"
        ];

        /// <summary>
        /// Returns the code of a protocol error.
        /// </summary>
        /// <param name="json">The answer.</param>
        /// <returns>The code.</returns>
        private static int Code(JsonElement json)
        {
            return json.GetProperty("error").GetProperty("code").GetInt32();
        }

        /// <summary>
        /// Returns the names a token is offered.
        /// </summary>
        /// <param name="scopes">The scopes of the token.</param>
        /// <returns>The names.</returns>
        private static string[] List(string scopes)
        {
            return [.. McpHubFixture.Send("tools/list", token: McpHubFixture.Token(scopes)).Json.GetProperty("result").GetProperty("tools").EnumerateArray().Select(x => x.GetProperty("name").GetString())];
        }

        /// <summary>
        /// The discovery names the revision and the server.
        /// </summary>
        [Fact]
        public void Discover()
        {
            McpHubFixture.Initialize(nameof(Discover));

            var (answer, json) = McpHubFixture.Send("server/discover");
            var result = json.GetProperty("result");

            Assert.Equal(200, answer.Status);
            Assert.Equal("complete", result.GetProperty("resultType").GetString());
            Assert.Equal(McpServer.Current, result.GetProperty("supportedVersions")[0].GetString());
            Assert.Equal("private", result.GetProperty("cacheScope").GetString());
            Assert.Equal("kleenestar", result.GetProperty("_meta").GetProperty("io.modelcontextprotocol/serverInfo").GetProperty("name").GetString());
        }

        /// <summary>
        /// Headers that do not match the message are refused.
        /// </summary>
        /// <param name="header">The header.</param>
        /// <param name="value">The value, or <see langword="null"/> to leave it out.</param>
        /// <param name="accepted">Whether the call is accepted.</param>
        [Theory]
        [InlineData("Mcp-Method", null, false)]
        [InlineData("Mcp-Method", "tools/list", false)]
        [InlineData("Mcp-Name", null, false)]
        [InlineData("Mcp-Name", "delete_object", false)]
        [InlineData("MCP-Protocol-Version", "2025-11-25", false)]
        [InlineData("MCP-Protocol-Version", null, false)]
        [InlineData("Mcp-Name", "=?base64?bGlzdF93b3Jrc3BhY2Vz?=", true)]
        public void Headers(string header, string value, bool accepted)
        {
            McpHubFixture.Initialize(nameof(Headers) + header + value);

            var (answer, json) = McpHubFixture.Send("tools/call", new() { ["name"] = "list_workspaces" }, headers: x => x[header] = value);

            if (accepted)
            {
                Assert.True(json.TryGetProperty("result", out _), answer.Body);

                return;
            }

            Assert.Equal((400, -32020), (answer.Status, Code(json)));
        }

        /// <summary>
        /// Malformed messages, unknown methods, tools and revisions answer the codes of the
        /// specification.
        /// </summary>
        [Fact]
        public void Errors()
        {
            McpHubFixture.Initialize(nameof(Errors));

            Assert.Equal(-32700, Code(McpHubFixture.Post("{").Json));
            Assert.Equal(-32600, Code(McpHubFixture.Post("[]").Json));
            Assert.Equal(-32600, Code(McpHubFixture.Post(new { jsonrpc = "1.0", id = 1, method = "ping" }).Json));

            var unknown = McpHubFixture.Send("resources/list");

            Assert.Equal((404, -32601), (unknown.Answer.Status, Code(unknown.Json)));
            Assert.Equal(-32602, Code(McpHubFixture.Send("tools/call", new() { ["name"] = "create_workspace" }).Json));

            var version = McpHubFixture.Post(new { jsonrpc = "2.0", id = 1, method = "tools/list" }, new() { ["MCP-Protocol-Version"] = "1999-01-01" });

            Assert.Equal((400, -32022), (version.Answer.Status, Code(version.Json)));
            Assert.Equal("1999-01-01", version.Json.GetProperty("error").GetProperty("data").GetProperty("requested").GetString());
        }

        /// <summary>
        /// A client of an earlier revision shakes hands, notifies and calls without a session.
        /// </summary>
        [Fact]
        public void FormerRevisions()
        {
            McpHubFixture.Initialize(nameof(FormerRevisions));

            string Agree(string wanted) => McpHubFixture.Post(new { jsonrpc = "2.0", id = 0, method = "initialize", @params = new { protocolVersion = wanted, capabilities = new { } } })
                .Json.GetProperty("result").GetProperty("protocolVersion").GetString();

            Assert.Equal("2025-06-18", Agree("2025-06-18"));
            Assert.Equal("2025-11-25", Agree("2099-01-01"));

            var notified = McpHubFixture.Post(new { jsonrpc = "2.0", method = "notifications/initialized" });

            Assert.Equal((202, null), (notified.Answer.Status, notified.Answer.Body));

            var headers = new Dictionary<string, string> { ["MCP-Protocol-Version"] = "2025-11-25" };
            var list = McpHubFixture.Post(new { jsonrpc = "2.0", id = "a", method = "tools/list" }, headers).Json;

            Assert.Equal("a", list.GetProperty("id").GetString());
            Assert.False(list.GetProperty("result").TryGetProperty("resultType", out _));
            Assert.False(McpHubFixture.Post(new { jsonrpc = "2.0", id = 2, method = "tools/call", @params = new { name = "get_object", arguments = new { @object = "DEV-1" } } }, headers)
                .Json.GetProperty("result").GetProperty("isError").GetBoolean());
        }

        /// <summary>
        /// The tools that change content are exactly the decided ones, all under the write scope.
        /// </summary>
        [Fact]
        public void WriteTools_ArePinned()
        {
            McpHubFixture.Initialize(nameof(WriteTools_ArePinned));

            var writes = McpHub.ToolManager.Tools.Where(x => x.Effect != McpEffect.Read).ToList();

            Assert.Equal(_writes, writes.Select(x => x.Name));
            Assert.All(writes, x => Assert.Equal(McpScopes.WriteContent, x.Scope));
            Assert.Equal(["bulk_update_objects", "decide_approval", "delete_comment", "delete_object", "remove_relation"], writes.Where(x => x.Effect == McpEffect.Critical).Select(x => x.Name));
        }

        /// <summary>
        /// Without the switch of the installation the tools that change content are neither
        /// listed nor callable, whatever the token carries.
        /// </summary>
        [Fact]
        public void Writes_AreOffByDefault()
        {
            McpHubFixture.Initialize(nameof(Writes_AreOffByDefault), writes: new McpSettings().AllowWrites);

            Assert.Empty(List(McpHubFixture.AllScopes).Intersect(_writes));

            foreach (var tool in _writes)
            {
                Assert.Equal(-32602, Code(McpHubFixture.Send("tools/call", new() { ["name"] = tool }).Json));
            }
        }

        /// <summary>
        /// A token is offered and may call what its scopes cover only.
        /// </summary>
        [Fact]
        public void Scopes()
        {
            McpHubFixture.Initialize(nameof(Scopes));

            Assert.Empty(List("read:tickets").Intersect(_writes));
            Assert.DoesNotContain("get_forms", List("read:tickets"));
            Assert.Equal(["get_forms"], List("read:forms"));
            Assert.Equal(McpHub.ToolManager.Tools.Select(x => x.Name), List(McpHubFixture.AllScopes));

            var (answer, _) = McpHubFixture.Send("tools/call", new() { ["name"] = "update_object" }, McpHubFixture.Token("read:tickets read:structure"));

            Assert.Equal((403, "write:tickets"), (answer.Status, answer.MissingScope));
        }

        /// <summary>
        /// Arguments are checked against the declaration.
        /// </summary>
        /// <param name="arguments">The arguments as JSON.</param>
        [Theory]
        [InlineData("{}")]
        [InlineData("{\"object\":1}")]
        [InlineData("{\"object\":\"DEV-1\",\"other\":\"x\"}")]
        [InlineData("{\"object\":\"DEV-1\",\"confirmation\":\"x\"}")]
        public void Arguments(string arguments)
        {
            McpHubFixture.Initialize(nameof(Arguments) + arguments);

            Assert.True(McpHubFixture.Call("get_object", JsonDocument.Parse(arguments).RootElement).Failed);
        }

        /// <summary>
        /// A web page may call only from a listed origin; a client without one always.
        /// </summary>
        /// <param name="origin">The origin.</param>
        /// <param name="allowed">Whether it may.</param>
        [Theory]
        [InlineData(null, true)]
        [InlineData("https://ai.example.com", true)]
        [InlineData("https://evil.example.com", false)]
        [InlineData("null", false)]
        public void Origins(string origin, bool allowed)
        {
            Assert.Equal(allowed, new McpSettings { AllowedOrigins = ["https://ai.example.com/"] }.AllowsOrigin(origin));
        }
    }
}

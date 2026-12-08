using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Moq;
using NordvikManager.Agents;
using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Services.Agents;
using Xunit;

namespace NordvikManager.Tests.Agents
{
    // /mcp as the native server serves it (McpSetup, AgentTokenAuthenticationHandler), with the
    // token lookup and the tools faked: tokens and tools have their own tests.
    public class McpEndpointTests : IAsyncLifetime
    {
        private const string GoodToken = "nmat_good-token-0123456789abcdef";
        private const string ClientOrigin = "http://localhost:3000";

        private readonly Guid gameId = Guid.NewGuid();
        private readonly PlayerDTO actor = new() { Id = Guid.NewGuid(), Name = "Familiar", IsAgent = true };
        private readonly FakeCatalog catalog = new();
        private WebApplication app = null!;
        private HttpClient http = null!;

        public async Task InitializeAsync()
        {
            var mediator = new Mock<IMediator>();
            mediator.Setup(m => m.Send(It.IsAny<ResolveAgentTokenCommand>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((ResolveAgentTokenCommand c, CancellationToken _) => c.Token == GoodToken
                    ? new AgentTokenIdentity { TokenId = Guid.NewGuid(), TokenName = "Claude", GameId = gameId, Player = actor, OwnerName = "Alice" }
                    : null);

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton(mediator.Object);
            builder.Services.AddSingleton<IAgentToolCatalog>(catalog);
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddNordvikMcp(builder.Services.AddAuthentication(), new[] { ClientOrigin });

            app = builder.Build();
            app.UseRouting();
            app.UseNordvikMcpOriginGuard();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseNordvikMcpRateLimit();
            app.MapNordvikMcp();
            await app.StartAsync();
            http = app.GetTestClient();
        }

        public async Task DisposeAsync() => await app.DisposeAsync();

        private async Task<McpClient> Connect(string token = GoodToken)
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
            }, http, NullLoggerFactory.Instance, ownsHttpClient: false);
            return await McpClient.CreateAsync(transport);
        }

        private Task<HttpResponseMessage> RawPost(string? token, string? origin = null, string? host = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""", Encoding.UTF8, "application/json"),
            };
            request.Headers.Accept.ParseAdd("application/json, text/event-stream");
            if (token != null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (origin != null)
                request.Headers.Add("Origin", origin);
            if (host != null)
                request.Headers.Host = host;
            return http.SendAsync(request);
        }

        [Fact]
        public async Task Mcp_ListsTheCatalogsTools_WithReadOnlyAndDestructiveHints()
        {
            await using var client = await Connect();

            var tools = await client.ListToolsAsync();

            Assert.Equal(new[] { "drop_it", "read_it", "send_it" }, tools.Select(t => t.Name).OrderBy(n => n));
            Assert.True(tools.Single(t => t.Name == "read_it").ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.False(tools.Single(t => t.Name == "send_it").ProtocolTool.Annotations?.ReadOnlyHint);
            // Clients ask the user before a destructive tool runs.
            Assert.True(tools.Single(t => t.Name == "drop_it").ProtocolTool.Annotations?.DestructiveHint);
            Assert.False(tools.Single(t => t.Name == "send_it").ProtocolTool.Annotations?.DestructiveHint);
            Assert.Equal("object", tools.Single(t => t.Name == "send_it").JsonSchema.GetProperty("type").GetString());
            // The list is the token's player's: only the tools that can work for them.
            var listed = Assert.Single(catalog.ListedFor);
            Assert.Same(actor, listed.Actor);
            Assert.Equal(gameId, listed.GameId);
        }

        [Fact]
        public async Task Mcp_CallsATool_AsTheTokensPlayer_InItsGame()
        {
            await using var client = await Connect();

            var result = await client.CallToolAsync("send_it", new Dictionary<string, object?> { ["text"] = "hello" });

            Assert.NotEqual(true, result.IsError);
            Assert.Equal("sent hello", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
            var (tool, call, args) = Assert.Single(catalog.Calls);
            Assert.Equal("send_it", tool);
            Assert.Equal(gameId, call.GameId);
            Assert.Same(actor, call.Actor);
            Assert.Equal(AgentOrigin.Mcp, call.Origin);
            Assert.Equal("Alice (Claude)", call.InitiatedBy);
            Assert.Equal("hello", args.GetProperty("text").GetString());
        }

        [Fact]
        public async Task Mcp_GivesAToolsRefusal_AsAnErrorResult()
        {
            await using var client = await Connect();

            var result = await client.CallToolAsync("nope");

            Assert.True(result.IsError);
            Assert.Equal("There is no tool named \"nope\".", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("nmat_revoked-or-unknown-012345")]
        [InlineData("eyJhbGciOiJIUzI1NiJ9.not-an-agent-token")]
        public async Task Mcp_WithoutAWorkingToken_Is401(string? token)
        {
            var response = await RawPost(token);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Empty(catalog.Calls);
        }

        [Fact]
        public async Task Mcp_FromAnotherSitesPage_Is403_EvenWithAToken()
        {
            var response = await RawPost(GoodToken, origin: "https://evil.example");
            var withoutToken = await RawPost(null, origin: "https://evil.example");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, withoutToken.StatusCode);
        }

        [Fact]
        public async Task Mcp_FromARebindingPage_Is403_ThoughOriginAndHostMatch()
        {
            // evil.example now resolves to this server: the browser sends its own name in both.
            var response = await RawPost(GoodToken, origin: "http://evil.example:8213", host: "evil.example:8213");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [Theory]
        [InlineData("http://localhost:8213", "localhost:8213")]
        [InlineData("http://127.0.0.1:8213", "127.0.0.1:8213")]
        [InlineData("http://192.168.1.20:8213", "192.168.1.20:8213")]
        public async Task Mcp_FromAPageOnTheServersOwnAddress_IsAllowed(string origin, string host)
        {
            var response = await RawPost(GoodToken, origin: origin, host: host);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Fact]
        public async Task Mcp_FromTheServersOwnClient_IsAllowed()
        {
            var response = await RawPost(GoodToken, origin: ClientOrigin);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        private sealed class FakeCatalog : IAgentToolCatalog
        {
            public List<(string Tool, AgentCall Call, JsonElement Args)> Calls { get; } = new();

            public IReadOnlyList<IAgentTool> Tools { get; } = new IAgentTool[] { new FakeTool("read_it", true), new FakeTool("send_it", false), new FakeTool("drop_it", false) { Destructive = true } };

            public List<AgentCall> ListedFor { get; } = new();

            public Task<IReadOnlyList<IAgentTool>> ToolsForAsync(AgentCall call, CancellationToken cancellationToken = default)
            {
                ListedFor.Add(call);
                return Task.FromResult(Tools);
            }

            public Task<AgentToolResult> RunAsync(string toolName, AgentCall call, JsonElement args, CancellationToken cancellationToken = default)
            {
                Calls.Add((toolName, call, args.Clone()));
                return Task.FromResult(Tools.Any(t => t.Name == toolName)
                    ? AgentToolResult.Ok("sent " + (args.TryGetProperty("text", out var text) ? text.GetString() : ""))
                    : AgentToolResult.Error($"There is no tool named \"{toolName}\"."));
            }
        }

        private sealed class FakeTool : IAgentTool
        {
            public FakeTool(string name, bool readOnly) { Name = name; ReadOnly = readOnly; }
            public string Name { get; }
            public string Description => "A test tool.";
            public JsonObject InputSchema => AgentArgs.Schema(("text", "string", "Text.", false));
            public bool ReadOnly { get; }
            public bool Destructive { get; init; }
            public Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args) => throw new NotSupportedException();
        }
    }
}

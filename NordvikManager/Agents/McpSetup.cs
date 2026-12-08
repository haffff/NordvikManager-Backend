using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using NordvikManager.Services.Agents;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.RateLimiting;

namespace NordvikManager.Agents
{
    /// <summary>
    /// The MCP endpoint (/mcp, Streamable HTTP, stateless): a user's own AI client (Claude Desktop
    /// or Code, VS Code Copilot, Cursor...) acts in one game as one player, with an agent token
    /// (<see cref="AgentTokenAuthenticationHandler"/>). Its tools are <see cref="IAgentToolCatalog"/>'s,
    /// the same the in-game assistant uses. Native server only: the browser host can't take connections.
    /// </summary>
    public static class McpSetup
    {
        public const string Path = "/mcp";
        public const string RateLimitPolicy = "mcp";
        /// <summary>Requests one token may make per minute.</summary>
        public const int RequestsPerMinute = 120;

        private static readonly JsonElement EmptyArgs = JsonDocument.Parse("{}").RootElement.Clone();

        public static IServiceCollection AddNordvikMcp(this IServiceCollection services, AuthenticationBuilder authentication, string[] clientOrigins)
        {
            authentication.AddScheme<AuthenticationSchemeOptions, AgentTokenAuthenticationHandler>(AgentTokenAuthenticationHandler.SchemeName, _ => { });
            services.AddAuthorization(options => options.AddPolicy(AgentTokenAuthenticationHandler.PolicyName, policy =>
            {
                policy.AuthenticationSchemes.Add(AgentTokenAuthenticationHandler.SchemeName);
                policy.RequireAuthenticatedUser();
            }));
            services.AddSingleton(new McpOriginGuardMiddleWare(clientOrigins));
            services.AddSingleton<NordvikManager.Api.IMcpConnection, McpConnection>();

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirst(AgentTokenAuthenticationHandler.TokenIdClaim)?.Value
                        ?? context.Connection.RemoteIpAddress?.ToString() ?? string.Empty,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            });

            services.AddMcpServer(options =>
                {
                    options.ServerInfo = new Implementation
                    {
                        Name = "nordvik-manager",
                        Title = "Nordvik Manager",
                        Version = typeof(McpSetup).Assembly.GetName().Version?.ToString() ?? "1.0.0",
                    };
                    options.ServerInstructions =
                        "You are connected to one tabletop RPG game on a Nordvik Manager GM server, acting as one player " +
                        "(the user's own, or an AI player the GM added). You can do exactly what that player may: start with " +
                        "get_game_overview. Everyone in the game sees what you post in chat, marked as AI. Changes need the game " +
                        "to be running (the GM started it). Never claim to have done something a tool refused. To change " +
                        "the game's colours or look, write a stylesheet (write_material, .css) and add it with " +
                        "update_game_settings { customStylesheets }: those tools describe the colour variables.";
                })
                .WithHttpTransport(options => options.Stateless = true)
                .WithListToolsHandler(ListToolsAsync)
                .WithCallToolHandler(CallToolAsync);
            return services;
        }

        /// <summary>Refuses other sites' pages on /mcp: call before UseAuthentication, so no token is looked up for them.</summary>
        public static IApplicationBuilder UseNordvikMcpOriginGuard(this IApplicationBuilder app) =>
            app.UseWhen(context => context.Request.Path.StartsWithSegments(Path),
                branch => branch.UseMiddleware<McpOriginGuardMiddleWare>());

        /// <summary>The per-token rate limit: call after UseAuthorization, which sets the token's identity.</summary>
        public static IApplicationBuilder UseNordvikMcpRateLimit(this IApplicationBuilder app) => app.UseRateLimiter();

        public static void MapNordvikMcp(this IEndpointRouteBuilder endpoints)
        {
            endpoints.MapMcp(Path)
                .RequireAuthorization(AgentTokenAuthenticationHandler.PolicyName)
                .RequireRateLimiting(RateLimitPolicy);
        }

        // Only the tools this token's player may use now (each costs the model context); calls are checked again.
        private static async ValueTask<ListToolsResult> ListToolsAsync(RequestContext<ListToolsRequestParams> context, CancellationToken cancellationToken)
        {
            var services = Services(context);
            var identity = AgentTokenAuthenticationHandler.IdentityOf(services.GetRequiredService<IHttpContextAccessor>().HttpContext);
            if (identity == null)
                return new ListToolsResult { Tools = new List<Tool>() };
            var tools = await services.GetRequiredService<IAgentToolCatalog>().ToolsForAsync(
                new AgentCall { GameId = identity.GameId, Actor = identity.Player, Origin = AgentOrigin.Mcp }, cancellationToken);
            return new ListToolsResult { Tools = tools.Select(ToMcpTool).ToList() };
        }

        private static async ValueTask<CallToolResult> CallToolAsync(RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
        {
            var services = Services(context);
            var identity = AgentTokenAuthenticationHandler.IdentityOf(services.GetRequiredService<IHttpContextAccessor>().HttpContext);
            if (identity == null)
                return Text("Not connected to a game: the AI connection token is missing or no longer works.", isError: true);

            var args = context.Params?.Arguments is { } given ? JsonSerializer.SerializeToElement(given) : EmptyArgs;
            var result = await services.GetRequiredService<IAgentToolCatalog>().RunAsync(
                context.Params?.Name ?? string.Empty,
                new AgentCall
                {
                    GameId = identity.GameId,
                    Actor = identity.Player,
                    Origin = AgentOrigin.Mcp,
                    InitiatedBy = $"{identity.OwnerName} ({identity.TokenName})",
                },
                args,
                cancellationToken);
            return Text(result.Text, result.IsError);
        }

        public static Tool ToMcpTool(IAgentTool tool) => new()
        {
            Name = tool.Name,
            Description = tool.Description,
            InputSchema = JsonSerializer.SerializeToElement(tool.InputSchema),
            Annotations = new ToolAnnotations { ReadOnlyHint = tool.ReadOnly, DestructiveHint = tool.Destructive, OpenWorldHint = false },
        };

        private static CallToolResult Text(string text, bool isError) => new()
        {
            Content = new List<ContentBlock> { new TextContentBlock { Text = text } },
            IsError = isError,
        };

        private static IServiceProvider Services(MessageContext context) => context.Services ?? context.Server.Services!;
    }
}

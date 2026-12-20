using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NordvikManager.Services.Implementations;
using NordvikManager.WebSockets.Core;
using System.Text.Json;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NordvikManager.Application.Exceptions;
using NordvikManager.WebRTC;

namespace NordvikManager.Services.Agents
{
    public interface IAgentToolCatalog
    {
        IReadOnlyList<IAgentTool> Tools { get; }
        /// <summary>
        /// The tools this caller may use now, for the model's tool list: without the game-building
        /// ones while the game doesn't allow AI changes, and without the ones for who runs the game
        /// for anyone else. Each tool costs the model context, so it's offered only when it can work.
        /// </summary>
        Task<IReadOnlyList<IAgentTool>> ToolsForAsync(AgentCall call, CancellationToken cancellationToken = default);
        /// <summary>Runs a tool for the call; never throws for the model's mistakes or refusals (an error result instead).</summary>
        Task<AgentToolResult> RunAsync(string toolName, AgentCall call, JsonElement args, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// The tools an AI may use in a game, shared by the MCP endpoint and the in-game assistant.
    /// Each call runs in its own scope; every call is written to the game's event log (GMs
    /// see what AIs did, and for whom).
    /// </summary>
    public sealed class AgentToolCatalog : IAgentToolCatalog
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILobbyRegistry _lobbies;
        private readonly ILogger<AgentToolCatalog> _logger;
        private readonly Dictionary<string, IAgentTool> _byName;

        public AgentToolCatalog(IEnumerable<IAgentTool> tools, IServiceScopeFactory scopeFactory, ILobbyRegistry lobbies, ILogger<AgentToolCatalog> logger)
        {
            Tools = tools.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
            _byName = Tools.ToDictionary(t => t.Name, StringComparer.Ordinal);
            _scopeFactory = scopeFactory;
            _lobbies = lobbies;
            _logger = logger;
        }

        public IReadOnlyList<IAgentTool> Tools { get; }

        public const string RunsGameOnlyRefusal = "Only who runs the game (the GM, co-GMs) may use this.";

        public async Task<IReadOnlyList<IAgentTool>> ToolsForAsync(AgentCall call, CancellationToken cancellationToken = default)
        {
            if (call.Actor?.Id == null || call.Actor.System == true)
                return Array.Empty<IAgentTool>();
            using var scope = _scopeFactory.CreateScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var switches = await mediator.Send(new NordvikManager.Application.Commands.Agent.GetAiSwitchesCommand { GameId = call.GameId }, cancellationToken);
            var runsGame = await RunsGameAsync(mediator, call, cancellationToken);
            return Tools.Where(t => (switches.GameChanges || !t.ChangesGame) && (runsGame || !t.RunsGameOnly)).ToList();
        }

        /// <summary>The owner, or a player with Edit on the game (a co-GM).</summary>
        private static async Task<bool> RunsGameAsync(IMediator mediator, AgentCall call, CancellationToken cancellationToken) =>
            call.Actor.IsOwner == true || await mediator.Send(new NordvikManager.Application.Commands.Security.CheckPermissions.CheckPermissionsCommand
            {
                Player = call.Actor,
                EntityId = call.GameId,
                RequiredPermission = NordvikManager.Domain.Enums.Permission.Edit,
            }, cancellationToken);

        public async Task<AgentToolResult> RunAsync(string toolName, AgentCall call, JsonElement args, CancellationToken cancellationToken = default)
        {
            _lobbies.Games.TryGetValue(call.GameId, out var lobby);
            // Every refusal goes to the game's event log, these early ones too.
            AgentToolResult Refuse(string text)
            {
                var result = AgentToolResult.Error(text);
                Log(lobby, call, toolName ?? string.Empty, args, result);
                return result;
            }

            if (!_byName.TryGetValue(toolName ?? string.Empty, out var tool))
                return Refuse($"There is no tool named \"{AgentJson.Clip(toolName, 100)}\".");
            if (call.Actor?.Id == null || call.Actor.System == true)
                return Refuse("No player to act as.");

            using var scope = _scopeFactory.CreateScope();
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            // The game's AI switches, on every call: switched off, nothing runs (MCP and /ai alike).
            var switches = await mediator.Send(new NordvikManager.Application.Commands.Agent.GetAiSwitchesCommand { GameId = call.GameId }, cancellationToken);
            if (switches.RefusalFor(call.Actor.IsAgent) is { } off)
                return Refuse(off);
            if (tool.ChangesGame && !switches.GameChanges)
                return Refuse(NordvikManager.Application.Commands.Agent.AiSwitches.GameChangesOff);
            if (tool.RunsGameOnly && !await RunsGameAsync(mediator, call, cancellationToken))
                return Refuse(RunsGameOnlyRefusal);
            var context = new AgentToolContext(call, mediator, lobby, switches.GameChanges);

            AgentToolResult result;
            try
            {
                result = await tool.RunAsync(context, args);
            }
            catch (Exception e) when (e is AgentToolException or GameRefusedException)
            {
                result = AgentToolResult.Error(e.Message);
            }
            catch (PermissionException)
            {
                result = AgentToolResult.Error($"{call.Actor.Name} isn't allowed to do this.");
            }
            catch (WrongArgumentsException e)
            {
                result = AgentToolResult.Error(e.Message);
            }
            catch (ResourceNotFoundException e)
            {
                result = AgentToolResult.Error(e.Message);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "AI tool {Tool} failed", toolName);
                result = AgentToolResult.Error("Something went wrong on the server; the GM can see it in the event log.");
                lobby?.EventLog.Log("Error", "AI", $"Tool {toolName} failed: {e.Message}", call.Actor.Name);
            }

            if (!tool.ReadOnly || result.IsError)
                Log(lobby, call, toolName!, args, result);
            return result;
        }

        private static void Log(GameLobby? lobby, AgentCall call, string toolName, JsonElement args, AgentToolResult result)
        {
            var who = call.Actor?.Name ?? "Someone";
            lobby?.EventLog.Log(result.IsError ? "Warning" : "Info", "AI",
                $"{who}'s AI ({call.Origin}): {AgentJson.Clip(toolName, 100)}" + (result.IsError ? $": {result.Text}" : ""),
                who,
                new { origin = call.Origin.ToString(), initiatedBy = call.InitiatedBy, tool = AgentJson.Clip(toolName, 100), args = AgentJson.Clip(args.ValueKind == JsonValueKind.Undefined ? null : args.GetRawText(), 2000) });
        }
    }
}

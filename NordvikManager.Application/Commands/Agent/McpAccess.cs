using NordvikManager.Application.Extension;
using NordvikManager.Application.Mapping;
using NordvikManager.Domain.Entities.Auth;
using NordvikManager.Domain.Entities.BattleMap;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Settings;
using Microsoft.EntityFrameworkCore;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>
    /// The server owner's say on users' own AI apps (MCP, agent tokens): Application Settings →
    /// Server → MCP (McpServerSettings). Checked where a token is made and on every request with
    /// one, so turning it off (or GM-only) stops tokens already made, until it's back on.
    /// Above each game's AI switches (AiSwitches), which a GM sets per game.
    /// </summary>
    public static class McpAccess
    {
        public const string Off = "Connecting AI apps is off on this server: its owner turns it on in Application Settings → Server → MCP.";
        public const string GmOnly = "On this server only GMs may connect AI apps to a game (Application Settings → Server → MCP).";

        /// <summary>Why <paramref name="me"/> may not connect an AI app to <paramref name="game"/> (Players loaded), or null when they may.</summary>
        public static string? RefusalFor(McpServerSettings mcp, GameModel game, PlayerModel? me) =>
            !mcp.Enabled ? Off
            : mcp.GmOnly && (me == null || !game.IsRunBy(me.Id)) ? GmOnly
            : null;
    }

    /// <summary>Whether the caller may connect an AI app to the game, and the server's MCP settings, for the AI tab.</summary>
    public class McpAccessDTO
    {
        public bool Enabled { get; set; }
        public bool GmOnly { get; set; }
        public bool Allowed { get; set; }
        public string? Reason { get; set; }
    }

    public class GetMcpAccessCommand : CommandBase<McpAccessDTO>
    {
        public User? User { get; set; }
        public Guid GameId { get; set; }
    }

    internal class GetMcpAccessCommandHandler : HandlerBase<GetMcpAccessCommand, McpAccessDTO>
    {
        private readonly IServerSettingsStore store;

        public GetMcpAccessCommandHandler(IDbContext dbContext, IMapper mapper, IServerSettingsStore store) : base(dbContext, mapper)
        {
            this.store = store;
        }

        public override async Task<McpAccessDTO> Handle(GetMcpAccessCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            var mcp = store.Load().Mcp;
            var game = await dbContext.Games.Include(g => g.Players)
                .FirstOrDefaultAsync(g => g.Id == request.GameId, cancellationToken);
            var reason = game == null ? "Game not found." : McpAccess.RefusalFor(mcp, game, game.PlayerOfUser(request.User?.Id));
            return new McpAccessDTO { Enabled = mcp.Enabled, GmOnly = mcp.GmOnly, Allowed = reason == null, Reason = reason };
        }
    }
}

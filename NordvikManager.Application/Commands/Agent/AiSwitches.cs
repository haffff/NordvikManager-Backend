using Microsoft.EntityFrameworkCore;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>
    /// A game's two AI switches (Settings > Game > AI), game properties like the other settings,
    /// off unless "true": AI is opt-in per game.
    /// <list type="bullet">
    /// <item><c>enableLlms</c>: any AI at all: the /ai assistant, MCP connections (agent tokens) and their tools.</item>
    /// <item><c>enableAiPlayers</c>: AI players (agent players): adding them, and any AI acting as one.</item>
    /// <item><c>allowAiGameChanges</c>: the tools that build and change the game (tokens, cards, maps, turn
    /// order, layouts, actions, settings: <c>IAgentTool.ChangesGame</c>); without it an AI only plays.</item>
    /// </list>
    /// </summary>
    public static class AiSwitches
    {
        public const string LlmsProperty = "enableLlms";
        public const string AiPlayersProperty = "enableAiPlayers";
        public const string GameChangesProperty = "allowAiGameChanges";

        public const string LlmsOff = "AI is switched off in this game: a GM turns it on in Settings → Game → AI.";
        public const string AiPlayersOff = "AI players are switched off in this game: a GM turns them on in Settings → Game → AI.";
        public const string GameChangesOff = "AIs may not change this game (only play in it): a GM allows it in Settings → Game → AI.";

        /// <summary>The switches' properties: only a GM sets them, by hand, never an AI.</summary>
        public static bool IsSwitch(string? propertyName) =>
            string.Equals(propertyName, LlmsProperty, StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, AiPlayersProperty, StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, GameChangesProperty, StringComparison.OrdinalIgnoreCase);

        public static async Task<AiSwitchesDTO> ReadAsync(IDbContext dbContext, Guid gameId, CancellationToken cancellationToken = default)
        {
            var values = await dbContext.Properties
                .Where(p => p.ParentID == gameId && (p.Name == LlmsProperty || p.Name == AiPlayersProperty || p.Name == GameChangesProperty))
                .Select(p => new { p.Name, p.Value })
                .ToListAsync(cancellationToken);
            bool On(string name) => values.Any(v => v.Name == name && string.Equals(v.Value?.Trim(), "true", StringComparison.OrdinalIgnoreCase));
            return new AiSwitchesDTO { Llms = On(LlmsProperty), AiPlayers = On(AiPlayersProperty), GameChanges = On(GameChangesProperty) };
        }
    }

    public class AiSwitchesDTO
    {
        public bool Llms { get; set; }
        public bool AiPlayers { get; set; }
        public bool GameChanges { get; set; }

        /// <summary>Why an AI may not act as this player now, or null when it may.</summary>
        public string? RefusalFor(bool actsAsAgentPlayer) =>
            !Llms ? AiSwitches.LlmsOff : actsAsAgentPlayer && !AiPlayers ? AiSwitches.AiPlayersOff : null;
    }

    public class GetAiSwitchesCommand : CommandBase<AiSwitchesDTO>
    {
        public Guid GameId { get; set; }
    }

    internal class GetAiSwitchesCommandHandler : HandlerBase<GetAiSwitchesCommand, AiSwitchesDTO>
    {
        public GetAiSwitchesCommandHandler(IDbContext dbContext, IMapper mapper) : base(dbContext, mapper)
        {
        }

        public override async Task<AiSwitchesDTO> Handle(GetAiSwitchesCommand request, CancellationToken cancellationToken)
        {
            await base.Handle(request, cancellationToken);
            return await AiSwitches.ReadAsync(dbContext, request.GameId, cancellationToken);
        }
    }
}

using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;

namespace NordvikManager.Application.Commands.BattleMap.GetGame
{
    public class GetGameCommandResponse
    {
        public Guid Id { get; set; }
        public PlayerDTO? Master { get; set; }
        public List<MapDTO>? Maps { get; set; }
        public List<PlayerDTO>? Players { get; set; }
        public string? Name { get; set; }
        public MapDTO? SelectedMap { get; set; }
        public LayoutDTO DefaultLayout { get; set; }
        public List<LayoutDTO> Layouts { get; set; }
        public Permission? Permission { get; set; }
        public List<BattleMapDto> BattleMaps { get; set; }
        public bool RequirePassword { get; set; }
        public object Properties { get; internal set; }

        public bool? UseSquaredSystem { get; set; }
        public int? BaseDistancePerSquare { get; set; }
        public string BaseDistanceUnit { get; set; }
        public string? CentralSessionId { get; set; }

        // Per-game layout toggles (property-backed; absent => false).
        public bool DisallowPlayerLayouts { get; set; }
        public bool SaveLayoutOnExit { get; set; }

        /// <summary>The game's AI switches (AiSwitches): any AI at all, and AI players.</summary>
        public bool EnableLlms { get; set; }
        public bool EnableAiPlayers { get; set; }
        public bool AllowAiGameChanges { get; set; }

        /// <summary>The caller runs this server (may link its files).</summary>
        public bool IsLocalAdmin { get; set; }
    }
}

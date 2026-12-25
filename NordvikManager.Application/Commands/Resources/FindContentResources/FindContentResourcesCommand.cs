namespace NordvikManager.Application.Commands.Resources.FindContentResources
{
    /// <summary>The game's materials that were added from these items of Central's shared content: item id → material id.</summary>
    public class FindContentResourcesCommand : CommandBase<Dictionary<string, Guid>>
    {
        public Guid GameId { get; set; }
        public IReadOnlyCollection<string> ContentIds { get; set; } = Array.Empty<string>();
    }
}

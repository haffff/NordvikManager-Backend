namespace NordvikManager.Application.Commands.Player.GetBannedUsers
{
    /// <summary>Everyone banned from this server, most recently banned first.</summary>
    public class GetBannedUsersCommand : CommandBase<List<BannedUserDTO>>
    {
    }

    public class BannedUserDTO
    {
        public string CentralServerUserId { get; set; } = string.Empty;
        public DateTime BannedAt { get; set; }
    }
}

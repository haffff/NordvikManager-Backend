using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Client Command step. Old RunClientCommand and FireClientMediator steps run as it (StepAliases).
    public class ClientCommandStepData
    {
        [Options("Run", "Reply", "Event")]
        [DefaultValue("Run")]
        [Description("Run a command of a panel in a player's browser; Reply to the card that started this action (it passed its panel as replyTo); or send an Event to cards that listen for it.")]
        public string? Operation { get; set; }

        [ShowIf("Operation", "Run")]
        [Description("Panel to run the command in (e.g. \"BattleMap_token\").")]
        public string? Panel { get; set; }

        [ShowIf("Operation", "Run")]
        [Description("Command to run on that panel (e.g. \"CreateToken\").")]
        public string? Command { get; set; }

        [ShowIf("Operation", "Event")]
        [Description("Name of the event.")]
        public string? EventName { get; set; }

        [ShowIf("Operation", "Run|Event")]
        [UIType("playerid")]
        [Description("Player to send it to. Pick one, or type a name / ID / %variable%. Leave empty for everyone: beware that every connected browser then runs the command (e.g. each one makes a token).")]
        public string? Player { get; set; }

        [Description("JSON data to send along. Supports %variable% substitution; put object and list variables in without quotes, as they're already JSON.")]
        public string? Data { get; set; }
    }
}

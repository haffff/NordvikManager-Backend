using NordvikManager.Models;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    public class DelayStepData
    {
        [Description("How long to wait before the next step, in milliseconds (max 60000).")]
        public string Milliseconds { get; set; }
    }

    public class LogStepData
    {
        [Description("Text written to the game event log. Supports %variable% substitution.")]
        public string Message { get; set; }

        [Description("'Info' (default), 'Warning' or 'Error'.")]
        public string? Level { get; set; }
    }
}

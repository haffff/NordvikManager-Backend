#nullable enable annotations
using NordvikManager.Application.Services.Implementations.ChatTemplates;
using System.Collections.Generic;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>The button a chat message can carry (Roll Dice and Send Chat), which runs an action when clicked.</summary>
    public static class FollowUpActions
    {
        /// <summary>The button, or null without an action name. Each "name=value" line of <paramref name="argumentLines"/> is one argument it sends.</summary>
        public static ActionItemTemplate[] Build(string? actionName, string? label, string? argumentLines)
        {
            if (string.IsNullOrWhiteSpace(actionName))
                return null;

            var args = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(argumentLines))
            {
                foreach (var line in argumentLines.Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed)) continue;

                    var eqIdx = trimmed.IndexOf('=');
                    if (eqIdx <= 0) continue;

                    var name  = trimmed[..eqIdx].Trim();
                    var value = trimmed[(eqIdx + 1)..].Trim();
                    if (!string.IsNullOrEmpty(name))
                        args[name] = value;
                }
            }

            return new[]
            {
                new ActionItemTemplate
                {
                    Label      = !string.IsNullOrWhiteSpace(label) ? label : "Roll",
                    ActionName = actionName,
                    Args       = args,
                },
            };
        }
    }
}

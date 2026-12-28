using NordvikManager.Application.Commands.Properties.Proxy;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using MediatR;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class SendRequestActionStep : IActionStepDefinition
    {
        public string Name => "Send Request";
        public string Value => "SendRequest";
        public IReadOnlyList<string> Keywords => new[] { "web", "http", "api", "download", "url" };
        public string Category => StepCategories.Advanced;
        public string Description => "Sends an HTTP request to an external URL. Protected properties can be injected into the body or used as a Bearer token. Protected values are never returned to the caller.";
        public string? Summary => "Request[ {HttpMethod}] {TargetUrl}[ → {Output}]";
        public Type DataType => typeof(SendRequestStepData);

        public async Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<SendRequestStepData>();

            if (string.IsNullOrWhiteSpace(stepData.TargetUrl) || string.IsNullOrWhiteSpace(stepData.Output))
                return;            // Resolve ParentId — can be a variable name or a literal Guid string.
            // Falls back to the game ID when not provided or unresolvable.
            Guid parentId = gameLobby.GameId;
            if (!string.IsNullOrWhiteSpace(stepData.ParentId))
            {
                if (variables.TryGetValue(stepData.ParentId, out var parentVar) && parentVar is Guid parentGuid)
                    parentId = parentGuid;
                else if (!Guid.TryParse(stepData.ParentId, out parentId))
                    parentId = gameLobby.GameId;
            }

            // Parse comma-separated protected property names
            string[] protectedNames = null;
            if (!string.IsNullOrWhiteSpace(stepData.IncludeProtectedPropertyNames))
            {
                protectedNames = stepData.IncludeProtectedPropertyNames
                    .Split(',')
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .ToArray();
            }

            // Resolve optional extra body from a variable
            Dictionary<string, object> extraBody = null;
            if (!string.IsNullOrWhiteSpace(stepData.ExtraBodyVariable)
                && variables.TryGetValue(stepData.ExtraBodyVariable, out var extraVar)
                && extraVar is Dictionary<string, object> extraDict)
            {
                extraBody = extraDict;
            }

            // Whose request this is decides which addon's network holds it: without the engine's
            // context (overwritten, or run outside an action) it can't be told, so it doesn't go out.
            var run = ActionRunContext.Of(variables);
            if (run == null)
            {
                variables[stepData.Output] = new ProxyCommandResult { Success = false, StatusCode = 0, Reason = ProxyReasons.UndeclaredHost };
                return;
            }

            var command = new ProxyCommand
            {
                Player = gameLobby.SystemPlayer,
                ActionId = run.ActionId,
                CallerActionIds = run.CallerActionIds,
                TargetUrl = stepData.TargetUrl,
                HttpMethod = stepData.HttpMethod ?? "POST",
                ParentID = parentId,
                IncludeProtectedPropertyNames = protectedNames,
                BearerTokenPropertyName = stepData.BearerTokenPropertyName,
                ExtraBody = extraBody != null
                    ? extraBody.ToDictionary(kvp => kvp.Key, kvp => (object)kvp.Value)
                    : null,
            };

            ProxyCommandResult result;
            try
            {
                result = await mediator.Send(command);
            }
            catch (Exception ex)
            {
                // ProxyCommandHandler already reports HTTP-level failures (4xx/5xx) without
                // throwing. This only catches network-level failures (DNS, connection refused,
                // timeout) so downstream steps (e.g. an If branching on Output.Success) still
                // run instead of the whole action silently faulting with no step ever observing
                // the failure.
                result = new ProxyCommandResult { Success = false, StatusCode = 0, ResponseBody = ex.Message, Reason = ProxyReasons.NetworkError };
            }

            variables[stepData.Output] = result;

            // Refused here (not answered with an error by the other side): GMs are told why.
            if (result.Reason != null && result.Reason != ProxyReasons.NetworkError)
                await AddonNetworkNotice.SendAsync(mediator, gameLobby, run, stepData.TargetUrl, result.Reason);
        }
    }
}

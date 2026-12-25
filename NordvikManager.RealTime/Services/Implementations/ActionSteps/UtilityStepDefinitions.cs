using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionBody;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Interfaces;
using MediatR;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    public class DelayStepDefinition : IActionStepDefinition
    {
        public const int MaxMilliseconds = 60_000;

        public string Name => "Delay";
        public string Value => "Delay";
        public IReadOnlyList<string> Keywords => new[] { "wait", "pause", "later" };
        public string Category => StepCategories.Logic;
        public string Description => $"Waits before running the next step (up to {MaxMilliseconds / 1000} seconds).";
        public string? Summary => "Wait {Milliseconds} ms";
        public Type DataType => typeof(DelayStepData);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<DelayStepData>();
            if (!int.TryParse(stepData.Milliseconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) || ms < 0)
                throw new ActionProcessException($"Delay: 'Milliseconds' value '{stepData.Milliseconds}' is not a non-negative whole number.");

            return Task.Delay(Math.Min(ms, MaxMilliseconds));
        }
    }

    public class LogStepDefinition : IActionStepDefinition
    {
        public string Name => "Log";
        public string Value => "Log";
        public string Category => StepCategories.Logic;
        public string Description => "Writes a message to the game event log — useful for debugging actions.";
        public string? Summary => "Log {Message}";
        public Type DataType => typeof(LogStepData);

        public Task Execute(IMediator mediator, Dictionary<string, object> variables, GameLobby gameLobby, ActionStep step)
        {
            var stepData = step.Data.ToObject<LogStepData>();
            var level = stepData.Level?.Trim().ToLowerInvariant() switch
            {
                "warning" or "warn" => "Warning",
                "error" => "Error",
                _ => "Info",
            };

            variables.TryGetValue("actionName", out var actionName);
            gameLobby.EventLog.Log(level, "Action", stepData.Message ?? string.Empty,
                details: new { actionName });
            return Task.CompletedTask;
        }
    }
}

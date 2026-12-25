using NordvikManager.Application.Exceptions;
using NordvikManager.WebSockets;
using System;
using System.Linq;

namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>Sends a command to the player a step's Player argument names (by name or id), or to everyone when it's empty.</summary>
    internal static class ClientSend
    {
        public static void ToPlayerOrAll(GameLobby gameLobby, WebSocketCommand command, string? player, string step)
        {
            if (string.IsNullOrWhiteSpace(player))
            {
                gameLobby.Broadcast(command, gameLobby.SystemPlayer);
                return;
            }

            var given = player.Trim();
            var target = gameLobby.ConnectedPlayers.Keys.FirstOrDefault(x =>
                    string.Equals(x.Name?.Trim(), given, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(x.Id?.ToString(), given, StringComparison.OrdinalIgnoreCase))
                ?? throw new ActionProcessException($"{step}: player '{player}' is not connected.");
            gameLobby.SendToPlayer(command, target);
        }
    }
}

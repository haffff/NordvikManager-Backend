using System.Security.Cryptography;
using System.Text;
using NordvikManager.Domain.Entities;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>Making and recognising agent tokens: "nmat_" + 32 random bytes, stored as SHA-256.</summary>
    public static class AgentTokens
    {
        public const string Prefix = "nmat_";
        /// <summary>Tokens one user may have working in one game at a time.</summary>
        public const int MaxPerUserAndGame = 10;
        public const int MaxLifetimeDays = 365;

        public static string NewToken() =>
            Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static string Hash(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

        public static bool LooksLikeToken(string? token) =>
            token != null && token.StartsWith(Prefix, StringComparison.Ordinal) && token.Length is > 20 and < 200;

        public static bool IsLive(this AgentTokenModel token, DateTime now) =>
            !token.Revoked && (token.ExpiresAt == null || token.ExpiresAt > now);
    }
}

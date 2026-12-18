using NordvikManager.Services.Interfaces;
using System;
using System.IdentityModel.Tokens.Jwt;
using System.Threading.Tasks;

namespace NordvikManager.Api
{
    /// <summary>The caller's Central access token, kept in their cookies by this server.</summary>
    public static class CentralTokenCookies
    {
        /// <summary>
        /// Returns the current CentralToken if still valid (> 1 min remaining).
        /// If expired, silently refreshes using the stored CentralRefreshToken cookie
        /// and updates the cookie before returning the new value.
        /// Returns null only if no token and no refresh token are available.
        /// </summary>
        public static async Task<string?> GetOrRefreshAsync(ApiContext context, ICentralServerService centralServer)
        {
            var token = context.ReadCookie("CentralToken");

            if (!string.IsNullOrEmpty(token))
            {
                var handler = new JwtSecurityTokenHandler();
                if (handler.CanReadToken(token))
                {
                    var jwt = handler.ReadJwtToken(token);
                    if (jwt.ValidTo > DateTime.UtcNow.AddMinutes(1))
                        return token;
                }
            }

            // Token missing or expired — attempt silent refresh.
            var refreshToken = context.ReadCookie("CentralRefreshToken");
            if (string.IsNullOrEmpty(refreshToken))
                return null;

            var tokens = await centralServer.RefreshTokenAsync(refreshToken);
            if (tokens == null)
                return null;

            context.Refreshed(tokens);
            return tokens.AccessToken;
        }
    }
}

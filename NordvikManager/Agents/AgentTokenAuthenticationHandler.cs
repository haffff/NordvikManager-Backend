using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using NordvikManager.Application.Commands.Agent;
using NordvikManager.Application.DataTransferObjects.Agent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

namespace NordvikManager.Agents
{
    /// <summary>
    /// The "AgentToken" scheme, used only by /mcp: <c>Authorization: Bearer nmat_…</c>, an agent
    /// token a user made in the game (api/Agent/tokens). Every request checks the token again
    /// (revoked, expired, user banned, player still theirs to drive). The resolved identity is in
    /// <see cref="HttpContext.Items"/> under <see cref="ItemKey"/>. No name claim, so nothing
    /// takes the request for a logged-in Central user.
    /// </summary>
    public sealed class AgentTokenAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "AgentToken";
        public const string PolicyName = "AgentPolicy";
        public const string ItemKey = "AgentIdentity";
        public const string TokenIdClaim = "agentTokenId";

        public AgentTokenAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        /// <summary>The request carries an agent token in its Authorization header.</summary>
        public static bool HasAgentToken(HttpRequest request) =>
            request.Headers.Authorization.ToString().StartsWith("Bearer " + AgentTokens.Prefix, System.StringComparison.OrdinalIgnoreCase);

        public static AgentTokenIdentity? IdentityOf(HttpContext? context) =>
            context?.Items[ItemKey] as AgentTokenIdentity;

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? header = Request.Headers.Authorization;
            if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", System.StringComparison.OrdinalIgnoreCase))
                return AuthenticateResult.NoResult();

            var token = header.Substring("Bearer ".Length).Trim();
            if (!AgentTokens.LooksLikeToken(token))
                return AuthenticateResult.Fail("Not an agent token.");

            var mediator = Context.RequestServices.GetRequiredService<IMediator>();
            var identity = await mediator.Send(new ResolveAgentTokenCommand { Token = token });
            if (identity == null)
                return AuthenticateResult.Fail("The agent token is unknown, revoked or expired, or no longer allowed to act as its player.");

            Context.Items[ItemKey] = identity;
            var claims = new[]
            {
                new Claim(TokenIdClaim, identity.TokenId.ToString()),
                new Claim("gameId", identity.GameId.ToString()),
                new Claim("playerId", identity.Player.Id?.ToString() ?? string.Empty),
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
            return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
        }

        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.Headers.WWWAuthenticate = "Bearer";
            await Response.WriteAsJsonAsync(new
            {
                error = "Connect with an AI connection token from the game (Connect an AI): Authorization: Bearer nmat_…",
            });
        }
    }
}

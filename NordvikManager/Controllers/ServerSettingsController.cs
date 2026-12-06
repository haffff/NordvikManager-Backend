using NordvikManager.Application.Commands.ServerSettings;
using NordvikManager.Infrastructure.Services.Settings;
using NordvikManager.Domain.Entities.Auth;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace NordvikManager.Controllers
{
    /// <summary>
    /// Settings the local admin changes from the lobby's Application Settings, saved to
    /// server-settings.json (appsettings is often read-only). Deployment settings stay in
    /// appsettings.
    /// </summary>
    [Route("api/[controller]")]
    [ApiController]
    [Authorize]
    public class ServerSettingsController : Controller
    {
        private readonly IMediator _mediator;

        public ServerSettingsController(IMediator mediator)
        {
            _mediator = mediator;
        }

        [HttpGet]
        public Task<IActionResult> Get() =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(new GetServerSettingsCommand())));

        /// <summary>Private hosts actions may reach (SendRequest, DownloadResource), e.g. a Trilium on localhost:8080.</summary>
        [HttpPut("proxy-allowed-private-hosts")]
        public Task<IActionResult> SetProxyAllowedPrivateHosts([FromBody] SetProxyAllowedPrivateHostsCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>Hosts addon cards and Html chat messages may load from (card sandbox CSP). Players see a change after they reload.</summary>
        [HttpPut("sandbox-allowed-origins")]
        public Task<IActionResult> SetSandboxAllowedOrigins([FromBody] SetSandboxAllowedOriginsCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>The addon registry and featured addons; null fields go back to appsettings.</summary>
        [HttpPut("addon-registry")]
        public Task<IActionResult> SetAddonRegistry([FromBody] SetAddonRegistryCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>
        /// The addons in the registry in use, to pick featured ones from (Application Settings →
        /// Addons → Browse). 502 with the reason when the registry can't be read.
        /// </summary>
        [HttpGet("addon-registry/addons")]
        public Task<IActionResult> GetRegistryAddons() =>
            AsLocalAdmin(async () =>
            {
                try
                {
                    var addons = await _mediator.Send(new NordvikManager.Application.Commands.Addons.GetAddonsFromRepository.GetAddonsFromRepositoryCommand());
                    return Ok(addons.Select(a => new { a.Key, a.Name, a.Description, a.Version, a.Author }).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (ex is not ServerSettingsException)
                {
                    return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Couldn't read the addon registry: {ex.Message}" });
                }
            });

        /// <summary>How much may be uploaded into one game, in MB (0 = no limit): by its GMs together, and by each other player.</summary>
        [HttpPut("upload-limits")]
        public Task<IActionResult> SetUploadLimits([FromBody] SetUploadLimitsCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>The in-game assistant's AI provider (OpenAI-compatible). The key is write-only: null keeps it.</summary>
        [HttpPut("assistant")]
        public Task<IActionResult> SetAssistant([FromBody] SetAssistantServerSettingsCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>Who may connect their own AI app to games here over MCP: on or off, and GMs only.</summary>
        [HttpPut("mcp")]
        public Task<IActionResult> SetMcp([FromBody] SetMcpServerSettingsCommand command) =>
            AsLocalAdmin(async () => Ok(await _mediator.Send(command)));

        /// <summary>Asks the saved provider for a one-word answer, to check the address, model and key.</summary>
        [HttpPost("assistant/test")]
        public Task<IActionResult> TestAssistant() =>
            AsLocalAdmin(async () =>
            {
                try
                {
                    return Ok(new { reply = await _mediator.Send(new TestAssistantConnectionCommand()) });
                }
                catch (NordvikManager.Infrastructure.Services.Assistant.ChatModelException ex)
                {
                    return BadRequest(new { error = ex.Message });
                }
            });

        private async Task<IActionResult> AsLocalAdmin(Func<Task<IActionResult>> action)
        {
            var user = HttpContext.Items["User"] as User;
            if (user?.IsLocalAdmin != true) return Unauthorized();

            try
            {
                return await action();
            }
            catch (ServerSettingsLockedException ex)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = ex.Message });
            }
            catch (ServerSettingsException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }
    }
}

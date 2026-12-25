using NordvikManager.Application.Commands.Properties.Proxy;
using NordvikManager.Application.Mapping;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Proxy;

namespace NordvikManager.Application.Commands.Resources.FetchLinkedFile
{
    /// <summary>
    /// A shared file that stays on its owner's host (Dropbox, their server), from there: https
    /// only, held to the rules for actions' requests (public addresses, a size and time limit).
    /// Null when it can't be had that way, for whatever reason. The caller checks that it's the
    /// right file.
    /// </summary>
    public class FetchLinkedFileCommand : CommandBase<byte[]?>
    {
        public string? Url { get; set; }
    }

    internal class FetchLinkedFileCommandHandler : HandlerBase<FetchLinkedFileCommand, byte[]?>
    {
        private readonly IProxyHttpService proxy;
        private readonly ProxyOptions options;

        public FetchLinkedFileCommandHandler(IDbContext dbContext, IMapper mapper, IProxyHttpService proxy, ProxyOptions options) : base(dbContext, mapper)
        {
            this.proxy = proxy;
            this.options = options;
        }

        public override async Task<byte[]?> Handle(FetchLinkedFileCommand request, CancellationToken cancellationToken)
        {
            if (options.Mode == ProxyMode.None
                || request.Url?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) != true
                || !await ProxySupport.IsUrlAllowedAsync(request.Url, options))
                return null;
            try
            {
                var (success, _, body, _) = await proxy.GetBytesAsync(request.Url, null, cancellationToken);
                return success ? body : null;
            }
            catch (Exception e) when (e is HttpRequestException or IOException || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return null;
            }
        }
    }
}

using Moq;
using NordvikManager.Application.Commands.Resources.FetchLinkedFile;
using NordvikManager.Infrastructure.Interfaces;
using NordvikManager.Infrastructure.Services.Proxy;

namespace NordvikManager.Application.UnitTests.Commands.Resources
{
    // A shared file from its owner's host: held to the rules for outside requests, and null when it can't be had.
    public class FetchLinkedFileTests : HandlerTestBase
    {
        private readonly Mock<IProxyHttpService> _proxy = new();

        private Task<byte[]?> Fetch(string? url, ProxyMode mode = ProxyMode.Server) =>
            new FetchLinkedFileCommandHandler(Db, Mapper, _proxy.Object, new ProxyOptions { Mode = mode }).Handle(new FetchLinkedFileCommand { Url = url }, default);

        private void Answers(bool success) =>
            _proxy.Setup(p => p.GetBytesAsync(It.IsAny<string>(), null, It.IsAny<CancellationToken>())).ReturnsAsync((success, success ? 200 : 404, new byte[] { 1 }, "image/png"));

        [Fact]
        public async Task GivesTheFile()
        {
            Answers(true);
            Assert.Equal(new byte[] { 1 }, await Fetch("https://8.8.8.8/a.png"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("http://8.8.8.8/a.png")]
        [InlineData("https://127.0.0.1/a.png")]
        [InlineData("https://192.168.1.4/a.png")]
        [InlineData("file:///etc/passwd")]
        public async Task NeverAsksForAnAddressThatIsNotPublicHttps(string? url)
        {
            Answers(true);
            Assert.Null(await Fetch(url));
            _proxy.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task IsNull_WhenItCannotBeHad()
        {
            Answers(true);
            Assert.Null(await Fetch("https://8.8.8.8/a.png", ProxyMode.None));
            Answers(false);
            Assert.Null(await Fetch("https://8.8.8.8/a.png"));
            foreach (var error in new Exception[] { new HttpRequestException("CORS"), new TaskCanceledException() })
            {
                _proxy.Setup(p => p.GetBytesAsync(It.IsAny<string>(), null, It.IsAny<CancellationToken>())).ThrowsAsync(error);
                Assert.Null(await Fetch("https://8.8.8.8/a.png"));
            }
        }
    }
}

using Microsoft.Extensions.Configuration;
using Moq;
using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace NordvikManager.Tests.Services
{
    // Central's shared content: what's asked, and what each refusal becomes for the app.
    public class CentralServerServiceContentTests
    {
        private sealed class StubCentral : HttpMessageHandler
        {
            public Uri? Asked { get; private set; }
            public Func<HttpResponseMessage> Respond { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Asked = request.RequestUri;
                return Task.FromResult(Respond());
            }
        }

        private readonly StubCentral _central = new();
        private readonly CentralServerService _service;

        public CentralServerServiceContentTests()
        {
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(_central, disposeHandler: false));
            _service = new CentralServerService(factory.Object, new Mock<ICentralTokenStore>().Object, new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["CentralServerUrl"] = "http://central.test" }).Build());
        }

        private void Answers(HttpStatusCode status, string body) =>
            _central.Respond = () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private Task<CentralContentPage> List() => _service.GetContentPageAsync("access-1", new CentralContentQuery());

        [Fact]
        public async Task GetContentPage_AsksForWhatIsGiven_AndReadsTheItems()
        {
            Answers(HttpStatusCode.OK, "{\"data\":[{\"id\":\"6f9619ff-8b86-4d01-b42d-00cf4fc964ff\",\"title\":\"Mill\",\"tags\":[\"water\"],\"sha256\":\"ab\",\"createdAt\":\"2026-12-25T10:00:00Z\",\"owner\":{\"id\":\"u\",\"name\":\"Ann\"}}],\"page\":2,\"total\":30,\"pageSize\":24}");

            var page = await _service.GetContentPageAsync("access-1", new CentralContentQuery("old mill&x=1", "map", " ", 2));

            Assert.Equal("/api/content?page=2&q=old%20mill%26x%3D1&type=map", _central.Asked!.PathAndQuery);
            var item = Assert.Single(page.Data);
            Assert.Equal(("Mill", "Ann", "ab", 30), (item.Title, item.Owner!.Name, item.Sha256, page.Total));
        }

        // As Central sends them: a pack has no picture size, a linked picture says where it is.
        [Fact]
        public async Task GetContentPage_ReadsPacksAndLinks()
        {
            Answers(HttpStatusCode.OK, """
                {"data":[
                  {"id":"6f9619ff-8b86-4d01-b42d-00cf4fc964ff","type":"property_pack","format":"json","size":90,"width":null,"height":null,"template":"dnd5e_character","entries":2,"link":null,"owner":null},
                  {"id":"6f9619ff-8b86-4d01-b42d-00cf4fc964fe","type":"map","format":"png","size":90,"width":800,"height":600,"template":null,"entries":null,
                   "link":{"url":"https://example.com/a.png","state":"ok","checkedAt":"2026-12-25T10:00:00Z"}}],"page":1,"total":2,"pageSize":24}
                """);

            var items = (await List()).Data;

            Assert.Equal((null, "dnd5e_character", 2), (items[0].Width, items[0].Template, items[0].Entries));
            Assert.Equal((800, "https://example.com/a.png", "ok"), (items[1].Width, items[1].Link!.Url, items[1].Link!.State));
        }

        [Theory]
        // An older Central, or one that answers unknown addresses with a page.
        [InlineData(HttpStatusCode.NotFound, "{\"error\":\"Not found\"}", 404, "unsupported")]
        [InlineData(HttpStatusCode.NotFound, "<html></html>", 404, "unsupported")]
        [InlineData(HttpStatusCode.Forbidden, "{\"error\":\"Confirm your email.\",\"code\":\"not_trusted\"}", 403, "not_trusted")]
        [InlineData(HttpStatusCode.InternalServerError, "oops", 502, "unreachable")]
        // Not 401, which the app would take for its login on this server.
        [InlineData(HttpStatusCode.Unauthorized, "", 403, "central_login")]
        [InlineData(HttpStatusCode.OK, "<html></html>", 502, "unreachable")]
        public async Task GetContentPage_SaysWhy_WhenCentralHasNone(HttpStatusCode status, string body, int expected, string code)
        {
            Answers(status, body);

            var e = await Assert.ThrowsAsync<CentralContentException>(List);

            Assert.Equal((expected, code), (e.Status, e.Code));
        }

        [Fact]
        public async Task GetContentPage_SaysUnreachable_WhenCentralIsDown()
        {
            _central.Respond = () => throw new HttpRequestException("refused");

            Assert.Equal(CentralContentException.Unreachable, (await Assert.ThrowsAsync<CentralContentException>(List)).Code);
        }

        [Fact]
        public async Task GetContentItem_KeepsCentralsWords_WhenItIsGone()
        {
            Answers(HttpStatusCode.NotFound, "{\"error\":\"It isn't shared any more.\"}");

            var e = await Assert.ThrowsAsync<CentralContentException>(() => _service.GetContentItemAsync("access-1", Guid.NewGuid()));

            Assert.Equal((404, "It isn't shared any more.", null), (e.Status, e.Message, e.Code));
        }

        [Fact]
        public async Task GetContentFile_StopsAtTheLimit()
        {
            _central.Respond = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[200]) };

            Assert.Equal(200, (await _service.GetContentFileAsync("access-1", Guid.NewGuid(), 200)).Length);
            await Assert.ThrowsAsync<CentralContentException>(() => _service.GetContentFileAsync("access-1", Guid.NewGuid(), 199));
        }
    }
}

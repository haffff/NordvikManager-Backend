using NordvikManager.Services.Implementations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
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
    // The server's player list shows Central names, which the GM server asks Central for
    // (GET api/user/profiles, public): the GM's page can't, as it isn't one of Central's origins.
    public class CentralServerServiceProfilesTests
    {
        private sealed class Handler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
            public HttpRequestMessage? Request { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Request = request;
                return Task.FromResult(_respond(request));
            }
        }

        private static CentralServerService Service(HttpMessageHandler handler)
        {
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, false));
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["CentralServerUrl"] = "http://central" })
                .Build();
            return new CentralServerService(factory.Object, new NordvikManager.Services.HttpContextCentralTokenStore(new HttpContextAccessor()), config);
        }

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        [Fact]
        public async Task AsksForAllIdsAtOnce_AndReadsNamesAndNicknames()
        {
            var handler = new Handler(_ => Json("{\"profiles\":[{\"id\":\"a\",\"userName\":\"alice\",\"nickname\":\"Ali\",\"createdAt\":\"x\"},{\"id\":\"b\",\"userName\":\"bob\",\"nickname\":null}]}"));

            var profiles = await Service(handler).GetPublicProfilesAsync(new[] { "a", "b", "c d" });

            Assert.Equal("http://central/api/user/profiles?ids=a,b,c%20d", handler.Request!.RequestUri!.AbsoluteUri);
            Assert.Equal(2, profiles!.Count);
            Assert.Equal(new NordvikManager.Services.Interfaces.CentralProfile("a", "alice", "Ali"), profiles[0]);
            Assert.Null(profiles[1].Nickname);
        }

        [Fact]
        public async Task IsNull_WhenCentralRefusesOrIsOlder()
        {
            var handler = new Handler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
            Assert.Null(await Service(handler).GetPublicProfilesAsync(new[] { "a" }));
        }

        [Fact]
        public async Task AsksNothing_ForNoIds()
        {
            var handler = new Handler(_ => throw new InvalidOperationException("asked"));
            Assert.Empty((await Service(handler).GetPublicProfilesAsync(Array.Empty<string>()))!);
            Assert.Null(handler.Request);
        }
    }
}

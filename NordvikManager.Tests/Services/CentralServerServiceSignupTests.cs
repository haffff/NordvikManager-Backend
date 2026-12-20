using NordvikManager.Services.Implementations;
using NordvikManager.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Moq;
using Newtonsoft.Json.Linq;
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
    // The GM app registers a Central account through its GM server. Central guards open
    // registration with a puzzle (ALTCHA) and a hidden honeypot field: the GM server fetches
    // the puzzle for the form and passes the answer and the field on unchanged.
    public class CentralServerServiceSignupTests
    {
        private sealed class RecordingHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
            public HttpRequestMessage? Request { get; private set; }
            public string? Body { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Request = request;
                Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
                return _respond(request);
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

        [Fact]
        public async Task RegisterAsync_PassesTheAnswerAndTheHiddenFieldOn()
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Created));

            var (success, _) = await Service(handler).RegisterAsync("hero", null, "secret-pw", "", "c29sdmVk", "");

            Assert.True(success);
            Assert.Equal("http://central/api/user/register", handler.Request!.RequestUri!.ToString());
            var body = JObject.Parse(handler.Body!);
            Assert.Equal("hero", body["UserName"]!.Value<string>());
            Assert.Equal("c29sdmVk", body["altcha"]!.Value<string>());
            Assert.Equal("", body["nmTrapField"]!.Value<string>());
        }

        [Fact]
        public async Task RegisterAsync_SendsMissingFieldsEmpty_AndHandsBackWhatCentralSays()
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"An invite code is required.\"}") });

            var (success, message) = await Service(handler).RegisterAsync("hero", null, "secret-pw", null, null, null);

            Assert.False(success);
            Assert.Equal("An invite code is required.", message);
            Assert.Equal("", JObject.Parse(handler.Body!)["inviteCode"]!.Value<string>());
        }

        [Theory]
        [InlineData("{\"accessToken\":\"t\"}", "Your account is ready.")]
        [InlineData("", "Your account is ready.")]
        [InlineData("{\"pendingEmail\":\"a@b.pl\",\"mailSent\":true}", "We sent a mail to a@b.pl")]
        [InlineData("{\"pendingEmail\":\"a@b.pl\",\"mailSent\":false}", "no mail can be sent to it today")]
        public async Task RegisterAsync_SaysWhenTheEmailNeedsConfirming(string answer, string expected)
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(answer) });

            var (success, message) = await Service(handler).RegisterAsync("hero", "a@b.pl", "secret-pw", null, null, null);

            Assert.True(success);
            Assert.Contains(expected, message);
        }

        [Theory]
        [InlineData(HttpStatusCode.OK, true)]
        [InlineData(HttpStatusCode.BadRequest, false)]
        [InlineData(HttpStatusCode.BadGateway, true)]
        public async Task CheckRegistrationKeyAsync_IsFalse_OnlyWhenCentralRefusesTheCode(HttpStatusCode status, bool expected)
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(status));

            Assert.Equal(expected, await Service(handler).CheckRegistrationKeyAsync("code"));
        }

        [Fact]
        public async Task CreateSessionAsync_SaysWhy_WhenCentralRefusesTheGame()
        {
            static RecordingHandler Answer(HttpStatusCode status, string body) => new(_ => new HttpResponseMessage(status) { Content = new StringContent(body) });
            var refusing = Answer(HttpStatusCode.Forbidden, "{\"error\":\"Confirm your email to create games.\",\"code\":\"confirm_email\"}");

            var refused = await Assert.ThrowsAsync<CentralGameRefusedException>(() => Service(refusing).CreateSessionAsync("t", new()));

            Assert.Equal("Confirm your email to create games.", refused.Message);
            Assert.Equal("confirm_email", refused.Reason);
            Assert.Null(await Service(Answer(HttpStatusCode.Forbidden, "<html>a proxy's page</html>")).CreateSessionAsync("t", new()));
            Assert.Null(await Service(Answer(HttpStatusCode.InternalServerError, "{\"error\":\"x\"}")).CreateSessionAsync("t", new()));
        }

        [Fact]
        public async Task LoginAsync_IsNull_OnlyForWrongCredentials()
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"error\":\"Invalid username or password\"}") });

            Assert.Null(await Service(handler).LoginAsync("hero", "wrong"));
        }

        [Fact]
        public async Task LoginAsync_SaysWhy_WhenCentralBlocksOrCantBeReached()
        {
            var blocked = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"error\":\"Please wait 15 minutes.\"}") });
            var down = new RecordingHandler(_ => throw new HttpRequestException("no route"));

            var tooMany = await Assert.ThrowsAsync<CentralLoginUnavailableException>(() => Service(blocked).LoginAsync("hero", "pw"));
            var unreachable = await Assert.ThrowsAsync<CentralLoginUnavailableException>(() => Service(down).LoginAsync("hero", "pw"));

            Assert.Equal((429, "Please wait 15 minutes."), (tooMany.StatusCode, tooMany.Message));
            Assert.Equal(503, unreachable.StatusCode);
        }

        [Fact]
        public async Task GetSignupChallengeAsync_ReturnsCentralsPuzzleAsItIs()
        {
            var puzzle = "{\"algorithm\":\"SHA-256\",\"challenge\":\"abc\",\"maxnumber\":100000,\"salt\":\"s?created=1&\",\"signature\":\"sig\",\"minAgeMs\":2000}";
            var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(puzzle, Encoding.UTF8, "application/json") });

            var result = await Service(handler).GetSignupChallengeAsync();

            Assert.Equal("http://central/api/user/signupchallenge", handler.Request!.RequestUri!.ToString());
            Assert.NotNull(result);
            Assert.Equal("abc", result!.Value.GetProperty("challenge").GetString());
            Assert.Equal(100000, result.Value.GetProperty("maxnumber").GetInt32());
        }

        [Theory]
        [InlineData(HttpStatusCode.NotFound)]
        [InlineData(HttpStatusCode.InternalServerError)]
        public async Task GetSignupChallengeAsync_IsNull_WhenCentralHasNone(HttpStatusCode status)
        {
            var handler = new RecordingHandler(_ => new HttpResponseMessage(status));

            Assert.Null(await Service(handler).GetSignupChallengeAsync());
        }

        [Fact]
        public async Task GetSignupChallengeAsync_IsNull_WhenCentralCantBeReached()
        {
            var handler = new RecordingHandler(_ => throw new HttpRequestException("down"));

            Assert.Null(await Service(handler).GetSignupChallengeAsync());
        }
    }
}

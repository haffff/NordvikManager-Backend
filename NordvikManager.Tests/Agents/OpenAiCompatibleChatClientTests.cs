using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using NordvikManager.Infrastructure.Services.Assistant;
using Xunit;

namespace NordvikManager.Tests.Agents
{
    // The assistant's provider client: OpenAI's chat completions format, as most providers speak it.
    public class OpenAiCompatibleChatClientTests
    {
        private HttpRequestMessage? request;
        private string? requestBody;

        private OpenAiCompatibleChatClient Client(HttpStatusCode status, string body, TimeSpan? delay = null)
        {
            var handler = new Handler(async (req, ct) =>
            {
                request = req;
                requestBody = req.Content == null ? null : await req.Content.ReadAsStringAsync(ct);
                if (delay is { } d)
                    await Task.Delay(d, ct);
                return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            });
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(f => f.CreateClient(OpenAiCompatibleChatClient.HttpClientName)).Returns(new HttpClient(handler));
            return new OpenAiCompatibleChatClient(factory.Object);
        }

        private static ChatModelEndpoint Endpoint(string? key = "sk-test", int seconds = 30) =>
            new("https://ai.example/v1/", "test-model", key, TimeSpan.FromSeconds(seconds));

        private static readonly JsonObject[] Question = { new() { ["role"] = "user", ["content"] = "hi" } };

        [Fact]
        public async Task Complete_PostsToChatCompletions_WithTheKeyModelAndTools()
        {
            var tools = new JsonArray(new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = "roll" } });

            var reply = await Client(HttpStatusCode.OK, """{"choices":[{"message":{"role":"assistant","content":"Hello!"}}]}""")
                .CompleteAsync(Endpoint(), Question, tools);

            Assert.Equal("Hello!", reply.Content);
            Assert.Empty(reply.ToolCalls);
            Assert.Equal("https://ai.example/v1/chat/completions", request!.RequestUri!.ToString());
            Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString());
            var sent = JsonNode.Parse(requestBody!)!;
            Assert.Equal("test-model", sent["model"]!.ToString());
            Assert.Equal("auto", sent["tool_choice"]!.ToString());
            Assert.Equal("roll", sent["tools"]![0]!["function"]!["name"]!.ToString());
        }

        [Fact]
        public async Task Complete_WithoutAKeyOrTools_SendsNeither()
        {
            await Client(HttpStatusCode.OK, """{"choices":[{"message":{"content":"ok"}}]}""").CompleteAsync(Endpoint(key: null), Question, null);

            Assert.Null(request!.Headers.Authorization);
            Assert.Null(JsonNode.Parse(requestBody!)!["tools"]);
        }

        [Fact]
        public async Task Complete_ReadsToolCalls_WithTheirArgumentsAsText()
        {
            var reply = await Client(HttpStatusCode.OK, """
                {"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[
                  {"id":"c1","type":"function","function":{"name":"roll","arguments":"{\"dice\":\"1d20\"}"}},
                  {"id":"c2","type":"function","function":{"name":"read_chat","arguments":""}}]}}]}
                """).CompleteAsync(Endpoint(), Question, null);

            Assert.Null(reply.Content);
            Assert.Equal(new[] { new ChatToolCall("c1", "roll", "{\"dice\":\"1d20\"}"), new ChatToolCall("c2", "read_chat", "{}") }, reply.ToolCalls);
            Assert.NotNull(reply.Message["tool_calls"]);
        }

        [Theory]
        [InlineData("""{"error":{"message":"Incorrect API key provided"}}""", "Incorrect API key provided")]
        [InlineData("""{"error":"model 'x' not found"}""", "model 'x' not found")]
        [InlineData("""[{"error":{"message":"API key not valid"}}]""", "API key not valid")]
        [InlineData("Bad Gateway", "Bad Gateway")]
        public async Task Complete_GivesTheProvidersReason_WhenItRefuses(string body, string reason)
        {
            var e = await Assert.ThrowsAsync<ChatModelException>(() => Client(HttpStatusCode.Unauthorized, body).CompleteAsync(Endpoint(), Question, null));

            Assert.Contains("(401)", e.Message);
            Assert.Contains(reason, e.Message);
        }

        [Fact]
        public async Task Complete_SaysSo_WhenTheProviderIsTooSlow()
        {
            var e = await Assert.ThrowsAsync<ChatModelException>(() =>
                Client(HttpStatusCode.OK, "{}", delay: TimeSpan.FromSeconds(5)).CompleteAsync(Endpoint(seconds: 0) with { Timeout = TimeSpan.FromMilliseconds(100) }, Question, null));

            Assert.Contains("didn't answer within", e.Message);
        }

        [Theory]
        [InlineData("""{"choices":[]}""")]
        [InlineData("""[1,2]""")]
        [InlineData("""{"choices":[{"message":"text"}]}""")]
        [InlineData("""{"choices":"none"}""")]
        [InlineData("not json")]
        public async Task Complete_SaysSo_WhenTheAnswerHasNoMessage(string body)
        {
            var e = await Assert.ThrowsAsync<ChatModelException>(() => Client(HttpStatusCode.OK, body).CompleteAsync(Endpoint(), Question, null));

            Assert.Contains("no message", e.Message);
        }

        [Theory]
        [InlineData("""{"error":42}""")]
        [InlineData("""{"error":["a"]}""")]
        [InlineData("""{"error":{"message":7}}""")]
        [InlineData("""[3]""")]
        public async Task Complete_StillRefusesCleanly_WhenTheErrorIsOddlyShaped(string body)
        {
            var e = await Assert.ThrowsAsync<ChatModelException>(() => Client(HttpStatusCode.BadRequest, body).CompleteAsync(Endpoint(), Question, null));

            Assert.Contains("(400)", e.Message);
        }

        [Fact]
        public async Task Complete_GivesCallsWithoutIdsAnId_InTheMessageSentBackToo()
        {
            var reply = await Client(HttpStatusCode.OK, """
                {"choices":[{"message":{"role":"assistant","tool_calls":[
                  {"type":"function","function":{"name":"roll","arguments":{"dice":"1d6"}}},
                  {"id":5,"type":"function","function":{"name":"read_chat"}},
                  {"id":"x","type":"function","function":{"arguments":"{}"}}]}}]}
                """).CompleteAsync(Endpoint(), Question, null);

            Assert.Equal(new[] { new ChatToolCall("call_0", "roll", "{\"dice\":\"1d6\"}"), new ChatToolCall("call_1", "read_chat", "{}") }, reply.ToolCalls);
            var echoed = reply.Message["tool_calls"]!.AsArray();
            Assert.Equal(new[] { "call_0", "call_1" }, echoed.Select(c => c!["id"]!.ToString()));
            Assert.Equal("assistant", reply.Message["role"]!.ToString());
        }

        [Fact]
        public async Task Complete_RefusesAnAddressThatIsntWeb()
        {
            await Assert.ThrowsAsync<ChatModelException>(() =>
                Client(HttpStatusCode.OK, "{}").CompleteAsync(Endpoint() with { BaseUrl = "file:///etc" }, Question, null));
            Assert.Null(request);
        }

        private sealed class Handler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;
            public Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => this.send = send;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
        }
    }
}

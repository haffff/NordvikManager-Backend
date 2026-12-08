using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NordvikManager.Infrastructure.Services.Assistant
{
    /// <summary>Where and with what the assistant talks to its model.</summary>
    public sealed record ChatModelEndpoint(string BaseUrl, string Model, string? ApiKey, TimeSpan Timeout);

    /// <summary>A function call the model asked for: arguments are its JSON text, as sent.</summary>
    public sealed record ChatToolCall(string Id, string Name, string Arguments);

    /// <summary>The model's turn: text, tool calls, and the message itself to send back in the conversation.</summary>
    public sealed class ChatModelReply
    {
        public string? Content { get; init; }
        public IReadOnlyList<ChatToolCall> ToolCalls { get; init; } = Array.Empty<ChatToolCall>();
        public JsonObject Message { get; init; } = new();
    }

    /// <summary>The provider couldn't be reached or refused; the message is for the player who asked.</summary>
    public sealed class ChatModelException : Exception
    {
        public ChatModelException(string message, Exception? inner = null) : base(message, inner) { }
    }

    /// <summary>A chat completions API with function calling (OpenAI's format, which most providers offer).</summary>
    public interface IChatModelClient
    {
        /// <param name="messages">OpenAI chat messages (role, content, tool_calls, tool_call_id).</param>
        /// <param name="tools">OpenAI tools ({ type: "function", function: { name, description, parameters } }); null: none.</param>
        Task<ChatModelReply> CompleteAsync(ChatModelEndpoint endpoint, IReadOnlyList<JsonObject> messages, JsonArray? tools, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// POST {BaseUrl}/chat/completions, no streaming. Works with OpenAI, OpenRouter, Anthropic's
    /// and Gemini's OpenAI-compatible endpoints, Ollama and LM Studio. The address is the server
    /// owner's setting (only the local admin sets it), so local ones (Ollama) are allowed.
    /// </summary>
    public sealed class OpenAiCompatibleChatClient : IChatModelClient
    {
        public const string HttpClientName = "assistant";
        private const int MaxErrorLength = 300;

        private readonly IHttpClientFactory httpClients;

        public OpenAiCompatibleChatClient(IHttpClientFactory httpClients)
        {
            this.httpClients = httpClients;
        }

        public static string CompletionsUrl(string baseUrl)
        {
            var trimmed = baseUrl.Trim().TrimEnd('/');
            return trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + "/chat/completions";
        }

        public async Task<ChatModelReply> CompleteAsync(ChatModelEndpoint endpoint, IReadOnlyList<JsonObject> messages, JsonArray? tools, CancellationToken cancellationToken = default)
        {
            if (!Uri.TryCreate(CompletionsUrl(endpoint.BaseUrl), UriKind.Absolute, out var url) || (url.Scheme != "http" && url.Scheme != "https"))
                throw new ChatModelException("The AI provider's address isn't a web address.");

            var body = new JsonObject
            {
                ["model"] = endpoint.Model,
                ["messages"] = new JsonArray(messages.Select(m => (JsonNode)m.DeepClone()).ToArray()),
            };
            if (tools is { Count: > 0 })
            {
                body["tools"] = tools.DeepClone();
                body["tool_choice"] = "auto";
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            if (!string.IsNullOrWhiteSpace(endpoint.ApiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey.Trim());

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(endpoint.Timeout);

            HttpResponseMessage? response = null;
            string text;
            try
            {
                response = await httpClients.CreateClient(HttpClientName).SendAsync(request, timeout.Token);
                text = await response.Content.ReadAsStringAsync(timeout.Token);
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                // The body may be what timed out: the response (and its pooled connection) goes back too.
                response?.Dispose();
                throw new ChatModelException($"The AI provider didn't answer within {endpoint.Timeout.TotalSeconds:0} seconds.", e);
            }
            catch (HttpRequestException e)
            {
                response?.Dispose();
                throw new ChatModelException($"The AI provider can't be reached ({e.Message}).", e);
            }
            catch
            {
                response?.Dispose();
                throw;
            }

            using (response)
            {
                JsonNode? json = null;
                try { json = JsonNode.Parse(text); } catch (JsonException) { }

                if (!response.IsSuccessStatusCode)
                    throw new ChatModelException($"The AI provider refused ({(int)response.StatusCode}): {Clip(ErrorOf(json) ?? text)}");

                return ReplyOf(json) ?? throw new ChatModelException("The AI provider's answer had no message in it.");
            }
        }

        // Reads choices[0].message, whatever shape the body has (null when it has none). The
        // message sent back in the history is rebuilt from the calls read here, so each tool
        // result answers a call the provider sees, with the same id (made up when it sent none).
        private static ChatModelReply? ReplyOf(JsonNode? json)
        {
            if (json is not JsonObject root
                || root["choices"] is not JsonArray choices || choices.Count == 0
                || choices[0] is not JsonObject choice
                || choice["message"] is not JsonObject message)
                return null;

            var calls = new List<ChatToolCall>();
            if (message["tool_calls"] is JsonArray toolCalls)
                foreach (var call in toolCalls.OfType<JsonObject>())
                {
                    if (call["function"] is not JsonObject function || StringOf(function["name"]) is not { Length: > 0 } name)
                        continue;
                    var args = function["arguments"] switch
                    {
                        JsonValue v when v.TryGetValue<string>(out var s) => s,
                        JsonNode other => other.ToJsonString(),
                        null => null,
                    };
                    var id = StringOf(call["id"]) is { Length: > 0 } given ? given : $"call_{calls.Count}";
                    calls.Add(new ChatToolCall(id, name, string.IsNullOrWhiteSpace(args) ? "{}" : args));
                }

            var content = StringOf(message["content"]);
            var history = new JsonObject { ["role"] = "assistant", ["content"] = content };
            if (calls.Count > 0)
                history["tool_calls"] = new JsonArray(calls.Select(c => (JsonNode)new JsonObject
                {
                    ["id"] = c.Id,
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.Arguments },
                }).ToArray());
            return new ChatModelReply { Content = content, ToolCalls = calls, Message = history };
        }

        private static string? StringOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        // { "error": { "message": "..." } } (OpenAI and most), { "error": "..." } (Ollama), [ { "error": ... } ] (Gemini).
        private static string? ErrorOf(JsonNode? json)
        {
            var root = json is JsonArray array && array.Count > 0 ? array[0] : json;
            if (root is not JsonObject obj)
                return null;
            return obj["error"] switch
            {
                JsonValue value => StringOf(value),
                JsonObject error => StringOf(error["message"]),
                _ => null,
            };
        }

        private static string Clip(string text) => text.Length <= MaxErrorLength ? text : text[..MaxErrorLength] + "…";
    }
}

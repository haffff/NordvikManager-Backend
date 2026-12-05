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

            HttpResponseMessage response;
            string text;
            try
            {
                response = await httpClients.CreateClient(HttpClientName).SendAsync(request, timeout.Token);
                text = await response.Content.ReadAsStringAsync(timeout.Token);
            }
            catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ChatModelException($"The AI provider didn't answer within {endpoint.Timeout.TotalSeconds:0} seconds.", e);
            }
            catch (HttpRequestException e)
            {
                throw new ChatModelException($"The AI provider can't be reached ({e.Message}).", e);
            }

            using (response)
            {
                JsonNode? json = null;
                try { json = JsonNode.Parse(text); } catch (JsonException) { }

                if (!response.IsSuccessStatusCode)
                    throw new ChatModelException($"The AI provider refused ({(int)response.StatusCode}): {Clip(ErrorOf(json) ?? text)}");

                var message = json?["choices"]?[0]?["message"] as JsonObject
                    ?? throw new ChatModelException("The AI provider's answer had no message in it.");

                var calls = new List<ChatToolCall>();
                if (message["tool_calls"] is JsonArray toolCalls)
                    foreach (var call in toolCalls.OfType<JsonObject>())
                    {
                        var function = call["function"] as JsonObject;
                        var name = function?["name"]?.GetValue<string>();
                        if (string.IsNullOrEmpty(name))
                            continue;
                        var args = function!["arguments"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : function["arguments"]?.ToJsonString();
                        calls.Add(new ChatToolCall(call["id"]?.GetValue<string>() ?? $"call_{calls.Count}", name, string.IsNullOrWhiteSpace(args) ? "{}" : args));
                    }

                var content = message["content"] is JsonValue c && c.TryGetValue<string>(out var str) ? str : null;
                return new ChatModelReply { Content = content, ToolCalls = calls, Message = (JsonObject)message.DeepClone() };
            }
        }

        // { "error": { "message": "..." } } (OpenAI and most), { "error": "..." } (Ollama), [ { "error": ... } ] (Gemini).
        private static string? ErrorOf(JsonNode? json)
        {
            var root = json is JsonArray array && array.Count > 0 ? array[0] : json;
            var error = root?["error"];
            if (error is JsonValue value && value.TryGetValue<string>(out var text))
                return text;
            return error?["message"]?.GetValue<string>();
        }

        private static string Clip(string text) => text.Length <= MaxErrorLength ? text : text[..MaxErrorLength] + "…";
    }
}

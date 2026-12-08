using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace NordvikManager.Services.Agents
{
    /// <summary>Compact camelCase JSON for tool results (models pay for every token).</summary>
    public static class AgentJson
    {
        private static readonly JsonSerializerSettings Settings = new()
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None,
        };

        public static string Serialize(object value) => JsonConvert.SerializeObject(value, Settings);

        /// <summary>Text cut to <paramref name="max"/> characters, marked when cut.</summary>
        public static string? Clip(string? text, int max) =>
            text == null || text.Length <= max ? text : text[..max] + "…";
    }
}

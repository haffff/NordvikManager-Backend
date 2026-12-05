using System.Collections.Generic;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Configuration;
using Moq;
using NordvikManager.Agents;
using Xunit;

namespace NordvikManager.Tests.Agents
{
    // The address the Connect an AI dialog shows: the GM's public one when set, else where the server listens.
    public class McpConnectionTests
    {
        private static McpConnection Connection(string? publicUrl, params string[] bound)
        {
            var features = new FeatureCollection();
            var addresses = new ServerAddressesFeature();
            foreach (var address in bound)
                addresses.Addresses.Add(address);
            features.Set<IServerAddressesFeature>(addresses);
            var server = new Mock<IServer>();
            server.Setup(s => s.Features).Returns(features);
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Mcp:PublicUrl"] = publicUrl })
                .Build();
            return new McpConnection(server.Object, config);
        }

        [Theory]
        [InlineData("https://dnd.example.com/")]
        [InlineData("https://dnd.example.com/mcp")]
        public void Describe_UsesThePublicUrl_WhenTheGmSetIt(string publicUrl)
        {
            var info = Connection(publicUrl, "http://0.0.0.0:8213").Describe();

            Assert.True(info.Public);
            Assert.Equal(new[] { "https://dnd.example.com/mcp" }, info.Urls);
        }

        [Fact]
        public void Describe_OtherwiseGivesTheListeningAddresses_HttpFirst()
        {
            var info = Connection(null, "https://[::]:8214", "http://0.0.0.0:8213").Describe();

            Assert.False(info.Public);
            Assert.Equal(new[] { "http://localhost:8213/mcp", "https://localhost:8214/mcp" }, info.Urls);
        }
    }
}

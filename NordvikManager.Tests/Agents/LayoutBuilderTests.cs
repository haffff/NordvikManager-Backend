using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NordvikManager.Services.Agents.Layouts;
using Xunit;

namespace NordvikManager.Tests.Agents
{
    public class LayoutBuilderTests
    {
        private static readonly Guid View = Guid.NewGuid();

        private static JObject Build(string spec) => JObject.Parse(LayoutBuilder.Build(JToken.Parse(spec), View));

        private static IEnumerable<JObject> AllPanels(JObject panel) =>
            new[] { panel }.Concat(panel["splitPanels"]!.Cast<JObject>().SelectMany(AllPanels));

        [Fact]
        public void ThreeEqualRows_BecomeBinarySplits_OfAThirdThenAHalf()
        {
            var root = Build("""{ "split": "rows", "items": ["chat", "dice", "players"] }""");

            Assert.Equal(1, root["splitMode"]!.Value<int>());
            Assert.Equal(0.3333, root["splitSize"]!.Value<double>(), 3);
            var rest = (JObject)root["splitPanels"]![1]!;
            Assert.Equal(1, rest["splitMode"]!.Value<int>());
            Assert.Equal(0.5, rest["splitSize"]!.Value<double>(), 3);
            Assert.Equal(2, rest["splitPanels"]!.Count());
        }

        [Fact]
        public void Sizes_AreShares_OfWhatIsLeft()
        {
            var root = Build("""{ "split": "columns", "items": [ { "panels": ["map"], "size": 60 }, { "panels": ["chat"], "size": 30 }, "dice" ] }""");

            Assert.Equal(0, root["splitMode"]!.Value<int>());
            Assert.Equal(0.6, root["splitSize"]!.Value<double>(), 3);
            Assert.Equal(0.75, root["splitPanels"]![1]!["splitSize"]!.Value<double>(), 3);
        }

        [Fact]
        public void Ids_AreUnique_AndEveryTabHasItsContent()
        {
            foreach (var preset in LayoutBuilder.Presets.Values)
            {
                var root = JObject.Parse(LayoutBuilder.Build(JToken.Parse(preset), View));
                var panels = AllPanels(root).ToList();
                var tabs = panels.SelectMany(p => p["contentList"]!.Select(t => t.Value<int>())).ToList();
                var ids = panels.Select(p => p["id"]!.Value<int>()).Concat(tabs).ToList();

                Assert.Equal(ids.Count, ids.Distinct().Count());
                var contents = root["_contents"]!.Select(c => c["contentId"]!.Value<int>()).OrderBy(i => i);
                Assert.Equal(tabs.OrderBy(i => i), contents);
                // A panel either splits or holds tabs.
                Assert.All(panels, p => Assert.True(p["splitPanels"]!.Count() is 0 or 2));
                Assert.All(panels.Where(p => p["splitPanels"]!.Any()), p => Assert.Empty(p["contentList"]!));
            }
        }

        [Fact]
        public void SeveralPanels_AreTabs_WithTheirNamesResolved()
        {
            var root = Build("""{ "panels": ["Turn order", "dice_roller", "ChatPanel", "character sheets"] }""");

            Assert.Equal(4, root["contentList"]!.Count());
            Assert.Equal(new[] { "TurnOrderPanel", "DiceRollerPanel", "ChatPanel", "CardsPanel" }, root["_contents"]!.Select(c => c["type"]!.ToString()));
        }

        [Fact]
        public void TheMap_ShowsTheView()
        {
            var map = Build("\"map\"")["_contents"]!.Single();

            Assert.Equal("Battlemap", map["type"]!.ToString());
            Assert.Equal(View.ToString(), map["syncId"]!.ToString());
            Assert.Equal(View.ToString(), map["props"]!["syncId"]!.ToString());
            Assert.Equal(View.ToString(), map["props"]!["withID"]!.ToString());
        }

        [Fact]
        public void EveryPanel_HasTheFieldsTheDockReads()
        {
            var root = Build("""{ "split": "columns", "items": ["map", "chat"] }""");

            foreach (var panel in AllPanels(root))
                foreach (var field in new[] { "id", "floating", "rect", "contentList", "currentTabIndex", "splitPanels", "splitMode", "splitSize", "preferredWidth", "preferredHeight", "ephemeral" })
                    Assert.NotNull(panel[field]);
        }

        [Theory]
        [InlineData("""{ "panels": ["coffee"] }""", "Unknown panel")]
        [InlineData("""{ "split": "diagonal", "items": ["chat"] }""", "columns")]
        [InlineData("""{ "split": "rows", "items": [ { "panels": ["chat"], "size": 80 }, { "panels": ["dice"], "size": 40 } ] }""", "more than 100")]
        [InlineData("""{ "split": "rows", "items": [ { "panels": ["chat"], "size": 100 }, "dice" ] }""", "size")]
        [InlineData("""{ "panels": [] }""", "empty")]
        [InlineData("42", "Each node")]
        public void BadSpecs_SayWhatIsWrong(string spec, string expected)
        {
            var e = Assert.Throws<LayoutSpecException>(() => LayoutBuilder.Build(JToken.Parse(spec), View));
            Assert.Contains(expected, e.Message);
        }

        [Fact]
        public void TheMap_WithoutAView_IsRefused()
        {
            var e = Assert.Throws<LayoutSpecException>(() => LayoutBuilder.Build(JToken.Parse("\"map\""), null));
            Assert.Contains("battle map", e.Message);
        }

        [Fact]
        public void TooManyPanels_AreRefused()
        {
            var spec = new JObject { ["panels"] = new JArray(Enumerable.Repeat("chat", LayoutBuilder.MaxPanels + 1)) };
            Assert.Throws<LayoutSpecException>(() => LayoutBuilder.Build(spec, View));
        }
    }
}

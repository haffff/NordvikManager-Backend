using NordvikManager.Services.Implementations.ActionSteps;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Old step types keep working in stored actions, addon packages and scripts: each runs as
    // the step it was folded into.
    public class StepAliasesTests
    {
        /// <summary>Every step definition, by its type name (Value). Value is a constant, so no constructor runs.</summary>
        private static Dictionary<string, IActionStepDefinition> Steps() =>
            typeof(IActionStepDefinition).Assembly.GetTypes()
                .Where(t => typeof(IActionStepDefinition).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract)
                .Select(t => (IActionStepDefinition)RuntimeHelpers.GetUninitializedObject(t))
                .ToDictionary(s => s.Value);

        public static IEnumerable<object[]> Aliases => StepAliases.All.Select(a => new object[] { a.Old });

        [Theory]
        [MemberData(nameof(Aliases))]
        public void EveryAlias_NamesAStep_AndOnlyItsFields(string old)
        {
            var alias = StepAliases.Find(old)!;
            var steps = Steps();

            Assert.False(steps.ContainsKey(alias.Old), $"{alias.Old} is still a step of its own: remove it, or the alias.");
            Assert.True(steps.TryGetValue(alias.New, out var step), $"{alias.Old} runs as {alias.New}, which is no step.");

            var fields = step!.DataType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var field in alias.Set.Keys.Concat(alias.Rename.Values))
                Assert.True(fields.Contains(field), $"{alias.Old}: {alias.New} has no field {field}.");
        }

        [Fact]
        public void ChangeMap_RunsAsMapShow_AndKeepsTheRest()
        {
            var stored = JObject.Parse("""{ "id": "s1", "Type": "ChangeMap", "Data": { "Label": "Go", "MapId": "%next%", "BattleMapId": "" } }""");

            var step = StepAliases.Translate(stored);

            Assert.Equal("Map", step["Type"]!.ToString());
            Assert.Equal("s1", step["id"]!.ToString());
            Assert.Equal("Show", step["Data"]!["Operation"]!.ToString());
            Assert.Equal("%next%", step["Data"]!["MapId"]!.ToString());
            Assert.Equal("Go", step["Data"]!["Label"]!.ToString());
            Assert.Equal("ChangeMap", stored["Type"]!.ToString()); // the stored action is untouched
            Assert.Null(stored["Data"]!["Operation"]);
        }

        [Fact]
        public void AStepOfItsOwn_IsLeftAsItIs()
        {
            var stored = JObject.Parse("""{ "Type": "RollDice", "Data": { "DiceString": "1d20" } }""");
            Assert.Same(stored, StepAliases.Translate(stored));
        }

        [Fact]
        public void SetFields_WinOverWhatTheStepHad_InAnyCase()
        {
            var data = StepAliases.TranslateData(StepAliases.Find("ChangeMap")!, JObject.Parse("""{ "operation": "Delete", "MapId": "x" }"""));

            Assert.Equal("Show", data["Operation"]!.ToString());
            Assert.Null(data.Property("operation", StringComparison.Ordinal));
        }

        [Fact]
        public void Renames_MoveAField()
        {
            var alias = new StepAlias("Old", "New", new Dictionary<string, string>(), new Dictionary<string, string> { ["From"] = "To" });

            var data = StepAliases.TranslateData(alias, JObject.Parse("""{ "from": 5, "Other": 1 }"""));

            Assert.Equal(5, data["To"]!.Value<int>());
            Assert.Equal(1, data["Other"]!.Value<int>());
            Assert.Null(data.Property("from", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void Upgrade_RewritesOldStepsAtAnyDepth()
        {
            var content = JArray.Parse("""
                [
                  { "Type": "ChangeMap", "Data": { "MapId": "a" } },
                  { "Type": "If", "Data": { "Condition": "1 = 1",
                      "Then": [ { "Type": "ChangeMap", "Data": { "MapId": "b" } } ],
                      "Else": [ { "Type": "ForEach", "Data": { "Steps": [ { "Type": "ChangeMap", "Data": { "MapId": "c" } } ] } } ] } },
                  { "Type": "RollDice", "Data": { "DiceString": "1d6" } }
                ]
                """);

            Assert.Equal(3, StepAliases.Upgrade(content));

            var maps = content.SelectTokens("$..[?(@.Type == 'Map')]").ToList();
            Assert.Equal(new[] { "a", "b", "c" }, maps.Select(m => m["Data"]!["MapId"]!.ToString()));
            Assert.All(maps, m => Assert.Equal("Show", m["Data"]!["Operation"]!.ToString()));
            Assert.DoesNotContain("ChangeMap", content.ToString());
            Assert.Equal(0, StepAliases.Upgrade(content));
        }

        [Fact]
        public void TheCatalogue_DescribesEveryAlias()
        {
            var described = StepAliases.Describe();

            Assert.Equal(StepAliases.All.Count, described.Length);
            var changeMap = Assert.Single(described, d => d.Old == "ChangeMap");
            Assert.Equal("Map", changeMap.New);
            var set = Assert.Single(changeMap.Set);
            Assert.Equal(("Operation", "Show"), (set.Field, set.Value));
        }

        // The players' WebRTC client lower-cases the first letter of every key in an answer: a
        // field name sent as a key ("Operation": "Show") reached the editor as "operation".
        [Fact]
        public void TheCatalogue_SendsFieldNamesAsValues_NotKeys()
        {
            var json = System.Text.Json.JsonSerializer.Serialize(StepAliases.Describe(), NordvikManager.Api.ApiJson.Options);

            Assert.Contains("\"field\":\"Operation\"", json);
            Assert.DoesNotContain("\"Operation\":", json);
        }
    }
}

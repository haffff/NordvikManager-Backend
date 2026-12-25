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

        // Update Element's Angle was a rotation; the Element step's Angle is a cone's spread.
        [Fact]
        public void UpdateElement_RunsAsElementUpdate_WithAngleAsRotation()
        {
            var step = StepAliases.Translate(JObject.Parse("""{ "Type": "UpdateElement", "Data": { "ElementId": "e", "angle": "90", "Scale": "2" } }"""));

            Assert.Equal("Element", step["Type"]!.ToString());
            var data = (JObject)step["Data"]!;
            Assert.Equal("Update", data["Operation"]!.ToString());
            Assert.Equal("90", data["Rotation"]!.ToString());
            Assert.Null(data.Property("angle", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("2", data["Scale"]!.ToString());
        }

        [Theory]
        [InlineData("AddElement", "Add")]
        [InlineData("MoveElement", "Move")]
        [InlineData("DeleteElement", "Delete")]
        public void OldElementSteps_RunAsElement(string old, string operation) => RunsAs(old, "Element", operation);

        [Theory]
        [InlineData("CreateCard", "Create")]
        [InlineData("DeleteCard", "Delete")]
        public void OldCardSteps_RunAsCard(string old, string operation) => RunsAs(old, "Card", operation);

        [Theory]
        [InlineData("AddToTurnOrder", "Add")]
        [InlineData("RemoveFromTurnOrder", "Remove")]
        [InlineData("SetInitiative", "Initiative")]
        [InlineData("NextTurn", "Next")]
        [InlineData("PreviousTurn", "Previous")]
        [InlineData("SortTurnOrder", "Sort")]
        [InlineData("ResetTurnOrder", "Reset")]
        public void OldTurnOrderSteps_RunAsTurnOrder(string old, string operation) => RunsAs(old, "TurnOrder", operation);

        [Theory]
        [InlineData("PlayPlaylist", "Play")]
        [InlineData("PausePlaylist", "Pause")]
        [InlineData("StopPlaylist", "Stop")]
        public void OldPlaylistSteps_RunAsPlaylist(string old, string operation) => RunsAs(old, "Playlist", operation);

        [Theory]
        [InlineData("SetResource", "Save")]
        [InlineData("UpdateResource", "Update")]
        [InlineData("ReadResource", "Read")]
        [InlineData("DeleteResource", "Delete")]
        public void OldResourceSteps_RunAsMaterial(string old, string operation) => RunsAs(old, "Material", operation);

        [Theory]
        [InlineData("SetProperty", "Property", "Set")]
        [InlineData("SetProperties", "Property", "SetMany")]
        [InlineData("GetPropertyValue", "Property", "Get")]
        [InlineData("DeleteProperty", "Property", "Delete")]
        [InlineData("AddPropertyListItem", "PropertyList", "Add")]
        [InlineData("UpdatePropertyListItem", "PropertyList", "Update")]
        [InlineData("RemovePropertyListItem", "PropertyList", "Remove")]
        [InlineData("PlaySound", "Sound", "Play")]
        [InlineData("StopSound", "Sound", "Stop")]
        [InlineData("RunClientCommand", "ClientCommand", "Run")]
        public void OldPropertySoundAndClientSteps_RunAsTheMergedStep(string old, string step, string operation) => RunsAs(old, step, operation);

        [Fact]
        public void FireClientMediator_RunsAsClientCommandEvent_WithPayloadAsData()
        {
            var alias = StepAliases.Find("FireClientMediator")!;
            var data = StepAliases.TranslateData(alias, JObject.Parse("""{ "EventName": "e", "Payload": "{}", "Player": "GM" }"""));

            Assert.Equal(("ClientCommand", "Event"), (alias.New, data["Operation"]!.ToString()));
            Assert.Equal("{}", data["Data"]!.ToString());
            Assert.Null(data["Payload"]);
        }

        // Get Turn Order's Output is the Turn Order step's Result: its Output is Add's new entry id.
        [Fact]
        public void GetTurnOrder_RunsAsTurnOrderGet_WithOutputAsResult()
        {
            var data = StepAliases.TranslateData(StepAliases.Find("GetTurnOrder")!, JObject.Parse("""{ "MapId": "m", "Output": "order" }"""));

            Assert.Equal(("TurnOrder", "Get"), (StepAliases.Find("GetTurnOrder")!.New, data["Operation"]!.ToString()));
            Assert.Equal("order", data["Result"]!.ToString());
            Assert.Null(data["Output"]);
        }

        private static void RunsAs(string old, string step, string operation)
        {
            var alias = StepAliases.Find(old)!;

            Assert.Equal(step, alias.New);
            Assert.Equal(operation, alias.Set["Operation"]);
            Assert.Empty(alias.Rename);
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

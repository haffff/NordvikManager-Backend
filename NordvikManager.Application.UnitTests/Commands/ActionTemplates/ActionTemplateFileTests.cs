using NordvikManager.Application.ActionTemplates;
using NordvikManager.Application.Exceptions;
using NordvikManager.Enums;
using System.Text.Json;

namespace NordvikManager.Application.UnitTests.Commands.ActionTemplates
{
    // The template format and an action's settings: what is stored, and what a wrong file is told.
    public class ActionTemplateFileTests
    {
        private const string Steps = "\"content\": [{ \"Type\": \"SendChat\", \"Data\": { \"Message\": \"%words%\" } }]";

        [Fact]
        public void Parse_ReadsATemplate()
        {
            var template = ActionTemplateFile.Parse("{ \"key\": \"shout\", \"name\": \"Shout\", \"category\": \"session\", \"forPlayers\": true, "
                + "\"start\": [\"chatCommand\", \"event\"], \"command\": \"/Shout\", \"hook\": 5, "
                + "\"settings\": [{ \"key\": \"words\", \"default\": \"Hé!\" }, { \"key\": \"times\", \"type\": \"number\", \"default\": 2 }], " + Steps + " }");

            Assert.Equal(("shout", "Shout", "session"), (template.Key, template.Name, template.Category));
            Assert.Equal(("chatCommand,event", "shout", Hook.Load, true), (template.Start, template.Command, template.Hook, template.ForPlayers));
            Assert.Equal("[{\"key\":\"words\",\"label\":\"words\",\"type\":\"text\",\"default\":\"Hé!\"},{\"key\":\"times\",\"label\":\"times\",\"type\":\"number\",\"default\":\"2\"}]", template.Settings);
            Assert.Equal("SendChat", JsonDocument.Parse(template.Content).RootElement[0].GetProperty("Type").GetString());
        }

        [Fact]
        public void Parse_FillsInWhatMayBeLeftOut()
        {
            var template = ActionTemplateFile.Parse("{ \"key\": \"a\", \"name\": \"A\", " + Steps + " }");

            Assert.Equal(("other", "manual", null, Hook.None, false), (template.Category, template.Start, template.Settings, template.Hook, template.ForPlayers));
        }

        [Theory]
        [InlineData("not json", "Not valid JSON")]
        [InlineData("[]", "is an object")]
        [InlineData("{ \"key\": \"a\", \"content\": [] }", "\"name\"")]
        [InlineData("{ \"key\": \"a\", \"name\": \"a/b\", \"content\": [] }", "\"name\"")]
        [InlineData("{ \"key\": \"A b\", \"name\": \"A\" }", "needs a \"key\"")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"category\": \"nope\" }", "no category 'nope'")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"start\": [\"magic\"] }", "can't start by 'magic'")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"start\": \"toolbar\" }", "\"start\" is a list")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"start\": [\"event\"] }", "needs a \"hook\"")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"start\": [\"event\"], \"hook\": 1 }", "needs a \"hook\"")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"start\": [\"chatCommand\"], \"command\": \"roll\" }", "/roll is built in")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\" }", "\"content\"")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"content\": [] }", "list of steps")]
        [InlineData("{ \"key\": \"a\", \"name\": \"A\", \"content\": [{ \"Data\": {} }] }", "list of steps")]
        public void Parse_SaysWhatIsWrong(string json, string says)
        {
            var e = Assert.Throws<WrongArgumentsException>(() => ActionTemplateFile.Parse(json));
            Assert.Contains(says, e.Message);
        }

        [Theory]
        [InlineData("{}", "JSON list")]
        [InlineData("[null]", "empty")]
        [InlineData("[{ \"label\": \"x\" }]", "can't be a setting's key")]
        [InlineData("[{ \"key\": \"2nd\" }]", "can't be a setting's key")]
        [InlineData("[{ \"key\": \"a\" }, { \"key\": \"A\" }]", "two settings")]
        [InlineData("[{ \"key\": \"playerId\" }]", "already gets")]
        [InlineData("[{ \"key\": \"MapId\" }]", "already gets")]
        [InlineData("[{ \"key\": \"data\" }]", "already gets")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"wizard\" }]", "no type 'wizard'")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"choice\" }]", "\"options\"")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"choice\", \"options\": [\"x\"], \"value\": \"y\" }]", "isn't one of its options")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"number\", \"default\": \"six\" }]", "isn't a number")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"number\", \"min\": 1, \"value\": 0 }]", "less than 1")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"number\", \"max\": 1.5, \"value\": 2 }]", "more than 1.5")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"yesNo\", \"value\": \"maybe\" }]", "true or false")]
        [InlineData("[{ \"key\": \"a\", \"type\": \"color\", \"value\": \"red;}\" }]", "colour")]
        [InlineData("[{ \"key\": \"a\", \"default\": [1] }]", "JSON list")]
        public void Settings_SayWhatIsWrong(string json, string says)
        {
            var e = Assert.Throws<WrongArgumentsException>(() => ActionSettings.Normalize(json));
            Assert.Contains(says, e.Message);
        }

        [Fact]
        public void Settings_AreVariables_TheValueOrElseTheDefault()
        {
            var settings = ActionSettings.Normalize("[{ \"key\": \"a\", \"default\": \"1\" }, { \"key\": \"b\", \"default\": \"1\", \"value\": \"2\" }, "
                + "{ \"key\": \"c\", \"default\": \"1\", \"value\": \"\" }, { \"key\": \"d\" }]");

            Assert.Equal(new Dictionary<string, object> { ["a"] = "1", ["b"] = "2", ["c"] = "", ["d"] = "" }, ActionSettings.Variables(settings));
            Assert.Null(ActionSettings.Normalize("[]"));
            Assert.Empty(ActionSettings.Variables(null));
        }

        [Fact]
        public void BuiltIns_Load_WithKeysOfTheirOwn()
        {
            var all = BuiltInActionTemplates.All;
            Assert.True(all.Count >= 8);
            Assert.Equal(all.Count, all.Select(t => t.Key).Distinct().Count());
        }

        [Theory]
        [InlineData("addon:dnd5e/fire_breath", "dnd5e", "fire_breath")]
        [InlineData("addon:a/b/c", "a/b", "c")]
        [InlineData("addon:x", "x", "")]
        public void Source_OfAnAddon(string source, string addon, string template) =>
            Assert.Equal((addon, template), ActionSource.OfAddon(source));

        [Theory]
        [InlineData(null)]
        [InlineData("builtin:x")]
        [InlineData("mine:x")]
        public void Source_OfNoAddon(string? source) => Assert.Null(ActionSource.OfAddon(source));
    }
}

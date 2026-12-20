using NordvikManager.Application.Services.Implementations.ChatTemplates;
using NordvikManager.Services.Implementations.ActionBody.Data;
using NordvikManager.Services.Implementations.ActionSteps;
using System.Linq;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // Covers the "Roll Damage"-style button of RollDice and SendChat messages (FollowUpActions).
    public class RollDiceStepDefinitionTests
    {
        private static ActionItemTemplate[] BuildFollowUpActions(RollDiceStepData stepData)
            => FollowUpActions.Build(stepData.FollowUpActionName, stepData.FollowUpActionLabel, stepData.FollowUpActionArgs);

        [Fact]
        public void BuildFollowUpActions_NoFollowUpActionName_ReturnsNull()
        {
            var result = BuildFollowUpActions(new RollDiceStepData { DiceString = "1d20" });

            Assert.Null(result);
        }

        [Fact]
        public void BuildFollowUpActions_ParsesArgsFromNameEqualsValueLines()
        {
            var stepData = new RollDiceStepData
            {
                DiceString = "1d20+3",
                FollowUpActionName = "dnd5e.roll_damage",
                FollowUpActionLabel = "Roll Damage",
                FollowUpActionArgs = "damage=1d6+3\ndamageType=Slashing\nname=Longsword",
            };

            var result = BuildFollowUpActions(stepData);

            var action = Assert.Single(result);
            Assert.Equal("dnd5e.roll_damage", action.ActionName);
            Assert.Equal("Roll Damage", action.Label);
            Assert.Equal("1d6+3", action.Args["damage"]);
            Assert.Equal("Slashing", action.Args["damageType"]);
            Assert.Equal("Longsword", action.Args["name"]);
        }

        [Fact]
        public void BuildFollowUpActions_NoLabelGiven_DefaultsToRoll()
        {
            var stepData = new RollDiceStepData
            {
                DiceString = "1d20",
                FollowUpActionName = "dnd5e.roll_damage",
            };

            var result = BuildFollowUpActions(stepData);

            Assert.Equal("Roll", Assert.Single(result).Label);
        }

        [Fact]
        public void BuildFollowUpActions_MalformedOrBlankLines_AreSkipped()
        {
            var stepData = new RollDiceStepData
            {
                DiceString = "1d20",
                FollowUpActionName = "dnd5e.roll_damage",
                FollowUpActionArgs = "\n  \ndamage=1d6\nnotAKeyValuePair\n=noKey",
            };

            var result = BuildFollowUpActions(stepData);

            var args = Assert.Single(result).Args;
            Assert.Single(args);
            Assert.Equal("1d6", args["damage"]);
        }
    }
}

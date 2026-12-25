using NordvikManager.Enums;
using NordvikManager.Services.Implementations.ActionSteps;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // The action editor renders entirely from this metadata (argument widgets, variable
    // autocomplete, step summaries), so a typo here silently degrades the editor.
    public class StepDefinitionMetadataTests
    {
        // Summary/DataType are constant expression-bodied members, so the steps don't need
        // their constructor dependencies (IServiceScopeFactory etc.) to be inspected.
        private static IActionStepDefinition[] AllSteps() =>
            typeof(IActionStepDefinition).Assembly.GetTypes()
                .Where(t => typeof(IActionStepDefinition).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface)
                .Select(t => (IActionStepDefinition)RuntimeHelpers.GetUninitializedObject(t))
                .ToArray();

        private static ActionDefinitionArgumentLookup Arg(string stepValue, string argName)
        {
            var step = AllSteps().Single(s => s.Value == stepValue);
            var def = StepDefinitionMetadata.Build(step);
            return new ActionDefinitionArgumentLookup(def, def.Arguments.Single(a => a.Name == argName));
        }

        private record ActionDefinitionArgumentLookup(NordvikManager.Models.ActionDefinitionResponse Step, NordvikManager.Models.ActionDefinitionArgument Arg);

        // ── Area arguments show only for the shapes they apply to (an empty Shape is a circle) ──

        [Theory]
        [InlineData("Find", "Radius", "circle|line|cone")]
        [InlineData("Find", "Width", "rect|line")]
        [InlineData("Find", "Height", "rect")]
        [InlineData("Find", "Angle", "cone")]
        [InlineData("Find", "Toward", "line|cone")]
        [InlineData("ShowMarker", "Radius", "circle|line|cone")]
        [InlineData("ShowMarker", "Height", "rect")]
        [InlineData("ShowMarker", "Angle", "cone")]
        [InlineData("ShowMarker", "Toward", "line|cone")]
        [InlineData("ShowMarker", "Text", "text")]
        [InlineData("RequestPoint", "Radius", "circle|line|cone")]
        [InlineData("RequestPoint", "Angle", "cone")]
        [InlineData("RequestPoint", "Text", "text")]
        [InlineData("RequestPoint", "MaxDistance", "circle|rect|text|none")]
        [InlineData("RequestPoint", "HighlightTokens", "circle|rect|line|cone")]
        public void AreaArguments_ShowForTheirShapes(string step, string argument, string shapes)
        {
            var arg = Arg(step, argument).Arg;

            Assert.Equal(new[] { shapes }, arg.Conditions!.Where(c => c.Field == "Shape").Select(c => c.Value));
            Assert.Equal("circle", Arg(step, "Shape").Arg.Default);
        }

        // An argument of one operation and one shape: the editor shows it only when both hold.
        [Theory]
        [InlineData("Toward", "line|cone")]
        [InlineData("Radius", "circle|line|cone")]
        [InlineData("Width", "rect|line|image")]
        [InlineData("Height", "rect|image")]
        [InlineData("Angle", "cone")]
        public void Element_ShapeArguments_ShowForAddAndTheirShapes(string argument, string shapes)
        {
            var arg = Arg("Element", argument).Arg;

            Assert.Equal(new[] { ("Operation", "Add"), ("Shape", shapes) },
                arg.Conditions!.Select(c => (c.Field, c.Value)).OrderBy(c => c.Field == "Shape").ToArray());
            // Older editors read one condition: the operation's.
            Assert.Equal("Operation", arg.ConditionField);
            Assert.Equal("circle", Arg("Element", "Shape").Arg.Default);
        }

        [Fact]
        public void AnArgumentWithOneCondition_SendsItBothWays()
        {
            var arg = Arg("Find", "Height").Arg;

            Assert.Equal(new[] { ("What", "tokens|elements"), ("Shape", "rect") }, arg.Conditions!.Select(c => (c.Field, c.Value)));
            Assert.Equal(new[] { ("What", "tokens|elements") }, Arg("Find", "Shape").Arg.Conditions!.Select(c => (c.Field, c.Value)));
            Assert.Null(Arg("Find", "Name").Arg.Conditions);
        }

        // ── What a step gives back: the editor shows it under the step and in the variables panel ──

        [Fact]
        public void EveryOutputArgument_DeclaresWhatItHolds()
        {
            var missing = AllSteps()
                .SelectMany(s => StepDefinitionMetadata.Build(s).Arguments.Where(a => a.IsOutput && a.Output == null).Select(a => $"{s.Value}.{a.Name}"))
                .ToList();

            Assert.Empty(missing);
        }

        [Fact]
        public void Find_ListsItsFieldsPerKind_AndFirstGivesOne()
        {
            var output = Arg("Find", "Output").Arg.Output;

            Assert.Equal("list", output.Kind);
            Assert.Equal("What", output.FieldsBy);
            Assert.Contains("cardId", output.FieldsByValue["tokens"]);
            Assert.Contains("isTemplate", output.FieldsByValue["cards"]);
            Assert.Contains("currentTrackName", output.FieldsByValue["playlists"]);
            Assert.Contains("mimeType", output.FieldsByValue["materials"]);
            Assert.Equal("First", output.SingleWhen);
        }

        // A ShowIf naming a kind Find doesn't know would hide its field for good.
        [Fact]
        public void Find_FieldsAreShownForKindsItKnows()
        {
            var find = StepDefinitionMetadata.Build(AllSteps().Single(s => s.Value == "Find"));
            var kinds = Arg("Find", "Output").Arg.Output.FieldsByValue.Keys;

            var unknown = find.Arguments.SelectMany(a => a.Conditions ?? Array.Empty<NordvikManager.Models.ArgumentCondition>())
                .Where(c => c.Field == "What").SelectMany(c => c.Value.Split('|')).Except(kinds);

            Assert.Empty(unknown);
        }

        [Fact]
        public void RollDice_IsAnObject_OrAValueWithSimpleOutput()
        {
            var output = Arg("RollDice", "OutputVariable").Arg.Output;

            Assert.Equal("object", output.Kind);
            Assert.Contains("result", output.Fields);
            Assert.Equal("SimpleOutput", output.ValueWhen);
        }

        [Theory]
        [InlineData("RunScript", "Output", "script")]
        [InlineData("ForEach", "ItemName", "item")]
        [InlineData("Property", "Output", "value")]
        [InlineData("SendRequest", "Output", "object")]
        public void OutputKinds(string step, string arg, string kind)
        {
            Assert.Equal(kind, Arg(step, arg).Arg.Output.Kind);
        }

        // A switch that is on unless turned off shows as on in the editor.
        [Fact]
        public void Defaults_AreSent()
        {
            Assert.Equal(true, Arg("RequestTargets", "StopIfCancelled").Arg.Default);
            Assert.Equal(true, Arg("RequestUserInput", "StopIfCancelled").Arg.Default);
            Assert.Null(Arg("RequestUserInput", "ShowDialog").Arg.Default);
        }

        // The step picker finds a step by what you want to do, e.g. "monsters" finds Find.
        [Theory]
        [InlineData("Find", "tokens")]
        [InlineData("Find", "monsters")]
        [InlineData("Find", "playlists")]
        [InlineData("Find", "materials")]
        [InlineData("RollDice", "random")]
        [InlineData("Property", "hp")]
        [InlineData("RequestUserInput", "ask")]
        public void Keywords_SayWhatAStepIsFor(string step, string keyword)
        {
            Assert.Contains(keyword, StepDefinitionMetadata.Build(AllSteps().Single(s => s.Value == step)).Keywords);
        }

        // The editor orders and colours exactly these groups (editorTheme.js).
        [Fact]
        public void EveryStep_IsInAGroupThePickerKnows()
        {
            Assert.Empty(AllSteps().Where(s => !StepCategories.All.Contains(s.Category)).Select(s => $"{s.Value}: {s.Category}"));
        }

        [Fact]
        public void EverySummaryPlaceholder_IsAnArgumentOfThatStep()
        {
            var problems = AllSteps()
                .Where(s => s.Summary != null)
                .SelectMany(s => Regex.Matches(s.Summary, @"\{(\w+)\}").Select(m => m.Groups[1].Value)
                    .Where(name => s.DataType?.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) == null)
                    .Select(name => $"{s.Value}: {{{name}}}"))
                .ToList();

            Assert.Empty(problems);
        }

        // The editor shows these as help text; a field without one leaves addon authors guessing
        // (e.g. Add Menu Item's Location gave no hint which menu ids exist).
        [Fact]
        public void EveryStepAndArgument_HasADescription()
        {
            var problems = AllSteps()
                .Select(StepDefinitionMetadata.Build)
                .SelectMany(d => (string.IsNullOrWhiteSpace(d.Description) ? new[] { $"{d.Value}: step description" } : Array.Empty<string>())
                    .Concat(d.Arguments.Where(a => string.IsNullOrWhiteSpace(a.Description)).Select(a => $"{d.Value}.{a.Name}")))
                .ToList();

            Assert.Empty(problems);
        }

        // Arguments the editor shows with their own widget: blocks of steps, action pickers, a
        // menu location picker, the kinds Find knows instead of a free-text What, and the
        // fixed-choice pickers.
        [Theory]
        [InlineData("If", "Then", "steps")]
        [InlineData("If", "Else", "steps")]
        [InlineData("ForEach", "Do", "steps")]
        [InlineData("ExecuteAction", "Value", "action")]
        [InlineData("RollDice", "FollowUpActionName", "action")]
        [InlineData("SendChat", "FollowUpActionName", "action")]
        [InlineData("AddMenuItem", "Location", "menulocation")]
        [InlineData("Find", "What", "findkind")]
        [InlineData("Find", "Shape", "areashape")]
        [InlineData("ShowMarker", "Shape", "markershape")]
        [InlineData("Element", "ImageId", "resourceid")]
        [InlineData("Element", "MapId", "mapid")]
        [InlineData("RequestPoint", "Shape", "pointshape")]
        [InlineData("RequestPoint", "SnapToGrid", "gridsnap")]
        public void Argument_UsesItsWidget(string step, string arg, string type)
        {
            Assert.Equal(type, Arg(step, arg).Arg.Type);
        }

        [Fact]
        public void EveryStep_HasASummary()
        {
            Assert.Empty(AllSteps().Where(s => string.IsNullOrWhiteSpace(s.Summary)).Select(s => s.Value));
        }

        [Fact]
        public void RunScript_ScriptIsCodeAndDeferred_OutputIsOutput()
        {
            var script = Arg("RunScript", "Script");
            Assert.Equal("code", script.Arg.Type);
            Assert.True(script.Arg.Deferred);
            Assert.False(script.Arg.IsOutput);
            Assert.Equal("Script {Script}[ → {Output}]", script.Step.Summary);

            Assert.True(Arg("RunScript", "Output").Arg.IsOutput);
        }

        [Theory]
        [InlineData("GetConnectedPlayers", "Value")]
        [InlineData("SetVariable", "Name")]
        [InlineData("ForEach", "ItemName")]
        [InlineData("Property", "Output")]
        [InlineData("RollDice", "OutputVariable")]
        public void VariableCreatingArguments_AreMarkedAsOutputs(string step, string arg)
        {
            Assert.True(Arg(step, arg).Arg.IsOutput);
        }

        [Fact]
        public void Blocks_AreDeferred_ButOrdinaryArgumentsAreNot()
        {
            Assert.True(Arg("If", "Then").Arg.Deferred);
            Assert.True(Arg("ForEach", "Do").Arg.Deferred);
            Assert.False(Arg("If", "Condition").Arg.Deferred);
        }

        [Fact]
        public void EveryHook_ListsItsVariables()
        {
            var hooks = HookInfo.GetAll();
            Assert.NotEmpty(hooks);
            Assert.Empty(hooks.Where(h => h.Variables.Length == 0).Select(h => h.Key));
            Assert.Equal(new[] { "ChatCommand", "ChatArgs", "ChatText", "Player", "battleMapId", "mapId" },
                hooks.Single(h => h.Key == nameof(Hook.ChatCommand)).Variables);
        }

        [Theory]
        [InlineData("GetData")]
        [InlineData("GetDetail")]
        [InlineData("SetDetail")]
        [InlineData("Calculate")]
        [InlineData("FilterCollection")]
        [InlineData("QueryData")]
        [InlineData("QueryProperties")]
        [InlineData("SendCommand")]
        public void RemovedSteps_AreGone(string step)
        {
            Assert.DoesNotContain(AllSteps(), s => s.Value == step);
        }
    }
}

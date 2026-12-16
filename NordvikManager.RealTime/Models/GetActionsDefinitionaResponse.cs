using Newtonsoft.Json;
using System.Collections.Generic;

namespace NordvikManager.Models
{
    public class ActionDefinitionArgument
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        /// <summary>Name of the sibling field that controls visibility.</summary>
        public string? ConditionField { get; set; }
        /// <summary>Required value of <see cref="ConditionField"/> for this argument to be shown.</summary>
        public string? ConditionValue { get; set; }
        /// <summary>
        /// Every condition (ShowIf) for this argument to be shown, all of which must hold;
        /// <see cref="ConditionField"/> / <see cref="ConditionValue"/> are the first, for older editors.
        /// </summary>
        public ArgumentCondition[]? Conditions { get; set; }
        /// <summary>True when the argument's value is the name of a variable the step creates.</summary>
        public bool IsOutput { get; set; }
        /// <summary>True when %tokens% in this argument are NOT filled in before the step runs.</summary>
        public bool Deferred { get; set; }
        /// <summary>The value the step uses when the argument isn't set (e.g. true for a switch that is on unless turned off).</summary>
        public object? Default { get; set; }
        /// <summary>The fixed choices (OptionsAttribute), e.g. a step's operations; null when it takes any value.</summary>
        public string[]? Options { get; set; }
        /// <summary>For an output argument: what the variable it names holds.</summary>
        public OutputShape? Output { get; set; }
    }

    /// <summary>One ShowIf condition: the field's name is a value, as keys are lower-cased on the way to players.</summary>
    public class ArgumentCondition
    {
        public string Field { get; set; }
        public string Value { get; set; }
    }

    /// <summary>What an output variable holds; see <see cref="VariableOutputAttribute"/>.</summary>
    public class OutputShape
    {
        public string Kind { get; set; }
        public string[] Fields { get; set; }
        public string? FieldsBy { get; set; }
        public Dictionary<string, string[]>? FieldsByValue { get; set; }
        public string? SingleWhen { get; set; }
        public string? ValueWhen { get; set; }
        public string? ItemOf { get; set; }
    }

    public class ActionDefinitionResponse
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string Value { get; set; }
        /// <summary>Optional one-line template, e.g. "Roll {DiceString}[ → {OutputVariable}]"; [..] segments drop when a placeholder in them is empty.</summary>
        public string? Summary { get; set; }
        public ActionDefinitionArgument[] Arguments { get; set; }
        /// <summary>What the step is for, in the words someone looking for it would use.</summary>
        public string[] Keywords { get; set; } = System.Array.Empty<string>();
    }

    [JsonObject]
    public class GetActionsDefinitionaResponse
    {
        public ActionDefinitionResponse[] StepDefinitions { get; set; }
        /// <summary>Old step types and the steps they now are (StepAliases): the editor shows an action's old steps in their new form.</summary>
        public StepAliasResponse[] Aliases { get; set; } = System.Array.Empty<StepAliasResponse>();
    }

    /// <summary>
    /// An old step type: run as <see cref="New"/>, with the fields in <see cref="Set"/> set and those in
    /// <see cref="Rename"/> renamed. Field names are values, never keys: the players' WebRTC client
    /// lower-cases the first letter of every key in an answer, which would turn "Operation" into "operation".
    /// </summary>
    public class StepAliasResponse
    {
        public string Old { get; set; }
        public string New { get; set; }
        public StepAliasField[] Set { get; set; } = System.Array.Empty<StepAliasField>();
        public StepAliasRename[] Rename { get; set; } = System.Array.Empty<StepAliasRename>();
    }

    public class StepAliasField
    {
        public string Field { get; set; }
        public string Value { get; set; }
    }

    public class StepAliasRename
    {
        public string From { get; set; }
        public string To { get; set; }
    }
}

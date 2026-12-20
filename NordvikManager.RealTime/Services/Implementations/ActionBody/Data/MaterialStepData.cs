using NordvikManager.Models;
using System;
using System.ComponentModel;

namespace NordvikManager.Services.Implementations.ActionBody.Data
{
    // The Material step: text materials (resources) an action keeps by key. Old SetResource,
    // UpdateResource, ReadResource and DeleteResource steps run as it (StepAliases).
    public class MaterialStepData
    {
        [Options("Save", "Update", "Read", "Delete")]
        [DefaultValue("Save")]
        [Description("Save text under a key (made if the key is new, overwritten if not); Update a material's text; Read one into a variable; or Delete one.")]
        public string? Operation { get; set; }

        [Description("Unique string key for the material (e.g. 'myaddon.config'). Save: required. Update, Read, Delete: takes priority over ResourceId when both are set.")]
        public string? Key { get; set; }

        [ShowIf("Operation", "Update|Read|Delete")]
        [UIType("resourceid")]
        [Description("The material. Pick one, or type a GUID / %variable%. Used when Key is not set.")]
        public string? ResourceId { get; set; }

        [ShowIf("Operation", "Save")]
        [Description("Display name for the material. Used only when creating a new one.")]
        public string? Name { get; set; }

        [ShowIf("Operation", "Save|Update")]
        [UIType("textarea")]
        [Description("Text content to store (JSON, plain text, etc.). Supports %variable% substitution.")]
        public string? Content { get; set; }

        [ShowIf("Operation", "Save|Update")]
        [Description("MIME type (e.g. 'application/json', 'text/plain'). Save: None when not set. Update: left unchanged when not set.")]
        public string? MimeType { get; set; }

        [ShowIf("Operation", "Save")]
        [Description("ID of the folder tree entry to place a new material in. Created at root when not set.")]
        public Guid? FolderId { get; set; }

        [ShowIf("Operation", "Save|Read")]
        [VariableOutput("value")]
        [Description("Save: variable for the material's GUID (optional). Read: variable for its text (required).")]
        public string? OutputVariable { get; set; }
    }
}

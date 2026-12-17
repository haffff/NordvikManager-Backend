using System;

namespace NordvikManager.Models
{
    /// <summary>
    /// The fixed choices of a step-data property, e.g. a step's Operation. The action editor offers
    /// them in a dropdown (still typeable, e.g. as a %variable%); the step checks the value itself.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class OptionsAttribute : Attribute
    {
        public string[] Values { get; }

        public OptionsAttribute(params string[] values) => Values = values;
    }
}

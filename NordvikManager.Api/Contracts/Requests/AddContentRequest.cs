using System;

namespace NordvikManager.Controllers.Requests
{
    public class AddContentRequest
    {
        /// <summary>The item's id on Central.</summary>
        public Guid Id { get; set; }
        /// <summary>The folder of the Materials panel to put it in; none = the top.</summary>
        public Guid? ParentFolder { get; set; }
    }
}

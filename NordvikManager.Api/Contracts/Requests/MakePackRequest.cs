using System;
using System.Collections.Generic;

namespace NordvikManager.Controllers.Requests
{
    public class MakePackRequest
    {
        /// <summary>The cards to put into the pack, in this order.</summary>
        public List<Guid> CardIds { get; set; } = new();
    }
}

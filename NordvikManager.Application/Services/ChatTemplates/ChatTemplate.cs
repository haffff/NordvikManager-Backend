namespace NordvikManager.Application.Services.Implementations.ChatTemplates
{
    public class ChatTemplate
    {
        public virtual string Type => "Generic";
        public string Message { get; set; }
        public string Color { get; set; }
        public string BorderColor { get; set; }
        public string Title { get; set; }

        // Optional follow-up buttons shown under the message (e.g. "Roll Damage"), each
        // carrying its own baked-in Args so the click doesn't need to re-derive them.
        public ActionItemTemplate[] Actions { get; set; }
    }
}

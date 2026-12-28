namespace NordvikManager.Services.Implementations.ActionSteps
{
    /// <summary>The step picker's groups, by what a GM wants to do. The editor orders and colours them (editorTheme.js).</summary>
    public static class StepCategories
    {
        public const string Ask = "Ask a player";
        public const string Chat = "Chat & dice";
        public const string Map = "Map";
        public const string TurnOrder = "Turn order";
        public const string Data = "Cards & data";
        public const string Properties = "Properties";
        public const string Sound = "Sound";
        public const string Logic = "Logic";
        public const string Screen = "Screen & menus";
        public const string Permissions = "Permissions";
        public const string Advanced = "Advanced";

        public static readonly string[] All = { Ask, Chat, Map, TurnOrder, Data, Properties, Sound, Logic, Screen, Permissions, Advanced };
    }
}

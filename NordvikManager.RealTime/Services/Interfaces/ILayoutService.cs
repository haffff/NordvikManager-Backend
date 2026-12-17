using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Services.Implementations;

namespace NordvikManager.Services.Interfaces
{
    /// <summary>
    /// Layouts (arrangements of panels), shared by the Layout action step and the AI's layout tools.
    /// Through the lobby's layout_* commands as the call's player (<see cref="GameCall"/>); a wrong
    /// input or a refusal throws <see cref="GameRefusedException"/>.
    /// </summary>
    public interface ILayoutService
    {
        /// <summary>
        /// Saves a layout built from a spec or a preset (LayoutBuilder), its map panel on a battle map
        /// view (empty: the one the player looks at, or the game's first); its id.
        /// </summary>
        Task<Guid> CreateAsync(GameCall call, string name, JToken spec, Guid? battleMapId, bool makeDefault, bool share,
            System.Collections.Generic.Dictionary<string, object>? variables = null);

        /// <summary>Everyone may read it, as the Layouts panel's share button does: else players can't load it.</summary>
        Task ShareAsync(GameCall call, Guid layoutId);

        /// <summary>Switches everyone in the game to the layout now (shared first).</summary>
        Task ApplyAsync(GameCall call, Guid layoutId);

        /// <summary>The layout players get on joining.</summary>
        Task SetDefaultAsync(GameCall call, Guid layoutId);

        /// <summary>One player's own layout, in place of the default; null puts them back on the default.</summary>
        Task AssignAsync(GameCall call, Guid playerId, Guid? layoutId);

        Task DeleteAsync(GameCall call, Guid layoutId);
    }
}

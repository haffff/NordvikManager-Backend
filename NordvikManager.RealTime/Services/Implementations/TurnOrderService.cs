using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.TurnOrder;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Handlers;

namespace NordvikManager.Services.Implementations
{
    /// <summary>A map's turn order (<see cref="ITurnOrderService"/>): what the turn order steps and the AI's tools do.</summary>
    public sealed class TurnOrderService : ITurnOrderService
    {
        public async Task<TurnOrderNotice> ChangeAsync(GameCall call, Guid mapId, TurnOrderCommand change)
        {
            var processed = await call.RunAsync(TurnOrderMessages.CommandName(change.Operation), Message(mapId, change));

            // The handler replaces the message's data with what changed (TurnOrderMessages.NoticeData).
            return processed.Data is JObject notice && notice.ContainsKey("turnChanged")
                ? notice.ToObject<TurnOrderNotice>() ?? new TurnOrderNotice { MapId = mapId }
                : new TurnOrderNotice { MapId = mapId };
        }

        /// <summary>The turnorder_* message a client sends for the change (camelCase, read by TurnOrderMessages.ToCommand).</summary>
        private static JObject Message(Guid mapId, TurnOrderCommand change)
        {
            var data = new JObject { ["mapId"] = mapId };
            if (change.Entries != null)
            {
                data["entries"] = new JArray(change.Entries.Select(entry =>
                {
                    var item = new JObject();
                    if (entry.ElementId != null) item["elementId"] = entry.ElementId;
                    if (entry.Name != null) item["name"] = entry.Name;
                    if (entry.Initiative != null) item["initiative"] = entry.Initiative;
                    if (entry.Hidden != null) item["hidden"] = entry.Hidden;
                    return item;
                }));
            }
            if (change.EntryId != null) data["entryId"] = change.EntryId;
            if (change.ElementId != null) data["elementId"] = change.ElementId;
            if (change.Name != null) data["name"] = change.Name;
            if (change.Initiative != null) data["initiative"] = change.Initiative;
            if (change.ClearInitiative) data["clearInitiative"] = true;
            if (change.Hidden != null) data["hidden"] = change.Hidden;
            if (change.SortAfter) data["sortAfter"] = true;
            if (change.EntryIds != null) data["entryIds"] = new JArray(change.EntryIds.Select(id => (object)id).ToArray());
            if (change.ElementIds != null) data["elementIds"] = new JArray(change.ElementIds.Select(id => (object)id).ToArray());
            data["direction"] = change.Direction;
            if (change.Clear) data["clear"] = true;
            return data;
        }
    }
}

using System;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Properties.GetProperties;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Services.Interfaces;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Implementations
{
    /// <summary>Properties (<see cref="IPropertyService"/>): what the property steps and the AI's property tools do.</summary>
    public sealed class PropertyService : IPropertyService
    {
        public async Task<PropertyDTO?> FindAsync(GameCall call, Guid parentId, string name) =>
            (await call.Mediator.Send(new GetPropertiesCommand
            {
                Player = call.Player,
                ParentID = parentId,
                PropertyName = name,
            })).FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));

        public async Task<bool> SetAsync(GameCall call, Guid parentId, string name, string value, PropertyWrite? how = null)
        {
            how ??= new PropertyWrite();
            var existing = await FindAsync(call, parentId, name);
            if (existing == null)
            {
                await call.RunAsync(WebSocketCommandNames.PropertyAdd, JObject.FromObject(new PropertyDTO
                {
                    Name = name,
                    ParentID = parentId,
                    Value = value,
                    EntityName = how.EntityName,
                    IsProtected = how.Protect,
                }));
                return false;
            }

            if (existing.IsProtected && how.RefuseProtected)
                throw new GameRefusedException($"\"{name}\" is protected: only the game's actions set it.");

            // The whole property, as a client sends it: property_update takes its protection from what it's sent.
            existing.Value = value;
            existing.IsProtected = existing.IsProtected || how.Protect;
            await call.RunAsync(WebSocketCommandNames.PropertyUpdate, JObject.FromObject(existing));
            return true;
        }

        // property_remove carries the bare property id as its data (PropertiesHandler.RemoveProperty).
        public Task RemoveAsync(GameCall call, Guid propertyId) =>
            call.RunAsync(WebSocketCommandNames.PropertyRemove, new JValue(propertyId.ToString()));
    }
}

using System;
using System.Linq;
using System.Threading;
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

        // One property's changes and sets wait for each other. A fixed set of locks (two properties may
        // share one), so nothing piles up. Never taken twice by one caller: hooks run on their own.
        private readonly SemaphoreSlim[] locks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

        private async Task<T> OneAtATime<T>(Guid parentId, string name, Func<Task<T>> work)
        {
            var gate = locks[(HashCode.Combine(parentId, name) & int.MaxValue) % locks.Length];
            await gate.WaitAsync();
            try
            {
                return await work();
            }
            finally
            {
                gate.Release();
            }
        }

        public Task<bool> SetAsync(GameCall call, Guid parentId, string name, string value, PropertyWrite? how = null) =>
            OneAtATime(parentId, name, () => WriteAsync(call, parentId, name, value, how));

        public Task<decimal> ChangeAsync(GameCall call, Guid parentId, string name, PropertyChange change) =>
            OneAtATime(parentId, name, async () =>
            {
                var existing = await FindAsync(call, parentId, name);
                if (existing?.IsProtected == true)
                    throw new GameRefusedException($"\"{name}\" is protected: its value can't be read, so it can only be set.");

                // An empty value is as good as none.
                var current = string.IsNullOrWhiteSpace(existing?.Value)
                    ? change.Start ?? throw new GameRefusedException($"There is no value in \"{name}\" to change: give the value to start from.")
                    : PropertyChange.Number(existing.Value) ?? throw new GameRefusedException($"\"{name}\" is \"{existing.Value}\", not a number.");

                var value = change.Apply(current);
                if (value != current || string.IsNullOrWhiteSpace(existing?.Value))
                    await WriteAsync(call, parentId, name, PropertyChange.Text(value), new PropertyWrite { EntityName = change.EntityName });
                return value;
            });

        private async Task<bool> WriteAsync(GameCall call, Guid parentId, string name, string value, PropertyWrite? how)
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

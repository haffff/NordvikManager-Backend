using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NordvikManager.Data.Contexts;
using NordvikManager.Infrastructure.MySql;
using Xunit;

namespace NordvikManager.Tests.Database
{
    // MySQL has no migrations: at startup it gets what the model has and the database lacks.
    // The plan is checked against the real model (its operations, from a SQLite context: a MySQL
    // one connects as it's made); MySQL's own SQL generator turns it into statements.
    public class MySqlSchemaUpgradeTests
    {
        private static System.Collections.Generic.IReadOnlyList<MigrationOperation> ModelOperations()
        {
            using var context = new DndOneContext(new DbContextOptionsBuilder<DndOneContext>().UseSqlite("Data Source=:memory:").Options);
            return MySqlSchemaUpgrade.AllOperations(context);
        }

        // A database with everything in the model, as EnsureCreated would have made it.
        private static MySqlSchemaUpgrade.ExistingSchema Everything(System.Collections.Generic.IReadOnlyList<MigrationOperation> all)
        {
            var existing = new MySqlSchemaUpgrade.ExistingSchema();
            foreach (var table in all.OfType<CreateTableOperation>())
                foreach (var column in table.Columns)
                    existing.AddColumn(table.Name.ToLowerInvariant(), column.Name.ToLowerInvariant());
            foreach (var index in all.OfType<CreateIndexOperation>())
                existing.AddIndex(index.Table, index.Name);
            return existing;
        }

        [Fact]
        public void UpToDate_AddsNothing_WhateverTheNamesCase()
        {
            var all = ModelOperations();

            Assert.Empty(MySqlSchemaUpgrade.Plan(all, Everything(all)));
        }

        [Fact]
        public void OlderDatabase_GetsTheMissingTablesColumnsAndIndexes_Only()
        {
            var all = ModelOperations();
            var existing = Everything(all);
            existing.Columns.Remove("AssistantSettings");
            existing.Columns["Players"].Remove("IsAgent");
            existing.Columns["Players"].Remove("AgentOwnerPlayerId");
            existing.Columns.Remove("AgentTokens");
            existing.Indexes.Remove("AgentTokens");

            var plan = MySqlSchemaUpgrade.Plan(ModelOperations(), existing);

            Assert.Equal(new[] { "AgentTokens", "AssistantSettings" }, plan.OfType<CreateTableOperation>().Select(t => t.Name).OrderBy(n => n));
            var columns = plan.OfType<AddColumnOperation>().ToList();
            Assert.Equal(new[] { "AgentOwnerPlayerId", "IsAgent" }, columns.Select(c => c.Name).OrderBy(n => n));
            Assert.All(columns, c => Assert.Equal("Players", c.Table));
            // Existing players get false, not a value MySQL picks.
            Assert.Equal(false, columns.Single(c => c.Name == "IsAgent").DefaultValue);
            Assert.Null(columns.Single(c => c.Name == "AgentOwnerPlayerId").DefaultValue);
            Assert.All(plan.OfType<CreateIndexOperation>(), i => Assert.Equal("AgentTokens", i.Table));
            Assert.Equal(2, plan.OfType<CreateIndexOperation>().Count());
        }
    }
}

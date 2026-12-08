using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace NordvikManager.Infrastructure.MySql
{
    /// <summary>
    /// MySQL has no migrations (see DndOneContext): EnsureCreated builds a new database, but never
    /// changes an existing one. At startup this adds what the model has and the database lacks:
    /// tables, columns and indexes. Additive only: it never drops, renames or retypes anything, so
    /// a change that needs that still needs real MySQL migrations.
    /// </summary>
    public static class MySqlSchemaUpgrade
    {
        /// <summary>What the database has: columns per table, and index names per table (case ignored, as MySQL on Windows lowercases names).</summary>
        public sealed class ExistingSchema
        {
            public Dictionary<string, HashSet<string>> Columns { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, HashSet<string>> Indexes { get; } = new(StringComparer.OrdinalIgnoreCase);

            public void AddColumn(string table, string column) => Of(Columns, table).Add(column);
            public void AddIndex(string table, string index) => Of(Indexes, table).Add(index);

            private static HashSet<string> Of(Dictionary<string, HashSet<string>> map, string table) =>
                map.TryGetValue(table, out var set) ? set : map[table] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Adds the missing tables, columns and indexes; returns how many changes it made.</summary>
        public static int AddMissing(DbContext context)
        {
            var model = context.GetService<IDesignTimeModel>().Model;
            var plan = Plan(AllOperations(context), ReadExisting(context));
            if (plan.Count == 0)
                return 0;

            var commands = context.GetService<IMigrationsSqlGenerator>().Generate(plan, model);
            context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
            return plan.Count;
        }

        /// <summary>The operations that would create the whole model in an empty database.</summary>
        public static IReadOnlyList<MigrationOperation> AllOperations(DbContext context) =>
            context.GetService<IMigrationsModelDiffer>()
                .GetDifferences(null, context.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        /// <summary>
        /// Of <paramref name="all"/> (from <see cref="AllOperations"/>), what <paramref name="existing"/>
        /// lacks: a missing table whole (its foreign keys with it), a missing column of an existing
        /// table, a missing index. Existing rows get the type's default in a new required column.
        /// </summary>
        public static List<MigrationOperation> Plan(IReadOnlyList<MigrationOperation> all, ExistingSchema existing)
        {
            var plan = new List<MigrationOperation>();
            foreach (var table in all.OfType<CreateTableOperation>())
            {
                if (!existing.Columns.TryGetValue(table.Name, out var columns))
                {
                    plan.Add(table);
                    continue;
                }
                foreach (var column in table.Columns.Where(c => !columns.Contains(c.Name)))
                {
                    if (!column.IsNullable && column.DefaultValue == null && column.DefaultValueSql == null
                        && column.ComputedColumnSql == null && column.ClrType.IsValueType)
                        column.DefaultValue = Activator.CreateInstance(column.ClrType);
                    plan.Add(column);
                }
            }

            foreach (var index in all.OfType<CreateIndexOperation>())
                if (!(existing.Indexes.TryGetValue(index.Table, out var names) && names.Contains(index.Name)))
                    plan.Add(index);

            return plan;
        }

        private static ExistingSchema ReadExisting(DbContext context)
        {
            var schema = new ExistingSchema();
            var connection = context.Database.GetDbConnection();
            context.Database.OpenConnection();
            try
            {
                Read(connection, "SELECT TABLE_NAME, COLUMN_NAME FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()", schema.AddColumn);
                Read(connection, "SELECT DISTINCT TABLE_NAME, INDEX_NAME FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE()", schema.AddIndex);
            }
            finally
            {
                context.Database.CloseConnection();
            }
            return schema;
        }

        private static void Read(DbConnection connection, string sql, Action<string, string> add)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            while (reader.Read())
                add(reader.GetString(0), reader.GetString(1));
        }
    }
}

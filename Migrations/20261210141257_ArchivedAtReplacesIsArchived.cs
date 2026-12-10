using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Laneway.Api.Migrations
{
    /// <inheritdoc />
    public partial class ArchivedAtReplacesIsArchived : Migration
    {
        private static readonly (string Table, string ActivityType, string DataKey)[] Archivables =
        [
            ("Boards", "ArchiveBoard", "board"),
            ("Lists", "ArchiveList", "list"),
            ("Cards", "ArchiveCard", "card"),
            ("Checklists", "ArchiveChecklist", "checklist")
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, activityType, dataKey) in Archivables)
            {
                migrationBuilder.AddColumn<DateTime>(
                    name: "ArchivedAt",
                    table: table,
                    type: "timestamp with time zone",
                    nullable: true);

                migrationBuilder.Sql($"""
                    UPDATE "{table}" AS item
                    SET "ArchivedAt" = COALESCE(
                        (SELECT max(entry."CreatedAt")
                         FROM "ActivityEntries" AS entry
                         WHERE entry."Type" = '{activityType}'
                           AND entry."Data" -> '{dataKey}' ->> 'id' = item."Id"::text),
                        now())
                    WHERE item."IsArchived";
                    """);

                migrationBuilder.DropColumn(
                    name: "IsArchived",
                    table: table);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, _, _) in Archivables)
            {
                migrationBuilder.AddColumn<bool>(
                    name: "IsArchived",
                    table: table,
                    type: "boolean",
                    nullable: false,
                    defaultValue: false);

                migrationBuilder.Sql($"""UPDATE "{table}" SET "IsArchived" = "ArchivedAt" IS NOT NULL;""");

                migrationBuilder.DropColumn(
                    name: "ArchivedAt",
                    table: table);
            }
        }
    }
}

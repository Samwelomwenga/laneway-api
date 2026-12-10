using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Laneway.Api.Migrations
{
    /// <inheritdoc />
    public partial class CopyJobBoardAndDestination : Migration
    {
        private const string Uuid = "'^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$'";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BoardId",
                table: "CopyJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DestinationId",
                table: "CopyJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql($"""
                UPDATE "CopyJobs" AS job
                SET "DestinationId" = COALESCE(
                    CASE
                        WHEN job."Kind" = 'List' AND job."Request" ->> 'boardId' ~ {Uuid}
                            THEN (job."Request" ->> 'boardId')::uuid
                        WHEN job."Kind" = 'Board' AND job."Request" ->> 'workspaceId' ~ {Uuid}
                            THEN (job."Request" ->> 'workspaceId')::uuid
                    END,
                    job."SourceId");
                """);

            migrationBuilder.Sql("""
                UPDATE "CopyJobs" AS job
                SET "BoardId" = CASE
                    WHEN job."Kind" = 'Board' THEN job."SourceId"
                    ELSE COALESCE(
                        (SELECT list."BoardId" FROM "Lists" AS list WHERE list."Id" = job."SourceId"),
                        job."DestinationId")
                END;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "BoardId",
                table: "CopyJobs",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "DestinationId",
                table: "CopyJobs",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "CopyJobs");

            migrationBuilder.DropColumn(
                name: "DestinationId",
                table: "CopyJobs");
        }
    }
}

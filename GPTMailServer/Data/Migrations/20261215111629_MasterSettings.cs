using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GPTMailServer.Data.Migrations
{
    /// <inheritdoc />
    public partial class MasterSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "mobileno",
                table: "mailuser",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "dateofbirth",
                table: "mailuser",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<bool>(
                name: "allowsignup",
                table: "domainlist",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "clientid",
                table: "domainlist",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "dkimcreatedat",
                table: "domainlist",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "dkimprivatekeyprotected",
                table: "domainlist",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "dkimpublickey",
                table: "domainlist",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "dkimselector",
                table: "domainlist",
                type: "character varying(63)",
                maxLength: 63,
                nullable: false,
                defaultValue: "default");

            migrationBuilder.AddColumn<int>(
                name: "maxusers",
                table: "domainlist",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "notes",
                table: "domainlist",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "postmasteraddress",
                table: "domainlist",
                type: "character varying(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "updatedat",
                table: "domainlist",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.CreateTable(
                name: "auditlog",
                columns: table => new
                {
                    auditlogid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    actoremail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    entity = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    entitykey = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    details = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ipaddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_auditlog", x => x.auditlogid);
                });

            migrationBuilder.CreateTable(
                name: "client",
                columns: table => new
                {
                    clientid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    contactperson = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updatedat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_client", x => x.clientid);
                });

            migrationBuilder.CreateTable(
                name: "clientapikey",
                columns: table => new
                {
                    clientapikeyid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    clientid = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    keyprefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    keyhash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    lastusedat = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    isrevoked = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clientapikey", x => x.clientapikeyid);
                    table.ForeignKey(
                        name: "fk_clientapikey_client_clientid",
                        column: x => x.clientid,
                        principalTable: "client",
                        principalColumn: "clientid",
                        onDelete: ReferentialAction.Cascade);
                });

            // Domains that already exist move to a "Default client" and keep sign-up open, as before this change.
            migrationBuilder.Sql(@"
INSERT INTO client (name, isactive)
SELECT 'Default client', TRUE
WHERE EXISTS (SELECT 1 FROM domainlist WHERE clientid = 0)
  AND NOT EXISTS (SELECT 1 FROM client WHERE name = 'Default client');

UPDATE domainlist
SET clientid = (SELECT clientid FROM client WHERE name = 'Default client'),
    allowsignup = TRUE
WHERE clientid = 0;");

            migrationBuilder.CreateIndex(
                name: "ix_domainlist_clientid",
                table: "domainlist",
                column: "clientid");

            migrationBuilder.AddCheckConstraint(
                name: "ck_domainlist_maxusers",
                table: "domainlist",
                sql: "maxusers IS NULL OR maxusers > 0");

            migrationBuilder.CreateIndex(
                name: "ix_auditlog_createdat",
                table: "auditlog",
                column: "createdat",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_client_name",
                table: "client",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clientapikey_clientid",
                table: "clientapikey",
                column: "clientid");

            migrationBuilder.CreateIndex(
                name: "ix_clientapikey_keyhash",
                table: "clientapikey",
                column: "keyhash",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_domainlist_client_clientid",
                table: "domainlist",
                column: "clientid",
                principalTable: "client",
                principalColumn: "clientid",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_domainlist_client_clientid",
                table: "domainlist");

            migrationBuilder.DropTable(
                name: "auditlog");

            migrationBuilder.DropTable(
                name: "clientapikey");

            migrationBuilder.DropTable(
                name: "client");

            migrationBuilder.DropIndex(
                name: "ix_domainlist_clientid",
                table: "domainlist");

            migrationBuilder.DropCheckConstraint(
                name: "ck_domainlist_maxusers",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "allowsignup",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "clientid",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "dkimcreatedat",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "dkimprivatekeyprotected",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "dkimpublickey",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "dkimselector",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "maxusers",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "notes",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "postmasteraddress",
                table: "domainlist");

            migrationBuilder.DropColumn(
                name: "updatedat",
                table: "domainlist");

            // Mailboxes made in Master Settings may have no mobile number or birth date; fill them before the columns become required again.
            migrationBuilder.Sql("UPDATE mailuser SET mobileno = '' WHERE mobileno IS NULL;");
            migrationBuilder.Sql("UPDATE mailuser SET dateofbirth = DATE '0001-01-01' WHERE dateofbirth IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "mobileno",
                table: "mailuser",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<DateOnly>(
                name: "dateofbirth",
                table: "mailuser",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);
        }
    }
}

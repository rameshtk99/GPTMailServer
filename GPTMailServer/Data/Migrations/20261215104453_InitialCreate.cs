using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GPTMailServer.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "domainlist",
                columns: table => new
                {
                    domainlistid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    domainname = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    isdelete = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_domainlist", x => x.domainlistid);
                    table.CheckConstraint("ck_domainlist_lowercase", "domainname = lower(domainname)");
                });

            migrationBuilder.CreateTable(
                name: "mailuser",
                columns: table => new
                {
                    mailuserid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    fullname = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    gender = table.Column<char>(type: "character(1)", nullable: false),
                    dateofbirth = table.Column<DateOnly>(type: "date", nullable: false),
                    mobileno = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    recoveryemail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    emailaddress = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    passwordhash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    salt = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    isactive = table.Column<bool>(type: "boolean", nullable: false),
                    isdelete = table.Column<bool>(type: "boolean", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    domainlistid = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mailuser", x => x.mailuserid);
                    table.CheckConstraint("ck_mailuser_email_lowercase", "emailaddress = lower(emailaddress)");
                    table.CheckConstraint("ck_mailuser_gender", "gender IN ('M', 'F', 'O')");
                    table.ForeignKey(
                        name: "fk_mailuser_domainlist_domainlistid",
                        column: x => x.domainlistid,
                        principalTable: "domainlist",
                        principalColumn: "domainlistid",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "draftsbox",
                columns: table => new
                {
                    draftsboxid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    mailuserid = table.Column<long>(type: "bigint", nullable: false),
                    subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    body = table.Column<string>(type: "text", nullable: true),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    isstarred = table.Column<bool>(type: "boolean", nullable: false),
                    isimportant = table.Column<bool>(type: "boolean", nullable: false),
                    hasattachments = table.Column<bool>(type: "boolean", nullable: false),
                    messageid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    inreplyto = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    threadid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    headers = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_draftsbox", x => x.draftsboxid);
                    table.ForeignKey(
                        name: "fk_draftsbox_mailuser_mailuserid",
                        column: x => x.mailuserid,
                        principalTable: "mailuser",
                        principalColumn: "mailuserid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inbox",
                columns: table => new
                {
                    inboxid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    mailuserid = table.Column<long>(type: "bigint", nullable: false),
                    senderemail = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    sendername = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    body = table.Column<string>(type: "text", nullable: true),
                    htmlbody = table.Column<string>(type: "text", nullable: true),
                    rawpath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    isread = table.Column<bool>(type: "boolean", nullable: false),
                    isstarred = table.Column<bool>(type: "boolean", nullable: false),
                    isimportant = table.Column<bool>(type: "boolean", nullable: false),
                    istrash = table.Column<bool>(type: "boolean", nullable: false),
                    isdeleted = table.Column<bool>(type: "boolean", nullable: false),
                    hasattachments = table.Column<bool>(type: "boolean", nullable: false),
                    isspam = table.Column<bool>(type: "boolean", nullable: false),
                    receivedat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    messageid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: false),
                    inreplyto = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    threadid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    headers = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox", x => x.inboxid);
                    table.ForeignKey(
                        name: "fk_inbox_mailuser_mailuserid",
                        column: x => x.mailuserid,
                        principalTable: "mailuser",
                        principalColumn: "mailuserid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sentbox",
                columns: table => new
                {
                    sentboxid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    mailuserid = table.Column<long>(type: "bigint", nullable: false),
                    subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    body = table.Column<string>(type: "text", nullable: true),
                    htmlbody = table.Column<string>(type: "text", nullable: true),
                    sentat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    isstarred = table.Column<bool>(type: "boolean", nullable: false),
                    isimportant = table.Column<bool>(type: "boolean", nullable: false),
                    hasattachments = table.Column<bool>(type: "boolean", nullable: false),
                    isdelete = table.Column<bool>(type: "boolean", nullable: false),
                    messageid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: false),
                    inreplyto = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    threadid = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: true),
                    headers = table.Column<string>(type: "jsonb", nullable: true),
                    deliverystatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sentbox", x => x.sentboxid);
                    table.ForeignKey(
                        name: "fk_sentbox_mailuser_mailuserid",
                        column: x => x.mailuserid,
                        principalTable: "mailuser",
                        principalColumn: "mailuserid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "draftboxattachments",
                columns: table => new
                {
                    draftboxattachmentsid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    draftsboxid = table.Column<long>(type: "bigint", nullable: false),
                    filename = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    filepath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    filesize = table.Column<long>(type: "bigint", nullable: false),
                    contenttype = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    downloadcount = table.Column<int>(type: "integer", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    hashsha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    isinline = table.Column<bool>(type: "boolean", nullable: false),
                    contentid = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_draftboxattachments", x => x.draftboxattachmentsid);
                    table.ForeignKey(
                        name: "fk_draftboxattachments_draftsbox_draftsboxid",
                        column: x => x.draftsboxid,
                        principalTable: "draftsbox",
                        principalColumn: "draftsboxid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "draftsboxrecipients",
                columns: table => new
                {
                    draftsboxrecipientsid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    draftsboxid = table.Column<long>(type: "bigint", nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    type = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    deliverystatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    readreceipt = table.Column<bool>(type: "boolean", nullable: false),
                    readat = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_draftsboxrecipients", x => x.draftsboxrecipientsid);
                    table.CheckConstraint("ck_draftsboxrecipients_type", "type IN ('to', 'cc', 'bcc')");
                    table.ForeignKey(
                        name: "fk_draftsboxrecipients_draftsbox_draftsboxid",
                        column: x => x.draftsboxid,
                        principalTable: "draftsbox",
                        principalColumn: "draftsboxid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inboxattachments",
                columns: table => new
                {
                    inboxattachmentsid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    inboxid = table.Column<long>(type: "bigint", nullable: false),
                    filename = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    filepath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    filesize = table.Column<long>(type: "bigint", nullable: false),
                    contenttype = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    downloadcount = table.Column<int>(type: "integer", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    hashsha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    isinline = table.Column<bool>(type: "boolean", nullable: false),
                    contentid = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inboxattachments", x => x.inboxattachmentsid);
                    table.ForeignKey(
                        name: "fk_inboxattachments_inbox_inboxid",
                        column: x => x.inboxid,
                        principalTable: "inbox",
                        principalColumn: "inboxid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outboundmessage",
                columns: table => new
                {
                    outboundmessageid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sentboxid = table.Column<long>(type: "bigint", nullable: true),
                    mailfrom = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    rawmessage = table.Column<byte[]>(type: "bytea", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outboundmessage", x => x.outboundmessageid);
                    table.ForeignKey(
                        name: "fk_outboundmessage_sentbox_sentboxid",
                        column: x => x.sentboxid,
                        principalTable: "sentbox",
                        principalColumn: "sentboxid",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "sentboxattachments",
                columns: table => new
                {
                    sentboxattachmentsid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sentboxid = table.Column<long>(type: "bigint", nullable: false),
                    filename = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    filepath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    filesize = table.Column<long>(type: "bigint", nullable: false),
                    contenttype = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    downloadcount = table.Column<int>(type: "integer", nullable: false),
                    createdat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    hashsha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    isinline = table.Column<bool>(type: "boolean", nullable: false),
                    contentid = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sentboxattachments", x => x.sentboxattachmentsid);
                    table.ForeignKey(
                        name: "fk_sentboxattachments_sentbox_sentboxid",
                        column: x => x.sentboxid,
                        principalTable: "sentbox",
                        principalColumn: "sentboxid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "sentboxrecipients",
                columns: table => new
                {
                    sentboxrecipientsid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    sentboxid = table.Column<long>(type: "bigint", nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    type = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    deliverystatus = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    readreceipt = table.Column<bool>(type: "boolean", nullable: false),
                    readat = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sentboxrecipients", x => x.sentboxrecipientsid);
                    table.CheckConstraint("ck_sentboxrecipients_type", "type IN ('to', 'cc', 'bcc')");
                    table.ForeignKey(
                        name: "fk_sentboxrecipients_sentbox_sentboxid",
                        column: x => x.sentboxid,
                        principalTable: "sentbox",
                        principalColumn: "sentboxid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outboundrecipient",
                columns: table => new
                {
                    outboundrecipientid = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    outboundmessageid = table.Column<long>(type: "bigint", nullable: false),
                    address = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    domain = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    nextattemptat = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    lastattemptat = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    lasterror = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    lockeduntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outboundrecipient", x => x.outboundrecipientid);
                    table.CheckConstraint("ck_outboundrecipient_status", "status IN ('pending', 'sent', 'failed')");
                    table.ForeignKey(
                        name: "fk_outboundrecipient_outboundmessage_outboundmessageid",
                        column: x => x.outboundmessageid,
                        principalTable: "outboundmessage",
                        principalColumn: "outboundmessageid",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_domainlist_domainname",
                table: "domainlist",
                column: "domainname",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_draftboxattachments_draftsboxid",
                table: "draftboxattachments",
                column: "draftsboxid");

            migrationBuilder.CreateIndex(
                name: "ix_draftsbox_folder",
                table: "draftsbox",
                columns: new[] { "mailuserid", "createdat" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_draftsboxrecipients_draftsboxid",
                table: "draftsboxrecipients",
                column: "draftsboxid");

            migrationBuilder.CreateIndex(
                name: "ix_inbox_folder",
                table: "inbox",
                columns: new[] { "mailuserid", "istrash", "isdeleted", "isspam", "receivedat" },
                descending: new[] { false, false, false, false, true });

            migrationBuilder.CreateIndex(
                name: "ix_inbox_mailuserid_messageid",
                table: "inbox",
                columns: new[] { "mailuserid", "messageid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inbox_mailuserid_threadid",
                table: "inbox",
                columns: new[] { "mailuserid", "threadid" });

            migrationBuilder.CreateIndex(
                name: "ix_inboxattachments_inboxid",
                table: "inboxattachments",
                column: "inboxid");

            migrationBuilder.CreateIndex(
                name: "ix_mailuser_domainlistid",
                table: "mailuser",
                column: "domainlistid");

            migrationBuilder.CreateIndex(
                name: "ix_mailuser_emailaddress",
                table: "mailuser",
                column: "emailaddress",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outboundmessage_sentboxid",
                table: "outboundmessage",
                column: "sentboxid");

            migrationBuilder.CreateIndex(
                name: "ix_outboundrecipient_due",
                table: "outboundrecipient",
                columns: new[] { "status", "nextattemptat" });

            migrationBuilder.CreateIndex(
                name: "ix_outboundrecipient_outboundmessageid",
                table: "outboundrecipient",
                column: "outboundmessageid");

            migrationBuilder.CreateIndex(
                name: "ix_sentbox_folder",
                table: "sentbox",
                columns: new[] { "mailuserid", "isdelete", "sentat" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "ix_sentbox_mailuserid_messageid",
                table: "sentbox",
                columns: new[] { "mailuserid", "messageid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sentboxattachments_sentboxid",
                table: "sentboxattachments",
                column: "sentboxid");

            migrationBuilder.CreateIndex(
                name: "ix_sentboxrecipients_email",
                table: "sentboxrecipients",
                column: "email");

            migrationBuilder.CreateIndex(
                name: "ix_sentboxrecipients_sentboxid",
                table: "sentboxrecipients",
                column: "sentboxid");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "draftboxattachments");

            migrationBuilder.DropTable(
                name: "draftsboxrecipients");

            migrationBuilder.DropTable(
                name: "inboxattachments");

            migrationBuilder.DropTable(
                name: "outboundrecipient");

            migrationBuilder.DropTable(
                name: "sentboxattachments");

            migrationBuilder.DropTable(
                name: "sentboxrecipients");

            migrationBuilder.DropTable(
                name: "draftsbox");

            migrationBuilder.DropTable(
                name: "inbox");

            migrationBuilder.DropTable(
                name: "outboundmessage");

            migrationBuilder.DropTable(
                name: "sentbox");

            migrationBuilder.DropTable(
                name: "mailuser");

            migrationBuilder.DropTable(
                name: "domainlist");
        }
    }
}

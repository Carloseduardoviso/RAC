using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
namespace RAC.Infrastructure.Migrations
{
    public partial class LocalModelDraftRevision : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema("rac_ai");
            migrationBuilder.CreateTable(
                name:"LocalModelDraftRevisions",
                schema:"rac_ai",
                columns:table=>new
                {
                    Id=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                    OwnerId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                    RequestId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                    Revision=table.Column<long>(type:"bigint",nullable:false),
                    Operation=table.Column<string>(type:"varchar(7)",unicode:false,maxLength:7,nullable:false,collation:"Latin1_General_100_BIN2"),
                    RequestSha256=table.Column<string>(type:"varchar(64)",unicode:false,maxLength:64,nullable:false,collation:"Latin1_General_100_BIN2"),
                    EndpointSha256=table.Column<string>(type:"varchar(64)",unicode:false,maxLength:64,nullable:false,collation:"Latin1_General_100_BIN2"),
                    SnapshotJson=table.Column<string>(type:"nvarchar(max)",maxLength:8192,nullable:false),
                    RecordedUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:false)
                },
                constraints:table=>
                {
                    table.PrimaryKey("PK_LocalModelDraftRevisions",x=>x.Id);
                    table.CheckConstraint("CK_LocalModelDraftRevisions_Digests","DATALENGTH([RequestSha256])=64 AND [RequestSha256] NOT LIKE '%[^0-9A-F]%' AND DATALENGTH([EndpointSha256])=64 AND [EndpointSha256] NOT LIKE '%[^0-9A-F]%'");
                    table.CheckConstraint("CK_LocalModelDraftRevisions_State","[Revision] BETWEEN 1 AND 256 AND ([Operation]='CREATE' AND DATALENGTH([Operation])=6 OR [Operation] IN ('REPLACE','ARCHIVE') AND DATALENGTH([Operation])=7) AND DATEPART(TZOFFSET,[RecordedUtc])=0 AND [Id]<>'00000000-0000-0000-0000-000000000000' AND [OwnerId]<>'00000000-0000-0000-0000-000000000000' AND [RequestId]<>'00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("CK_LocalModelDraftRevisions_Json","ISJSON([SnapshotJson])=1 AND DATALENGTH([SnapshotJson]) BETWEEN 4 AND 16384");
                });
            migrationBuilder.CreateIndex("IX_LocalModelDraftRevisions_OwnerId_RequestId","LocalModelDraftRevisions",
                new[]{"OwnerId","RequestId"},schema:"rac_ai",unique:true);
            migrationBuilder.CreateIndex("IX_LocalModelDraftRevisions_OwnerId_Revision","LocalModelDraftRevisions",
                new[]{"OwnerId","Revision"},schema:"rac_ai",unique:true);
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER [rac_ai].[TR_LocalModelDraftRevisions_AppendOnly] ON [rac_ai].[LocalModelDraftRevisions] INSTEAD OF UPDATE, DELETE AS BEGIN SET NOCOUNT ON; THROW 51055, ''Local model draft history is append-only'', 1; END;');");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM [rac_ai].[LocalModelDraftRevisions] WITH (TABLOCKX,HOLDLOCK)) THROW 51056, 'Local model draft history cannot be discarded', 1;");
            migrationBuilder.DropTable(name:"LocalModelDraftRevisions",schema:"rac_ai");
        }
    }
}

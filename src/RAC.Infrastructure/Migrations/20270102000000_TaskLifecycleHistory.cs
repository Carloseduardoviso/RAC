using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RAC.Infrastructure.Migrations
{
    public partial class TaskLifecycleHistory : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name:"TaskLifecycleEvents",
                schema:"rac",
                columns:table=>new
                {
                    TaskId=table.Column<Guid>(type:"uniqueidentifier",nullable:false),
                    MemberId=table.Column<string>(type:"nvarchar(80)",maxLength:80,nullable:false),
                    Attempt=table.Column<int>(type:"int",nullable:false),
                    EventKind=table.Column<int>(type:"int",nullable:false),
                    OccurredUtc=table.Column<DateTimeOffset>(type:"datetimeoffset",nullable:false)
                },
                constraints:table=>
                {
                    table.PrimaryKey("PK_TaskLifecycleEvents",x=>new{x.TaskId,x.Attempt,x.EventKind});
                    table.ForeignKey("FK_TaskLifecycleEvents_AgentTasks_TaskId",x=>x.TaskId,
                        principalSchema:"rac",principalTable:"AgentTasks",principalColumn:"Id",onDelete:ReferentialAction.Restrict);
                    table.CheckConstraint("CK_TaskLifecycleEvents_Valid",
                        "[TaskId] <> '00000000-0000-0000-0000-000000000000' AND [Attempt] BETWEEN 1 AND 3 AND [EventKind] BETWEEN 0 AND 3 AND [MemberId] COLLATE Latin1_General_100_BIN2 = 'lucas' AND DATALENGTH([MemberId]) = 10 AND DATEPART(TZOFFSET,[OccurredUtc]) = 0");
                });
            migrationBuilder.Sql("EXEC(N'CREATE TRIGGER rac.TR_TaskLifecycleEvents_AppendOnly ON rac.TaskLifecycleEvents AFTER UPDATE, DELETE AS BEGIN SET NOCOUNT ON; IF EXISTS (SELECT 1 FROM deleted) THROW 51000, ''Task lifecycle history is append-only.'', 1; END');");
        }
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF EXISTS (SELECT 1 FROM rac.TaskLifecycleEvents WITH (TABLOCKX,HOLDLOCK)) THROW 51000, 'Task lifecycle history cannot be discarded.', 1;");
            migrationBuilder.DropTable(name:"TaskLifecycleEvents",schema:"rac");
        }
    }
}
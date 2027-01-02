using Microsoft.EntityFrameworkCore;
using RAC.Application;
using RAC.Domain;

namespace RAC.Infrastructure;

internal sealed class RacTaskLifecycleEventRecord
{
    public Guid TaskId {get;set;}
    public string MemberId {get;set;}="";
    public int Attempt {get;set;}
    public RacTaskLifecycleHistory.Kind EventKind {get;set;}
    public DateTimeOffset OccurredUtc {get;set;}
}

internal static class RacTaskLifecycleEventModel
{
    internal const string Valid="[TaskId] <> '00000000-0000-0000-0000-000000000000' AND [Attempt] BETWEEN 1 AND 3 AND [EventKind] BETWEEN 0 AND 3 AND [MemberId] COLLATE Latin1_General_100_BIN2 = 'lucas' AND DATALENGTH([MemberId]) = 10 AND DATEPART(TZOFFSET,[OccurredUtc]) = 0";
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<RacTaskLifecycleEventRecord>(e=>
        {
            e.ToTable("TaskLifecycleEvents","rac",t=>
            {
                t.HasTrigger("TR_TaskLifecycleEvents_AppendOnly");
                t.HasCheckConstraint("CK_TaskLifecycleEvents_Valid",Valid);
            });
            e.HasKey(x=>new{x.TaskId,x.Attempt,x.EventKind});
            e.Property(x=>x.MemberId).HasMaxLength(80).IsRequired();
            e.HasOne<RacAgentTaskRecord>().WithMany().HasForeignKey(x=>x.TaskId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
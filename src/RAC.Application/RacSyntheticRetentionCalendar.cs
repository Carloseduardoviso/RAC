using System.Security.Cryptography;
using System.Text.Json;
namespace RAC.Application;

/// <summary>Read-only calendar for declared fictional archival review dates.
/// Never authorizes deletion, purging, retention changes or archival operations.</summary>
public static class RacSyntheticRetentionCalendar
{
    public enum Category { General,Financial,Audit }
    public sealed record Item(string Id,Category Category,DateOnly CreatedOn,int? ReviewAfterDays,bool DeclaredHold);
    public sealed record Row(Item Declaration,DateOnly? ReviewDate,string Status);
    public sealed record Report(IReadOnlyList<Row> Rows,string EvidenceSha256)
    {
        public int ProtectedCount=>Rows.Count(r=>r.Status=="PROTECTED_REVIEW_ONLY");
        public int ReviewDueCount=>Rows.Count(r=>r.Status=="REVIEW_DUE");
        public int UnknownCount=>Rows.Count(r=>r.Status=="REVIEW_DATE_UNKNOWN");
        public bool DeletionAuthorized=>false;
        public bool ArchivalExecuted=>false;
    }
    public static Report Review(string mode,DateOnly asOf,IReadOnlyList<Item> items)
    {
        if(mode!="SYNTHETIC_ONLY"||asOf==default||items is null||items.Count is <1 or >1000)
            throw new ArgumentException("Bounded fictional calendar required.");
        var input=items.ToArray();
        if(input.Any(x=>x is null||!DemoId(x.Id)||!Enum.IsDefined(x.Category)||x.CreatedOn==default||
            x.CreatedOn>asOf||x.ReviewAfterDays is <0 or >36500||
            (x.ReviewAfterDays.HasValue&&DateOnly.MaxValue.DayNumber-x.CreatedOn.DayNumber<x.ReviewAfterDays.Value))||
            input.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=input.Length)
            throw new ArgumentException("Invalid or duplicate fictional declaration.");
        input=input.OrderBy(x=>x.Id,StringComparer.Ordinal).ToArray();
        var rows=input.Select(x=>
        {
            DateOnly? date=x.ReviewAfterDays.HasValue?x.CreatedOn.AddDays(x.ReviewAfterDays.Value):null;
            string status=x.DeclaredHold||x.Category is Category.Financial or Category.Audit?"PROTECTED_REVIEW_ONLY":
                date is null?"REVIEW_DATE_UNKNOWN":date<=asOf?"REVIEW_DUE":"REVIEW_NOT_DUE";
            return new Row(x,date,status);
        }).ToArray();
        var digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {Schema="RAC_SYNTHETIC_RETENTION_CALENDAR_V1",AsOf=asOf,Items=input})));
        return new(Array.AsReadOnly(rows),digest);
    }
    private static bool DemoId(string? s)=>s is {Length:>5 and <=80}&&s.StartsWith("demo-",StringComparison.Ordinal)&&
        s.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
}

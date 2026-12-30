using System.Globalization;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;

namespace RAC.Application;

public sealed record RacExecutiveReportPreviewRequest(RacSyntheticExecutiveReportPreferences.Selection Selection,bool Download)
{
    /// <summary>Fixed wire format for the fictional preview, no account, destination, or source selectors.</summary>
    public static RacExecutiveReportPreviewRequest Parse(string? query)
    {
        if(query is null||query.Length is <1 or >300)throw Invalid();
        var fields=query.Split('&');
        if(fields.Length!=4||!fields[0].StartsWith("?cadence=",StringComparison.Ordinal)||
            !fields[1].StartsWith("periods=",StringComparison.Ordinal)||
            !fields[2].StartsWith("categories=",StringComparison.Ordinal)||
            !fields[3].StartsWith("format=",StringComparison.Ordinal))throw Invalid();
        var cadenceText=fields[0]["?cadence=".Length..];
        var countText=fields[1]["periods=".Length..];
        var categoryTexts=fields[2]["categories=".Length..].Split(',');
        var format=fields[3]["format=".Length..];
        if(!Enum.TryParse<Cadence>(cadenceText,out var cadence)||!Enum.IsDefined(cadence)||
            cadence.ToString()!=cadenceText||!int.TryParse(countText,NumberStyles.None,CultureInfo.InvariantCulture,out var count)||
            count is <1 or >12||count.ToString(CultureInfo.InvariantCulture)!=countText||
            categoryTexts.Length is <1 or >10||format is not ("preview" or "zip"))throw Invalid();
        var categories=new List<Category>();
        foreach(var name in categoryTexts)
        {
            if(!Enum.TryParse<Category>(name,out var category)||!Enum.IsDefined(category)||
                category.ToString()!=name||categories.Contains(category))throw Invalid();
            categories.Add(category);
        }
        return new(new(cadence,count,categories.OrderBy(x=>x.ToString(),StringComparer.Ordinal).ToArray()),format=="zip");
        static ArgumentException Invalid()=>new("Invalid fictional report preferences.");
    }
}

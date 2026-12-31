using System.IO.Compression;
using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Selection=RAC.Application.RacSyntheticExecutiveReportPreferences.Selection;

namespace RAC.Tests;

public sealed class RacSyntheticExecutiveReportPreferencesTests
{
    private static Selection Pick(Cadence cadence,int count,params Category[] categories)=>
        new(cadence,count,categories);

    [Fact]
    public void Default_preferences_preserve_the_existing_portal_package()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(
            Pick(Cadence.Monthly,2,Enum.GetValues<Category>()));
        Assert.Equal(RacSyntheticExecutiveReportDemo.Build().Zip,preview.Package.Zip);
        Assert.Equal(2,preview.Calendar.Windows.Count);
        Assert.False(preview.ReportDelivered);
        Assert.False(preview.ScheduleCreated);
    }

    [Fact]
    public void Latest_month_and_selected_categories_produce_only_requested_rows()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1,Category.Costs,Category.Operations));
        Assert.NotNull(preview.Package.Zip);
        using var zip=new ZipArchive(new MemoryStream(preview.Package.Zip),ZipArchiveMode.Read);
        using var reader=new StreamReader(zip.GetEntry("executive-series-demo.csv")!.Open());
        var rows=reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries).Skip(1).ToArray();
        Assert.Equal(25,rows.Length);
        Assert.All(rows,row=>Assert.Contains(",2028-02-01,2028-03-01,",row));
        Assert.Contains(rows,row=>row.Contains(",demo-cost,BRL,98.76,"));
        Assert.Contains(rows,row=>row.Contains(",demo-count,COUNT,0,"));
        Assert.Empty(preview.MissingPeriods);
    }

    [Fact]
    public void Missing_month_blocks_package_instead_of_returning_partial_history()
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,3,Category.Costs));
        Assert.Equal(new Window(new(2027,12,1),new(2028,1,1)),Assert.Single(preview.MissingPeriods));
        Assert.Null(preview.Package.Zip);
        Assert.Equal("EVIDENCE_INCOMPLETE",preview.Package.Status);
    }

    [Theory]
    [InlineData(Cadence.Daily)]
    [InlineData(Cadence.Weekly)]
    [InlineData(Cadence.Quarterly)]
    [InlineData(Cadence.Annual)]
    public void Other_cadences_preview_calendar_without_inventing_source_data(Cadence cadence)
    {
        var preview=RacSyntheticExecutiveReportDemo.Preview(Pick(cadence,1,Category.Learning));
        Assert.Equal(cadence,preview.Calendar.Frequency);
        Assert.Single(preview.MissingPeriods);
        Assert.Null(preview.Package.Zip);
        Assert.False(preview.NotificationsAuthorized);
    }

    [Fact]
    public void Category_selection_order_is_not_part_of_the_output_identity()
    {
        var a=RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1,Category.Costs,Category.Risks));
        var b=RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1,Category.Risks,Category.Costs));
        Assert.Equal(a.Package.Zip,b.Package.Zip);
    }

    [Fact]
    public void Preferences_require_nonempty_unique_known_categories_and_valid_count()
    {
        Assert.Throws<ArgumentException>(()=>RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1)));
        Assert.Throws<ArgumentException>(()=>RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1,Category.Costs,Category.Costs)));
        Assert.Throws<ArgumentException>(()=>RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,1,(Category)999)));
        Assert.Throws<ArgumentException>(()=>RacSyntheticExecutiveReportDemo.Preview(Pick(Cadence.Monthly,0,Category.Costs)));
    }
}

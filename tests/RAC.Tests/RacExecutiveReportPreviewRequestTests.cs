using RAC.Application;
using static RAC.Application.RacExecutiveReportPeriods;
using static RAC.Application.RacSyntheticExecutiveReport;
using Preview=RAC.Application.RacExecutiveReportPreviewRequest;

namespace RAC.Tests;

public sealed class RacExecutiveReportPreviewRequestTests
{
    [Fact]
    public void Valid_query_produces_a_real_selected_fictional_package()
    {
        var request=Preview.Parse("?cadence=Monthly&periods=1&categories=Costs,Operations&format=zip");
        Assert.Equal(Cadence.Monthly,request.Selection.Frequency);
        Assert.Equal(1,request.Selection.PeriodCount);
        Assert.Equal(new[]{Category.Costs,Category.Operations},request.Selection.Categories);
        Assert.True(request.Download);
        var result=RacSyntheticExecutiveReportDemo.Preview(request.Selection);
        Assert.NotNull(result.Package.Zip);
    }

    [Fact]
    public void Calendar_preview_without_data_remains_unavailable()
    {
        var request=Preview.Parse("?cadence=Weekly&periods=2&categories=Learning&format=preview");
        Assert.False(request.Download);
        var result=RacSyntheticExecutiveReportDemo.Preview(request.Selection);
        Assert.Equal(2,result.Calendar.Windows.Count);
        Assert.Equal(2,result.MissingPeriods.Count);
        Assert.Null(result.Package.Zip);
    }

    [Theory]
    [InlineData("?cadence=Monthly&periods=0&categories=Costs&format=preview")]
    [InlineData("?cadence=Monthly&periods=13&categories=Costs&format=preview")]
    [InlineData("?cadence=Monthly&periods=1&categories=Costs,Costs&format=preview")]
    [InlineData("?cadence=Monthly&periods=1&categories=Unknown&format=preview")]
    [InlineData("?cadence=Monthly&periods=1&categories=Costs&format=other")]
    [InlineData("?cadence=Monthly&periods=1&categories=Costs")]
    public void Unsupported_preferences_do_not_generate_a_request(string query)=>
        Assert.Throws<ArgumentException>(()=>Preview.Parse(query));
}

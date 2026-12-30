using Inventory = RAC.Application.RacSyntheticDatasetDeclarationInventory;

namespace RAC.Tests;

public sealed class RacSyntheticDatasetDeclarationInventoryTests
{
    private static Inventory.Entry Item(string id,string? license="DEMO-LICENSE",string? source="DEMO-SOURCE",
        string? review="DEMO-REVIEW")=>new(id,10,license,source,review);

    [Fact]
    public void Counts_complete_declarations_without_authenticating_permission()
    {
        var r=Inventory.Summarize([Item("DEMO-A"),Item("DEMO-B")]);
        Assert.Equal("SYNTHETIC_ONLY",r.Scope);
        Assert.Equal(2,r.DatasetCount);
        Assert.Equal(20,r.DeclaredRowCount);
        Assert.Equal(2,r.CompleteMetadataCount);
        Assert.False(r.SourceAuthenticated);
        Assert.False(r.TrainingAuthorized);
    }

    [Fact]
    public void Missing_metadata_is_visible_without_inventing_values()
    {
        var r=Inventory.Summarize([Item("DEMO-A",license:null),Item("DEMO-B",source:null),Item("DEMO-C",review:null)]);
        Assert.Equal(0,r.CompleteMetadataCount);
        Assert.Equal(1,r.MissingLicenseCount);
        Assert.Equal(1,r.MissingSourceCount);
        Assert.Equal(1,r.MissingReviewCount);
    }

    [Fact]
    public void Rejects_duplicate_and_nonfictional_labels()
    {
        var a=Item("DEMO-A");
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize([a,a]));
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize([a with{DatasetId="REAL"}]));
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize([a with{SourceReference="https://example.org"}]));
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize([a with{DeclaredRows=-1}]));
    }

    [Fact]
    public void Empty_population_is_zero_and_bounds_are_enforced()
    {
        Assert.Equal(0,Inventory.Summarize([]).DatasetCount);
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize(Enumerable.Range(0,101)
            .Select(i=>Item("DEMO-"+i)).ToArray()));
        Assert.Throws<ArgumentException>(()=>Inventory.Summarize([Item("DEMO-A") with {DeclaredRows=1000001}]));
    }
}

using Summary = RAC.Application.RacSyntheticArchiveCategorySummary;

namespace RAC.Tests;

public sealed class RacSyntheticArchiveCategorySummaryTests
{
    private static Summary.Entry Item(string id,string category,int bytes) => new(id,category,bytes);

    [Fact]
    public void All_eight_declared_categories_appear_even_when_empty()
    {
        var result=Summary.Summarize([]);
        Assert.Equal("SYNTHETIC_ONLY",result.Scope);
        Assert.Equal(new[]{"IMMEDIATE","SHORT_TERM","LONG_TERM","INSTITUTIONAL","SCIENTIFIC","HISTORICAL","OBSOLETE","QUARANTINE"},
            result.Categories.Select(c=>c.Category));
        Assert.All(result.Categories,c=>{Assert.Equal(0,c.Count);Assert.Equal(0,c.DeclaredBytes);});
    }

    [Fact]
    public void Declared_counts_and_sizes_are_aggregated_without_classifying_documents()
    {
        var result=Summary.Summarize([Item("DEMO-A","SCIENTIFIC",120),Item("DEMO-B","SCIENTIFIC",80),
            Item("DEMO-C","QUARANTINE",50),Item("DEMO-D","OBSOLETE",0)]);
        Assert.Equal(4,result.TotalCount);
        Assert.Equal(250,result.TotalDeclaredBytes);
        var scientific=Assert.Single(result.Categories,c=>c.Category=="SCIENTIFIC");
        Assert.Equal(2,scientific.Count);
        Assert.Equal(200,scientific.DeclaredBytes);
        Assert.Equal(1,Assert.Single(result.Categories,c=>c.Category=="OBSOLETE").Count);
        Assert.Equal(50,Assert.Single(result.Categories,c=>c.Category=="QUARANTINE").DeclaredBytes);
    }

    [Fact]
    public void Input_order_does_not_change_category_totals()
    {
        var a=Item("DEMO-A","IMMEDIATE",100);
        var b=Item("DEMO-B","INSTITUTIONAL",200);
        var first=Summary.Summarize([a,b]);
        var second=Summary.Summarize([b,a]);
        Assert.Equal(first.Categories,second.Categories);
    }

    [Fact]
    public void Invalid_or_duplicate_declarations_are_refused()
    {
        var a=Item("DEMO-A","SCIENTIFIC",100);
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([a,a]));
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([a,a with {Category="QUARANTINE"}]));
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([a with {Category="UNKNOWN"}]));
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([a with {DocumentId="REAL-ID"}]));
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([a with {DeclaredBytes=-1}]));
    }

    [Fact]
    public void Population_and_sizes_are_bounded()
    {
        Assert.Throws<ArgumentException>(()=>Summary.Summarize(Enumerable.Range(0,101)
            .Select(i=>Item("DEMO-"+i,"HISTORICAL",1)).ToArray()));
        Assert.Throws<ArgumentException>(()=>Summary.Summarize([Item("DEMO-A","HISTORICAL",100000001)]));
    }
}

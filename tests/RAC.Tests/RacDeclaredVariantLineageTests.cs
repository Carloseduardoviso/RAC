using RAC.Application;

namespace RAC.Tests;

public sealed class RacDeclaredVariantLineageTests
{
    private static readonly DateTimeOffset Declared=new(2026,1,1,0,0,0,TimeSpan.Zero);
    private static string Hash(char c)=>new(c,64);
    private static RacDeclaredVariantLineage.ManifestReceipt Manifest()
        =>RacDeclaredVariantLineage.Seal(new("fixture-study",Declared,Declared.AddDays(7),
            ["root-a","root-b","child-a","child-b"]));

    private static RacDeclaredVariantLineage.Variant[] Rows(RacDeclaredVariantLineage.ManifestReceipt manifest)
        =>
        [
            new("root-a",manifest.ManifestSha256,0,Hash('A'),Hash('1'),Declared.AddHours(1),[]),
            new("root-b",manifest.ManifestSha256,0,Hash('B'),Hash('2'),Declared.AddHours(2),[]),
            new("child-a",manifest.ManifestSha256,1,Hash('C'),Hash('3'),Declared.AddHours(3),
                [new("root-a",Hash('A'))]),
            new("child-b",manifest.ManifestSha256,2,Hash('D'),Hash('4'),Declared.AddHours(4),
                [new("child-a",Hash('C')),new("root-b",Hash('B'))])
        ];

    [Fact]
    public void Complete_predeclared_graph_binds_exact_parents_without_scientific_authority()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        var result=RacDeclaredVariantLineage.Inspect(manifest,rows);
        Assert.Equal("DECLARED_LINEAGE_ONLY",result.Status);
        Assert.Empty(result.Reasons);
        Assert.Equal(4,result.Lineage.Count);
        Assert.Equal(4,result.DistinctArtifactCount);
        Assert.NotNull(result.EvidenceSha256);
        Assert.True(RacDeclaredVariantLineage.Verify(manifest,rows,result));
        AssertNoAuthority(result);
    }

    [Fact]
    public void Missing_or_unregistered_variant_cannot_be_replaced_by_a_duplicate()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,[rows[0],rows[1],rows[2],rows[2]]),
            "INCOMPLETE_OR_UNREGISTERED_VARIANTS");
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,[..rows,rows[3] with {VariantId="unregistered"}]),
            "INCOMPLETE_OR_UNREGISTERED_VARIANTS");
    }

    [Fact]
    public void Parent_must_bind_exact_registered_identity_and_artifact_digest()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        rows[2]=rows[2] with {Parents=[new("root-a",Hash('F'))]};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_PARENT_BINDING");
        rows=Rows(manifest);
        rows[2]=rows[2] with {Parents=[new("absent-parent",Hash('A'))]};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_PARENT_BINDING");
        rows=Rows(manifest);
        rows[3]=rows[3] with {Parents=[new("child-a",Hash('C')),new("child-a",Hash('C'))]};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_PARENT_BINDING");
    }

    [Fact]
    public void Future_parent_self_reference_and_cycle_are_not_valid_lineage()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        rows[2]=rows[2] with {ObservedUtc=rows[0].ObservedUtc};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_LINEAGE_ORDER");
        rows=Rows(manifest);
        rows[2]=rows[2] with {Parents=[new("child-a",Hash('C'))]};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_LINEAGE_ORDER");
        rows=Rows(manifest);
        rows[0]=rows[0] with {Generation=3,ObservedUtc=Declared.AddHours(5),
            Parents=[new("child-b",Hash('D'))]};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_LINEAGE_ORDER");
    }

    [Fact]
    public void Identical_declarations_are_idempotent_but_conflicting_variant_id_blocks_all()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        var baseline=RacDeclaredVariantLineage.Inspect(manifest,rows);
        var duplicate=RacDeclaredVariantLineage.Inspect(manifest,[..rows,rows[2]]);
        Assert.Equal(baseline.EvidenceSha256,duplicate.EvidenceSha256);
        Assert.Equal(4,duplicate.Lineage.Count);
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,[..rows,rows[2] with {OriginSha256=Hash('F')}]),
            "CONFLICTING_VARIANT_ID");
    }

    [Fact]
    public void Repeated_artifact_hash_is_not_counted_as_an_independent_variant_artifact()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        rows[3]=rows[3] with {ArtifactSha256=rows[0].ArtifactSha256};
        var result=RacDeclaredVariantLineage.Inspect(manifest,rows);
        Assert.Equal("DECLARED_LINEAGE_ONLY",result.Status);
        Assert.Equal(4,result.Lineage.Count);
        Assert.Equal(3,result.DistinctArtifactCount);
        AssertNoAuthority(result);
    }

    [Fact]
    public void Canonical_order_and_utc_offsets_preserve_digest_but_tampered_receipts_fail()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        var expected=RacDeclaredVariantLineage.Inspect(manifest,rows);
        var offset=TimeSpan.FromHours(-4);
        var reordered=RacDeclaredVariantLineage.Seal(manifest.Manifest with
        {
            DeclaredUtc=manifest.Manifest.DeclaredUtc.ToOffset(offset),
            FreezeUtc=manifest.Manifest.FreezeUtc.ToOffset(offset),
            VariantIds=manifest.Manifest.VariantIds.Reverse().ToArray()
        });
        Assert.Equal(manifest.ManifestSha256,reordered.ManifestSha256);
        var permuted=rows.Reverse().Select(x=>x with {ObservedUtc=x.ObservedUtc.ToOffset(offset),
            Parents=x.Parents.Reverse().ToArray()}).ToArray();
        var actual=RacDeclaredVariantLineage.Inspect(reordered,permuted);
        Assert.Equal(expected.EvidenceSha256,actual.EvidenceSha256);
        Assert.True(RacDeclaredVariantLineage.Verify(manifest,rows,actual));
        Assert.False(RacDeclaredVariantLineage.Verify(manifest,rows,actual with {EvidenceSha256=Hash('F')}));
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest with {ManifestSha256=Hash('F')},rows),
            "INVALID_MANIFEST");
    }

    [Fact]
    public void Bounded_manifest_and_frozen_window_fail_closed_without_opaque_content_leakage()
    {
        var manifest=Manifest();
        var rows=Rows(manifest);
        Assert.Throws<ArgumentException>(()=>RacDeclaredVariantLineage.Seal(manifest.Manifest with
            {VariantIds=["root-a","root-a"]}));
        Assert.Throws<ArgumentException>(()=>RacDeclaredVariantLineage.Seal(manifest.Manifest with
            {FreezeUtc=manifest.Manifest.DeclaredUtc}));
        Assert.Throws<ArgumentException>(()=>RacDeclaredVariantLineage.Seal(manifest.Manifest with
            {VariantIds=Enumerable.Range(0,1001).Select(i=>"v-"+i).ToArray()}));
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,Enumerable.Repeat(rows[0],1001).ToArray()),
            "INVALID_DECLARATION_BOUNDARY");
        rows[3]=rows[3] with {ObservedUtc=manifest.Manifest.FreezeUtc.AddTicks(1)};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_DECLARATION_BOUNDARY");
        rows=Rows(manifest);
        rows[3]=rows[3] with {ManifestSha256=Hash('F')};
        AssertBlocked(RacDeclaredVariantLineage.Inspect(manifest,rows),"INVALID_DECLARATION_BOUNDARY");
    }

    private static void AssertBlocked(RacDeclaredVariantLineage.Assessment result,string reason)
    {
        Assert.Equal("DECLARED_LINEAGE_BLOCKED",result.Status);
        Assert.Contains(reason,result.Reasons);
        Assert.Empty(result.Lineage);
        Assert.Equal(0,result.DistinctArtifactCount);
        Assert.Null(result.EvidenceSha256);
        AssertNoAuthority(result);
    }

    private static void AssertNoAuthority(RacDeclaredVariantLineage.Assessment result)
    {
        Assert.False(result.SourceVerified);
        Assert.False(result.IndependenceVerified);
        Assert.False(result.ScientificValidationEstablished);
        Assert.False(result.PromotionAuthorized);
        Assert.False(result.ExecutionAuthorized);
        Assert.False(result.TradingAuthorized);
    }
}

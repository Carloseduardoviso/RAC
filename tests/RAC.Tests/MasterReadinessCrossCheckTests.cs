using RAC.MasterCli;
using static RAC.MasterCli.MasterReadinessCrossCheck;

namespace RAC.Tests;

public sealed class MasterReadinessCrossCheckTests
{
    private static T Fixture<T>(Func<string,T> action)
    {
        var root=Directory.CreateTempSubdirectory("rac-readiness-crosscheck-");
        try
        {
            void Write(string relative,string text)
            {
                var path=Path.Combine(root.FullName,relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,text);
            }
            Write("docs/RAC-MASTER-INVENTARIO.md","- [x] **43.01** Maturidade ([origem](SOURCE.md))\n- [ ] **43.02** Catalogo ([origem](SOURCE.md))\n");
            Write("docs/SOURCE.md","Documento de planejamento sintetico.");
            foreach(var source in new[]{
                "src/RAC.Application/RacStrategyEvaluator.cs",
                "src/RAC.Application/ResearchStrategyCandidates.cs",
                "src/RAC.Application/PaperStrategyShadowComparison.cs",
                "src/RAC.Application/PaperStrategyWalkForward.cs",
                "src/RAC.Application/ResearchEngineCatalog.cs",
                "src/RAC.Application/GabrielStrategyRanking.cs",
                "src/RAC.Application/ValidationChain/FinancialSourceCatalog.cs",
                "src/RAC.HistoryResearch/ResearchStrategyCatalogCli.cs",
                "src/RAC.Infrastructure/ResearchStrategyCatalogStore.cs",
                "tools/Mapped.cs","tests/MappedTests.cs"})Write(source,"// synthetic fixture");
            Write("docs/RAC-MASTER-MAPEAMENTO-TECNICO.json",
                "{\"schemaVersion\":1,\"politica\":\"consultivo\",\"mapeamentos\":[{\"id\":\"43.01\",\"codigo\":[\"tools/Mapped.cs\"],\"testes\":[\"tests/MappedTests.cs\"],\"limites\":\"Sem homologacao\"}]}");
            return action(root.FullName);
        }
        finally{root.Delete(true);}
    }

    private static Reports Bundle()=>Fixture(ReadReports);

    [Fact]
    public void Actual_producers_agree_on_fixture_without_granting_readiness_or_writing_reports()
    {
        Fixture(root=>{
            var before=Directory.GetFiles(root,"*",SearchOption.AllDirectories)
                .ToDictionary(x=>x,File.ReadAllText,StringComparer.Ordinal);
            var result=Assess(ReadReports(root));
            Assert.True(result.DocumentaryConsistent);
            Assert.Equal("DOCUMENTARY_CONSISTENT_REVIEW_PENDING",result.Status);
            Assert.Empty(result.Issues);
            Assert.Equal(2,result.RequirementCount);
            Assert.Equal(1,result.MarkedChecklistCount);
            Assert.Equal(1,result.MappedCodeAndTestsCount);
            Assert.NotNull(result.EvidenceSha256);
            Assert.False(result.AcceptanceVerified);
            Assert.False(result.ReadinessEstablished);
            Assert.Equal(0,result.HighestHomologatedLevel);
            Assert.False(result.ActivationAuthorized);
            Assert.False(result.TradingAuthorized);
            var after=Directory.GetFiles(root,"*",SearchOption.AllDirectories);
            Assert.Equal(before.Count,after.Length);
            Assert.All(after,path=>Assert.Equal(before[path],File.ReadAllText(path)));
            return true;
        });
    }

    [Fact]
    public void Same_total_with_different_ids_or_duplicates_fails_closed()
    {
        var r=Bundle();var p=r.Progress;
        Assert.False(Assess(r with{Progress=p with{requisitos=[p.requisitos[0],p.requisitos[1] with{id="43.99"}]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Backlog=r.Backlog with{requisitos=[r.Backlog.requisitos[0],r.Backlog.requisitos[0]]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Priority=r.Priority with{revisoes=[r.Priority.revisoes[0],r.Priority.revisoes[1] with{id="43.99"}]}}).DocumentaryConsistent);
    }

    [Fact]
    public void Checklist_swap_or_mapping_swap_with_equal_counts_is_detected_by_id()
    {
        var r=Bundle();var p=r.Progress;var a=p.requisitos[0];var b=p.requisitos[1];
        var result=Assess(r with{Progress=p with{requisitos=[a with{checklist=b.checklist},b with{checklist=a.checklist}]}});
        Assert.False(result.DocumentaryConsistent);
        Assert.Null(result.EvidenceSha256);
        result=Assess(r with{Progress=p with{requisitos=[a with{codigoMapeado=b.codigoMapeado,testesMapeados=b.testesMapeados},
            b with{codigoMapeado=a.codigoMapeado,testesMapeados=a.testesMapeados}]}});
        Assert.False(result.DocumentaryConsistent);
        Assert.False(result.AcceptanceVerified);
    }

    [Fact]
    public void Evidence_and_priority_must_match_source_rows()
    {
        var r=Bundle();var a=r.Progress.requisitos[0];var b=r.Progress.requisitos[1];
        Assert.False(Assess(r with{Progress=r.Progress with{requisitos=[a with{evidenciasDocumentais=["docs/fake.md"]},b]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Priority=r.Priority with{revisoes=[r.Priority.revisoes[0] with{prioridadeAtual="P0_APROVADA"},r.Priority.revisoes[1]]}}).DocumentaryConsistent);
    }

    [Fact]
    public void Summary_and_scorecard_numbers_are_recalculated_not_presumed()
    {
        var r=Bundle();
        Assert.False(Assess(r with{Audit=r.Audit with{resumo=r.Audit.resumo with{checklistMarcado=2}}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Backlog=r.Backlog with{comMapeamentoTecnico=2}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Progress=r.Progress with{codigoETestesMapeados=2}}).DocumentaryConsistent);
        var metrics=r.Scorecard.indicadores.ToArray();var i=Array.FindIndex(metrics,x=>x.indicador=="Itens marcados no checklist");
        Assert.True(i>=0);metrics[i]=metrics[i] with{numerador=0};
        Assert.False(Assess(r with{Scorecard=r.Scorecard with{indicadores=metrics}}).DocumentaryConsistent);
    }

    [Fact]
    public void False_maturity_homologation_benefit_and_catalog_permissions_block()
    {
        var r=Bundle();var p=r.Progress;
        Assert.False(Assess(r with{Progress=p with{requisitos=[p.requisitos[0] with{homologado=true},p.requisitos[1]]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Maturity=r.Maturity with{nivelHomologado=1}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Maturity=r.Maturity with{niveis=[r.Maturity.niveis[0] with{homologado=true},..r.Maturity.niveis.Skip(1)]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Priority=r.Priority with{revisoes=[r.Priority.revisoes[0] with{beneficioRealizado="COMPROVADO"},r.Priority.revisoes[1]]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Catalog=r.Catalog with{itens=[r.Catalog.itens[0] with{tradingAutorizado=true},..r.Catalog.itens.Skip(1)]}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Scorecard=r.Scorecard with{autorizaOperacoesFinanceiras=true}}).DocumentaryConsistent);
    }

    [Fact]
    public void Invalid_schema_or_missing_level_and_metric_fail_closed()
    {
        var r=Bundle();
        Assert.False(Assess(r with{Progress=r.Progress with{schemaVersion=2}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Maturity=r.Maturity with{niveis=r.Maturity.niveis.Skip(1).ToArray()}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Scorecard=r.Scorecard with{indicadores=r.Scorecard.indicadores.Skip(1).ToArray()}}).DocumentaryConsistent);
        Assert.False(Assess(r with{Catalog=r.Catalog with{total=r.Catalog.total+1}}).DocumentaryConsistent);
    }

    [Fact]
    public void Canonical_evidence_hash_ignores_report_row_order_but_binds_declared_metadata()
    {
        var r=Bundle();var a=Assess(r);
        var b=Assess(r with{
            Audit=r.Audit with{requisitos=r.Audit.requisitos.Reverse().ToArray()},
            Backlog=r.Backlog with{requisitos=r.Backlog.requisitos.Reverse().ToArray()},
            Progress=r.Progress with{requisitos=r.Progress.requisitos.Reverse().ToArray()},
            Priority=r.Priority with{revisoes=r.Priority.revisoes.Reverse().ToArray()},
            Maturity=r.Maturity with{niveis=r.Maturity.niveis.Reverse().ToArray()},
            Catalog=r.Catalog with{itens=r.Catalog.itens.Reverse().ToArray()},
            Scorecard=r.Scorecard with{indicadores=r.Scorecard.indicadores.Reverse().ToArray()}});
        Assert.True(a.DocumentaryConsistent);Assert.True(b.DocumentaryConsistent);
        Assert.Equal(a.EvidenceSha256,b.EvidenceSha256);
        var c=Assess(r with{Audit=r.Audit with{politica=r.Audit.politica+" nota declarada"}});
        Assert.True(c.DocumentaryConsistent);
        Assert.NotEqual(a.EvidenceSha256,c.EvidenceSha256);
    }
}
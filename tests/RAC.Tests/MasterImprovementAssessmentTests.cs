using System.Text.Json;
using RAC.MasterCli;

namespace RAC.Tests;

public sealed class MasterImprovementAssessmentTests
{
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "rac-assess-" + Guid.NewGuid().ToString("N"));
        public string Registry => Path.Combine(Root, "registry.json");
        public string Evidence => Path.Combine(Root, "evidence.json");
        public string Output => Path.Combine(Root, "report.json");

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Registry, JsonSerializer.Serialize(new [] {
                new Improvement { Id="MEL-000001", Title="Melhoria proposta", Description="Descricao suficiente", Status="PROPOSTA" }
            }, ImprovementRegistry.JsonOptions));
            SetEvidence([]);
        }

        public void SetEvidence(ImprovementAssessment.ProposalEvidence[] items) =>
            File.WriteAllText(Evidence, JsonSerializer.Serialize(new ImprovementAssessment.EvidenceFile(1,items)));

        public void Dispose() => Directory.Delete(Root, true);
    }

    private static ImprovementAssessment.DeclaredOpinion Opinion(string criterion, string opinion="FAVORAVEL") =>
        new(criterion, opinion, "Fundamento declarado para revisao", "Documento de exemplo, secao 1");

    private static string[] Criteria =>
        ["BENEFICIO","CUSTO_TOTAL","RISCO","VIABILIDADE","LICENCIAMENTO","SEGURANCA","CAPACIDADE","NAO_IMPLEMENTAR"];

    [Fact]
    public void Missing_evidence_is_not_a_zero_score_or_approved_decision()
    {
        using var f = new Fixture();
        var registry = File.ReadAllBytes(f.Registry);
        var evidence = File.ReadAllBytes(f.Evidence);
        ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output);
        ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output,check:true);
        var report=ImprovementAssessment.Analyze(f.Registry,f.Evidence);
        var item=Assert.Single(report.avaliacoes);
        Assert.Equal("INFORMACOES_PENDENTES",item.estadoAvaliacao);
        Assert.Equal(8,item.pendencias.Length);
        Assert.All(item.criterios,c=>{Assert.Equal("NAO_INFORMADO",c.parecerDeclarado);Assert.False(c.evidenciaVerificada);});
        Assert.True(item.revisaoHumanaObrigatoria);
        Assert.False(item.aprovado);
        Assert.Equal("PROPOSTA",item.statusProposta);
        Assert.Equal(1,report.comPendencias);
        Assert.Equal(registry,File.ReadAllBytes(f.Registry));
        Assert.Equal(evidence,File.ReadAllBytes(f.Evidence));
    }

    [Theory]
    [InlineData("FAVORAVEL","PRONTA_PARA_REVISAO_HUMANA",0,0)]
    [InlineData("DESFAVORAVEL","RESTRICOES_DECLARADAS",0,1)]
    [InlineData("INCONCLUSIVO","INFORMACOES_PENDENTES",1,0)]
    public void Complete_or_inconclusive_declared_opinions_never_approve(
        string securityOpinion,string state,int pending,int restrictions)
    {
        using var f=new Fixture();
        f.SetEvidence([new("MEL-000001",Criteria.Select(c=>Opinion(c,c=="SEGURANCA"?securityOpinion:"FAVORAVEL")).ToArray())]);
        var report=ImprovementAssessment.Analyze(f.Registry,f.Evidence);
        var item=Assert.Single(report.avaliacoes);
        Assert.Equal(state,item.estadoAvaliacao);
        Assert.Equal(pending,report.comPendencias);
        Assert.Equal(restrictions,report.comRestricoes);
        Assert.All(item.criterios,c=>Assert.False(c.evidenciaVerificada));
        Assert.Contains(item.criterios,c=>c.criterio=="NAO_IMPLEMENTAR");
        Assert.True(item.revisaoHumanaObrigatoria);
        Assert.False(item.aprovado);
    }

    [Fact]
    public void Rejects_invalid_evidence_and_preserves_previous_report()
    {
        using var f=new Fixture();
        ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output);
        var original=File.ReadAllBytes(f.Output);
        foreach(var entries in new ImprovementAssessment.ProposalEvidence[][] {
            [new("MEL-999999",[Opinion("RISCO")])],
            [new("MEL-000001",[Opinion("RISCO"),Opinion("RISCO")])],
            [new("MEL-000001",[Opinion("INEXISTENTE")])],
            [new("MEL-000001",[Opinion("RISCO","APROVADO")])],
            [new("MEL-000001",[new("RISCO","FAVORAVEL","fundamento","")])],
            [new("MEL-000001",[]),new("MEL-000001",[])]
        })
        {
            f.SetEvidence(entries);
            Assert.Throws<InvalidDataException>(()=>ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output));
            Assert.Equal(original,File.ReadAllBytes(f.Output));
        }
    }

    [Fact]
    public void Stale_report_and_source_overwrite_are_rejected()
    {
        using var f=new Fixture();
        ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output);
        f.SetEvidence([new("MEL-000001",[Opinion("RISCO","DESFAVORAVEL")])]);
        Assert.Throws<InvalidOperationException>(()=>ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Output,check:true));
        Assert.Throws<ArgumentException>(()=>ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Registry));
        Assert.Throws<ArgumentException>(()=>ImprovementAssessment.Generate(f.Registry,f.Evidence,f.Evidence));
        File.Delete(f.Evidence);
        Assert.Throws<FileNotFoundException>(()=>ImprovementAssessment.Analyze(f.Registry,f.Evidence));
    }
}

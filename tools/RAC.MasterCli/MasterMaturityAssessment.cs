using System.Text;
using System.Text.Json;

namespace RAC.MasterCli;

// 43.01: verificador de maturidade documental; nunca promove niveis, usuarios ou permissoes.
public static class MasterMaturityAssessment
{
    public sealed record MaturityLevel(int nivel,string nome,string[] criteriosObrigatorios);
    public sealed record LevelEvaluation(int nivel,string nome,string status,
        string[] criteriosPendentes,bool homologado);
    public sealed record MaturityReport(int schemaVersion,string modo,string politica,
        int nivelHomologado,int totalRequisitos,int requisitosComAceiteComprovado,
        int requisitosSemRevisaoConcluida,int evidenciasPendenteVerificacao,
        LevelEvaluation[] niveis);

    public static readonly MaturityLevel[] Levels=[
        new(1,"Robo",["COMPORTAMENTO_VALIDADO","TESTES_REPRODUZIVEIS","RISCO_PAPER_VALIDADO"]),
        new(2,"Plataforma inteligente",["NIVEL_1_HOMOLOGADO","SERVICOS_MONITORADOS","SEGREGACAO_DE_ACESSO"]),
        new(3,"Organizacao digital",["NIVEL_2_HOMOLOGADO","RESPONSAVEIS_DESIGNADOS","AUDITORIA_DE_GOVERNANCA"]),
        new(4,"Adaptativa",["NIVEL_3_HOMOLOGADO","REVISAO_DE_MUDANCAS","EXPERIMENTOS_ISOLADOS"]),
        new(5,"Cientifica",["NIVEL_4_HOMOLOGADO","REPRODUTIBILIDADE","VALIDACAO_INDEPENDENTE"]),
        new(6,"Gestora patrimonial",["NIVEL_5_HOMOLOGADO","CONTROLE_PATRIMONIAL","SEGREGACAO_FINANCEIRA"]),
        new(7,"Empresa digital",["NIVEL_6_HOMOLOGADO","CONTINUIDADE_AUDITADA","GOVERNANCA_VERIFICADA"]),
        new(8,"Ecossistema integrado",["NIVEL_7_HOMOLOGADO","INTEGRACOES_HOMOLOGADAS","REVISAO_EXTERNA"])
    ];

    public static MaturityReport Analyze(string repoRoot)
    {
        var audit=MasterAudit.Analyze(repoRoot);
        var backlog=MasterGapBacklog.Analyze(repoRoot);
        if(audit.resumo.total!=backlog.total)
            throw new InvalidDataException("Inventario e backlog divergentes.");
        var unapproved=backlog.requisitos.Count(x=>x.revisaoHumanaObrigatoria||!x.aprovado);
        int verified=audit.resumo.comprovadosHomologados;
        if(verified!=0 && verified>backlog.total)
            throw new InvalidDataException("Quantidade de requisitos homologados invalida.");
        var evaluations=Levels.Select(level=>new LevelEvaluation(level.nivel,level.nome,
            "SEM_HOMOLOGACAO_VERIFICADA",level.criteriosObrigatorios,false)).ToArray();
        return new MaturityReport(1,"SOMENTE_LEITURA",
            "O nivel 0 significa nenhuma maturidade homologada por este avaliador; nao significa que o RAC nao funciona. Niveis requerem evidencias independentes e aceite humano; nenhuma promocao automatica.",
            0,audit.resumo.total,verified,unapproved,
            audit.resumo.revisaoPendente,evaluations);
    }

    public static string Serialize(MaturityReport report)=>
        JsonSerializer.Serialize(report,new JsonSerializerOptions{
            WriteIndented=true,NewLine="\n",
            Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})+"\n";

    public static void Generate(string root,string path,bool check=false)
    {
        string expected=Serialize(Analyze(root));
        if(check)
        {
            if(!File.Exists(path)||File.ReadAllText(path,Encoding.UTF8)!=expected)
                throw new InvalidOperationException("Modelo de maturidade 43.01 ausente ou desatualizado.");
        }
        else ImprovementRegistry.WriteAtomically(path,expected);
    }
}

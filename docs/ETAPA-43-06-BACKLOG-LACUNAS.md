# RAC — Etapa 43.06: backlog técnico de lacunas (entrega parcial)

Data: 2026-12-10. Implementação local C# .NET 10: tools/RAC.MasterCli/MasterGapBacklog.cs.

A ferramenta cruza o inventário integrado com a auditoria 43.04 e o mapeamento técnico confirmado por caminhos. Exporta docs/RAC-MASTER-LACUNAS.json com 534 IDs, código, testes, evidências existentes e lacunas explícitas. Para cada requisito mantém responsável NAO_ATRIBUIDO, estimativa NAO_ESTIMADA, revisão humana obrigatória e aprovado=false. A prioridade é apenas sugestão de fila; não vincula autorização de execução nem altera status dos requisitos.

Atualização incremental: 6 IDs têm mapeamento explícito de código e testes; 528 ainda carecem desse vínculo técnico. O novo parser de dependências registra sugestões de convergência do Plano Diretor para 120 requisitos. Essas referências são por **etapa**, não por requisito específico; todas permanecem `confirmada=false`, exigindo verificação da dependência por ID. Cada requisito também recebe um critério de verificação em ambiente isolado, ainda genérico, que deve ser detalhado e aprovado individualmente. A existência de arquivos não prova funcionalidade ou teste aprovado. Todos os 534 exigem verificação humana e nenhuma duplicidade é confirmada automaticamente.

Comandos:
- dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- lacunas
- dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- lacunas --check
- dotnet test tests/RAC.Tests/RAC.Tests.csproj --filter FullyQualifiedName~MasterGapBacklogTests

Teste xUnit verifica necessidade de revisão, ausência de aprovações e estimativas artificiais, lacunas de mapeamento e falha em relatório desatualizado. O pipeline de CI inclui lacunas --check.

Pendências para concluir 43.06: revisão das duplicidades e dependências reais, estimativas e responsáveis validados, critérios de aceite específicos, testes de integração e homologação em ambiente isolado. Não habilita REAL/TESTNET, pagamentos, transferências ou implantações.

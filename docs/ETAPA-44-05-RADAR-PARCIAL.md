# Etapa 44.05 — Radar tecnológico consultivo (parcial)

Data: 2026-12-17. O radar identifica observações documentadas para avaliação e triagem posterior; não pesquisa fontes externas automaticamente nem autoriza instalação ou operação financeira.

## Entrega local
- `tools/RAC.MasterCli/ImprovementTechnologyRadar.cs` lê `RAC-MELHORIAS-RADAR-OBSERVACOES.json` (schema 1), cruza requisitos do inventário e IDs do catálogo 43.02 calculado a partir dos arquivos conhecidos, e gera `RAC-MELHORIAS-RADAR.json`.
- Categorias: TECNOLOGIA, MODELO_LOCAL, MERCADO, REGULATORIO. Cada observação possui ID RAD único, requisito existente, nome, achado, proposta, tipo de fonte e referência; referências HTTPS são apenas validadas sintaticamente e documentos internos por caminho e existência. Nenhuma fonte externa é acessada, autenticada ou verificada automaticamente.
- A data de referência é parâmetro explícito do arquivo para reprodução do relatório. A data observada não pode ser posterior à referência; revisão anterior à observação é inválida; revisão vencida conforme referência gera restrição. Atualizar a referência com dados reais em cada ciclo de revisão, sem presumir atualidade pelo relógio.
- Para tecnologias e modelos, registrar versão, licença, custo inicial declarado, custo externo mensal declarado e execução local. Valor desconhecido permanece nulo; custo externo positivo ou execução não local gera restrição. O critério de aceite, validade e fonte primária atual devem ser revistos. Para mercado e regulatório não se exige licença de modelo nem custo de software; a referência e análise de impacto permanecem obrigatórias.
- Mesmo candidato declarado gratuito, local e completo só fica pronto para revisão humana; fonteVerificada, aprovado e instalacaoAutorizada são false. Priorizar alternativas gratuitas verificadas sem presumir custo total de infraestrutura zero. Propostas são sugestões textuais; não geram novos IDs MEL, cronograma aprovado, instalação ou execução automaticamente.
- Arquivo inicial: Ollama (13.01, documento ETAPA-13-IA-GRATUITA-INDEPENDENTE.md) e Graphify (15.02, documento ETAPA-15-RAC-BRAIN.md), observados no plano em 2026-12-17. Sem atribuição de versão, custo, licença ou disponibilidade externa. São referências internas já previstas, não novidades verificadas.
- Testes focados `FullyQualifiedName~Master`: 31 aprovados, 0 falhas, 0 ignorados, exit 0, computador 080001325ADPLAN. Seis novos testes abrangem dados desconhecidos, parecer consultivo, restrições, categorias de mercado/regulação, rejeição de observações inválidas, validade e proteção de fontes.
- CI local configurado para `radar --check`. CI remoto e regressão integral ainda não executados.

## Uso
```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- radar
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- radar --check
```
Ao atualizar as observações, informar somente fatos com origem e datas identificáveis. O radar não substitui verificação da fonte primária, análise de licenças e obrigações regulatórias, avaliação 44.03, priorização 44.04, revisão humana nem homologação isolada. A coleta e atualização periódica automática de fontes autorizadas e a integração auditável com o cadastro de propostas continuam pendentes.

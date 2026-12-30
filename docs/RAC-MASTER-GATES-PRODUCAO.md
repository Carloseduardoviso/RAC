# RAC - Trilha separada de implantacao e homologacao em producao

Diretriz do Coordenador Carlos, 28/12/2026: desenvolver e testar todas as 44 etapas em ambiente isolado/PAPER antes da producao; quando somente uma atividade de implantacao/validacao real estiver pendente, o escopo tecnico pode ser encerrado com evidencias. A lista abaixo nao constitui autorizacao de ativacao, ordem financeira, mudanca de permissao, risco, credencial ou deploy. Nao alterar flags REAL/Testnet. Corrigir regressao ou erro encontrado no futuro, sem dispensar gates imprescindiveis antes de liberar operacao.

| Etapa | Gate futuro de implantacao/aceite real | Estado |
|---|---|---|
| 01 | Revalidar release e ambiente de destino, instrucoes e aceite independente. | Pendente de fase de implantacao |
| 02 | Validar rotacao administrativa Grafana (R02-S08), custodia/rotacao dos segredos reais, CA/TLS/identidades, backup externo e exercicio de recuperacao, login supervisionado, entrega de alertas e aceite independente. | Pendente; antes de expor a producao |
| 03 | Validar carga, disponibilidade distribuida e monitoramento no destino. | Pendente |
| 04 | Aceite prospectivo PAPER do ambiente implantado, reconciliacao e observacao operacional. | Pendente |
| 05 | Homologar adaptador e ambiente de teste autorizado, sem ordem real; release/aceite externo. | Pendente |
| 06 | Identidade, sessao, disponibilidade e aceite operacional dos especialistas. | Pendente |
| 07 | Confirmar fontes e validacao prospectiva, cobertura real, criterios predefinidos e aceite independente. | Pendente |
| 09 | Backup/restauracao verificados do destino, estado PAPER, janela controlada, evidencias recentes, tres ciclos e conciliacao; retorno e monitoramento. | Pendente |
| 08, 10-44 | Os gates de producao especificos dos documentos de origem continuam preservados; migrar para esta trilha na medida em que os respectivos criterios tecnicos forem implementados/testados. | Desenvolvimento e integracao tecnica ainda em andamento |

## R02-S08 - decisao formal 28/12/2026 13h53
O Coordenador aceitou tratar a validacao administrativa do Grafana na implantacao, antes de liberar producao. Nao se declara que o ciclo de rotacao foi executado ou aprovado; permanece nao testado. A atual revisao nao acessou a instancia ativa nem alterou credenciais. O checklist substituto 02 passa a ter sete criterios tecnicos aplicaveis com evidencia e um gate operacional separado, preservando o registro anterior de 7/8 criterios totais.

## Ordem de prontidao
Concluir a trilha tecnica; revisar artefato/release, riscos, identidade, backup/rollback, segregacao e integracoes; validar os gates aplicaveis e obter aceite especifico. Ativar somente conforme decisao do responsavel e limites aprovados. Monitoramento e correcao continuam na etapa 44. Nenhuma conclusao tecnica significa autorizacao financeira nem garante ausencia de defeitos.

## Registro de preparacao tecnica - 29/12

[Ensaio isolado de cinco relatorios existentes](ETAPAS-11-12-14-20-21-RECUPERACAO-RELATORIOS-20261229.md) (41/41 testes).

| ID | Preparacao comprovada | Aceite futuro ainda nao demonstrado |
|---|---|---|
| 11.18 | Recuperacao de relatorio de exposicao ficticia | Homologacao por classe e conta; monitoramento e retorno operacional; aceite humano e financeiro separado |
| 12.20 | Recuperacao de relatorio de correlacao historica | Criterios tecnicos predefinidos por estrategia/conta, revisao independente, monitoramento, reversao operacional |
| 14.25 | Recuperacao de relatorio cambial | Homologacao por modulo, mercado e conta; monitoramento e reversao operacional |
| 20.30 | Recuperacao de relatorio de arquivo | Integracao, criterios de aceite e reversao operacional por modulo |
| 21.30 | Recuperacao de relatorio de avisos | Aceite integrado independente, monitoramento e reversao operacional |

O ensaio nao inicia operacao, nao da autorizacao de ativacao e nao substitui testes de integracao ou criterios ainda tecnicos.

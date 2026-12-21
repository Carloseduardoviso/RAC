# Auditoria conservadora dos 532 requisitos pendentes

Data: 2026-12-21. Fonte: RAC-MASTER-PROGRESSO.json, RAC-MASTER-LACUNAS.json, inventario e codigo da branch main.

## Politica
- Todos os IDs permanecem sujeitos a verificacao funcional e aceite independente; caminho tecnico nao equivale a teste aprovado.
- Documento de triagem, sem aprovacao, homologacao, alteracao de checklist ou autorizacao financeira.
- Requisitos 44.01 e 44.08 estao marcados no checklist, mas permanecem sem homologacao confirmada.

## Estatisticas
- Requisitos no universo documental: 534.
- Checklists pendentes: 532.
- Checklists marcados: 2.
- Homologados pelo auditor conservador: 0.
- Requisitos sem responsavel formal: 534.
- Requisitos sem estimativa formal: 534.
- Requisitos com candidatos de duplicidade textual: 22.
- Requisitos com arquivos de codigo/testes identicos a outros IDs: 185.

## Distribuicao por etapa
| Etapa | Pendentes | Escopo de revisao |
|---|---:|---|
| 08 | 11 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 10 | 5 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 11 | 48 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 12 | 20 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 13 | 25 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 14 | 25 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 15 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 16 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 17 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 18 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 19 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 20 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 21 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 22 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 23 | 30 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 24 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 25 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 26 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 27 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 28 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 29 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 30 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 31 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 32 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 33 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 34 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 35 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 36 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 37 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 38 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 39 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 40 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 41 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 42 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 43 | 6 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |
| 44 | 8 | Inspecao de comportamento, dependencia, teste dirigido e aceite independente |

## Lote prioritario 08.16.13-23
- 08.16.13: PARCIAL; validacao deterministica de grafo, 2.000 cargos adicionais, ciclos, orfaos, identidade e veto independente; persistencia de mudancas de hierarquia e aceite operacional pendentes.
- 08.16.14: PARCIAL; politica e leitura de demanda organizacional existentes; validacao de fontes, oportunidades e integracao operacional pendentes.
- 08.16.15: PARCIAL; preflight de contratacao e pareceres; origem autenticada, aprovacoes e executor homologado pendentes.
- 08.16.16: PARCIAL; politica consultiva de lideranca; transicoes persistentes e revisao independente pendentes.
- 08.16.17: PARCIAL; politica de departamentos; sincronizacao e persistencia operacional pendentes.
- 08.16.18: PARCIAL; preflight de delegacao por escopo e menor privilegio; autenticacao, aprovacao e concessao limitada pendentes.
- 08.16.19: PARCIAL; indicadores consultivos de desempenho; evidencia autenticada e medidas de retorno ajustado ao risco pendentes.
- 08.16.20: PARCIAL; RacOrganizationTransferPolicy.Propose valida grafo sugerido sem persistir transferencias, alterar permissoes ou sincronizar interfaces; integracao e homologacao pendentes.
- 08.16.21: PARCIAL; controles de orcamento computacional e capacidade mapeados; homologacao integrada e autorizacao do proprietario pendentes.
- 08.16.22: PARCIAL; RacOrganizationSuccessionPolicy.Evaluate valida sucessor distinto, drenagem e evidencias declaradas de memoria/homologacao; retorna apenas elegibilidade consultiva, sem transferencia persistida, reinicio ou ativacao.
- 08.16.23: PENDENTE DE HOMOLOGACAO; ciclo integral em SQL/PAPER, concorrencia, recuperacao e aceite independente nao comprovados.

## Testes executados nesta sessao
- Comando: dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore --filter FullyQualifiedName~RacOrganizationHierarchyValidationTests|FullyQualifiedName~RacOrganizationDemandConservativeTests|FullyQualifiedName~RacAgentDelegationPreflightTests|FullyQualifiedName~MasterSharedMappingReviewTests --verbosity quiet
- Resultado: 29 aprovados, 0 falhas, 0 ignorados; execucao direcionada .NET 10; nao representa homologacao dos 11 requisitos.

## Testes adicionais da auditoria - 2026-12-21
- Regressao dirigida: RacOrganizationTransferPolicyTests, RacOrganizationSuccessionPolicyTests, RacDepartmentPolicyTests, RacLeadershipPerformanceTests e RacLeadershipPolicyTests.
- Resultado: 24 aprovados, 0 falhas, 0 ignorados (net10.0, --no-restore). Testes isolados de politicas consultivas; nao comprovam implantacao, persistencia de transicoes nem aceite de negocio.
- Evidencia inspecionada: src/RAC.Application/RacOrganizationTransferPolicy.cs e src/RAC.Application/RacOrganizationSuccessionPolicy.cs; ambas negam efetivacao automatica.
- 08.16.20 e 08.16.22 reclassificados de A VERIFICAR para PARCIAL em triagem; checklists, dependencias e homologacao inalterados.

## Auditoria SQL isolada complementar - 2026-12-21
- Escopo: RacOrganizationGuardedProvisioningSqlTests, RacOrganizationProvisioningSqlTests, RacOrganizationCapacityReaderSqlTests, RacOrganizationHumanApprovalStoreSqlTests e RacOrganizationDemandReaderSqlTests.
- Execucao: dotnet test tests/RAC.Tests/RAC.Tests.csproj --no-restore com filtro dessas cinco classes, .NET 10.
- Resultado observado nesta sessao: 5 testes aprovados, zero falhas, zero ignorados; 14 s de testes.
- Evidencia adicional para 08.16.14, 08.16.15, 08.16.21 e 08.16.23: exercicios isolados de leitura de demanda/capacidade, registro de propostas, guarda transacional e declaracoes humanas persistidas.
- Limite: o ensaio dirigido nao comprova ciclo SQL/PAPER fim a fim, autenticidade independente de todos os pareceres, homologacao operacional, implantacao ou autorizacao financeira.
- Permanecem PARCIAIS 08.16.14, 08.16.15 e 08.16.21; 08.16.23 permanece PENDENTE DE HOMOLOGACAO. Nenhum checklist foi marcado.

## Auditoria da origem de aprovacao humana - 2026-12-21
- Escopo: 08.16.15, aprovacao declarada do proprietario, de pesquisa e de risco, vinculada a proposta de contratacao virtual.
- Codigo inspecionado: src/RAC.Application/RacOrganizationHumanApprovalPreflight.cs e src/RAC.Infrastructure/RacOrganizationHumanApprovalStore.cs.
- O preflight exige proposta correspondente e identificadores de evidencia distintos; retorna UNVERIFIED_DECLARATIONS_REVIEW_REQUIRED e RegistrationAuthorized=false, TradingAuthorized=false.
- O armazenamento exige usuario RAC autenticado e ativo, papel permitido, proposta canonica e resumo SHA-256; gravacao serializavel em SQL, rejeita segundo registro do mesmo ator e referencia de evidencia repetida.
- Recibos do armazenamento permanecem DECLARED_UNVERIFIED, RegistrationAuthorized=false e TradingAuthorized=false; verificacao independente da origem de cada declaracao e liberacao operacional nao identificadas nesses componentes.
- Busca dirigida em src/RAC.Api e src/RAC.Infrastructure encontrou a classe de armazenamento e o caminho separado RegisterWithinPersistedPolicyAsync; nao comprovou encadeamento destes pareceres ao ato de provisionar.
- Regressao executada: RacOrganizationHumanApprovalPreflightTests, RacOrganizationHumanApprovalStoreSqlTests, RacOrganizationHiringReviewTests e RacOrganizationHiringEvidenceTests; .NET 10, --no-restore.
- Resultado: 12 testes aprovados, zero falhas, zero ignorados; evidencia de preflight, persistencia das declaracoes e rejeicoes, nao de homologacao de ponta a ponta.
- Estado do requisito 08.16.15: PARCIAL. Proxima verificacao: integracao autenticada entre declaracoes verificadas, decisao independente e provisionamento, em SQL/PAPER isolado, sem ativar negociacao. Nenhum checklist alterado.

## Auditoria cruzada de aprovacao e provisionamento - 2026-12-21
- Requisito: 08.16.15, ainda PARCIAL. Verificacao exclusivamente no codigo da branch main, sem mutacao de contas ou liberacao financeira.
- RacOrganizationHumanApprovalStore.RecordAsync persiste declaracoes com usuario RAC autenticado, papel conferido, hash canonico da proposta, transacao serializavel e status DECLARED_UNVERIFIED; retorna RegistrationAuthorized=false e TradingAuthorized=false.
- RacOrganizationHumanApprovalPreflight.Evaluate limita-se a ReadyForIndependentVerification e retorna RegistrationAuthorized=false e TradingAuthorized=false.
- RacOrganizationProvisioningStore.RegisterWithinPersistedPolicyAsync verifica budget, politica temporal, demanda, supervisor, capacidade e limites SQL, mas nao aceita principal autenticado, recibos de declaracoes nem consulta OrganizationHumanApprovals neste metodo.
- Busca dirigida em src/RAC.Api, src/RAC.Application e src/RAC.Infrastructure nao identificou chamada efetiva ao preflight/armazenamento humano conectada ao provisionamento protegido; isto evidencia falta de ligacao no caminho inspecionado, nao prova inexistencia de integracoes externas.
- Risco funcional: caminho isolado de registro de proposta e trilha de declaracoes independentes nao constituem aprovacao humana efetivada, mesmo se ambos os testes unitarios forem aprovados.
- Regressao isolada: RacOrganizationGuardedProvisioningSqlTests, RacOrganizationHumanApprovalStoreSqlTests e RacOrganizationHumanApprovalPreflightTests; .NET 10 --no-restore. Resultado: 5 testes aprovados, 0 falhas, 0 ignorados.
- Pendencia de aceite: autenticar e verificar origem de evidencias por papeis independentes, revalidar vinculacao de proposta e decidir bloqueio em transacao antes de qualquer provisionamento autorizado. A implantacao desse fluxo nao foi efetuada nesta auditoria.
- Nenhum checklist, autorizacao de negociacao real, configuracao de seguranca ou banco operacional alterado.

## Proxima sequencia
1. Auditar 08.16.13 a 08.16.23 por criterio de aceite e evidencias especificas, sem aprovar por inferencia.
2. Conferir integracoes, persistencia, autorizacao e dependencias pendentes.
3. Expandir revisao para demais IDs P0 e P1, mantendo gates de risco.
4. Atualizar progresso e checklists apenas com comprovacao individual e aceite apropriado.

## Lista integral de pendencias por etapa
### Etapa 8
- 08.16.13 | Lote 08.16: vide classificacao acima | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 08.16.14 | Lote 08.16: vide classificacao acima | codigo=2, testes=4, revisao humana obrigatoria; nao homologado.
- 08.16.15 | Lote 08.16: vide classificacao acima | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 08.16.16 | Lote 08.16: vide classificacao acima | codigo=1, testes=2, revisao humana obrigatoria; nao homologado.
- 08.16.17 | Lote 08.16: vide classificacao acima | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 08.16.18 | Lote 08.16: vide classificacao acima | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 08.16.19 | Lote 08.16: vide classificacao acima | codigo=2, testes=1, revisao humana obrigatoria; nao homologado.
- 08.16.20 | Lote 08.16: vide classificacao acima | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 08.16.21 | Lote 08.16: vide classificacao acima | codigo=6, testes=4, revisao humana obrigatoria; nao homologado.
- 08.16.22 | Lote 08.16: vide classificacao acima | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 08.16.23 | Lote 08.16: vide classificacao acima | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 10
- 10.21 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 10.22 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 10.23 | Revisao funcional individual pendente | codigo=5, testes=6, revisao humana obrigatoria; nao homologado.
- 10.24 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 10.25 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.

### Etapa 11
- 11.01 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 11.02 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 11.03 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.04 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 11.05 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 11.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.07 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 11.08 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 11.09 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 11.10 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.11 | Revisao funcional individual pendente | codigo=2, testes=1, revisao humana obrigatoria; nao homologado.
- 11.12 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 11.13 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 11.14 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 11.15 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 11.16 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.18 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.19 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 11.20 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 11.21 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.22 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 11.23 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 11.24 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.25 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.26 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 11.27 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.28 | Revisao funcional individual pendente | codigo=11, testes=9, revisao humana obrigatoria; nao homologado.
- 11.29 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 11.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.31 | Revisao funcional individual pendente | codigo=3, testes=2, revisao humana obrigatoria; nao homologado.
- 11.32 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.33 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 11.34 | Revisao funcional individual pendente | codigo=7, testes=8, revisao humana obrigatoria; nao homologado.
- 11.35 | Revisao funcional individual pendente | codigo=10, testes=8, revisao humana obrigatoria; nao homologado.
- 11.36 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 11.37 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.38 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.39 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.40 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.41 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 11.42 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 11.43 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 11.44 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 11.45 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 11.46 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 11.47 | Revisao funcional individual pendente | codigo=12, testes=13, revisao humana obrigatoria; nao homologado.
- 11.48 | Revisao funcional individual pendente | codigo=11, testes=13, revisao humana obrigatoria; nao homologado.

### Etapa 12
- 12.01 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 12.02 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 12.03 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 12.04 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.05 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.06 | Revisao funcional individual pendente | codigo=2, testes=1, revisao humana obrigatoria; nao homologado.
- 12.07 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 12.08 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.09 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 12.10 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 12.11 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.12 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.13 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.14 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 12.15 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.16 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 12.17 | Revisao funcional individual pendente | codigo=2, testes=1, revisao humana obrigatoria; nao homologado.
- 12.18 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 12.19 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 12.20 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 13
- 13.01 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 13.02 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 13.03 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.
- 13.04 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 13.05 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 13.06 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 13.07 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 13.08 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 13.09 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 13.10 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 13.11 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 13.12 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 13.13 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 13.14 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 13.15 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 13.16 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 13.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 13.18 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 13.19 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 13.20 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 13.21 | Revisao funcional individual pendente | codigo=1, testes=2, revisao humana obrigatoria; nao homologado.
- 13.22 | Revisao funcional individual pendente | codigo=3, testes=4, revisao humana obrigatoria; nao homologado.
- 13.23 | Revisao funcional individual pendente | codigo=11, testes=11, revisao humana obrigatoria; nao homologado.
- 13.24 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 13.25 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.

### Etapa 14
- 14.01 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 14.02 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.03 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 14.04 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.05 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 14.06 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 14.07 | Revisao funcional individual pendente | codigo=13, testes=12, revisao humana obrigatoria; nao homologado.
- 14.08 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 14.09 | Revisao funcional individual pendente | codigo=11, testes=10, revisao humana obrigatoria; nao homologado.
- 14.10 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 14.11 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 14.12 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.13 | Revisao funcional individual pendente | codigo=6, testes=4, revisao humana obrigatoria; nao homologado.
- 14.14 | Revisao funcional individual pendente | codigo=11, testes=9, revisao humana obrigatoria; nao homologado.
- 14.15 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 14.16 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 14.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.18 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.19 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 14.20 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 14.21 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 14.22 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 14.23 | Revisao funcional individual pendente | codigo=1, testes=2, revisao humana obrigatoria; nao homologado.
- 14.24 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 14.25 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.

### Etapa 15
- 15.01 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 15.02 | Revisao funcional individual pendente | codigo=7, testes=5, revisao humana obrigatoria; nao homologado.
- 15.03 | Revisao funcional individual pendente | codigo=2, testes=1, revisao humana obrigatoria; nao homologado.
- 15.04 | Revisao funcional individual pendente | codigo=7, testes=5, revisao humana obrigatoria; nao homologado.
- 15.05 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.06 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.07 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 15.08 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.
- 15.09 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.10 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.11 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.12 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.13 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.14 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 15.15 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.16 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.18 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 15.19 | Revisao funcional individual pendente | codigo=3, testes=2, revisao humana obrigatoria; nao homologado.
- 15.20 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.21 | Revisao funcional individual pendente | codigo=6, testes=4, revisao humana obrigatoria; nao homologado.
- 15.22 | Revisao funcional individual pendente | codigo=13, testes=13, revisao humana obrigatoria; nao homologado.
- 15.23 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 15.24 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 15.25 | Revisao funcional individual pendente | codigo=1, testes=2, revisao humana obrigatoria; nao homologado.
- 15.26 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.27 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.28 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 15.29 | Revisao funcional individual pendente | codigo=6, testes=7, revisao humana obrigatoria; nao homologado.
- 15.30 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.

### Etapa 16
- 16.01 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.02 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.03 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 16.04 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.05 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.07 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.08 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 16.09 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 16.10 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.11 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.12 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.13 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.14 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 16.15 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 16.16 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.17 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.18 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 16.19 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.20 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.21 | Revisao funcional individual pendente | codigo=1, testes=2, revisao humana obrigatoria; nao homologado.
- 16.22 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.23 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 16.24 | Revisao funcional individual pendente | codigo=9, testes=10, revisao humana obrigatoria; nao homologado.
- 16.25 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.26 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 16.27 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 16.28 | Revisao funcional individual pendente | codigo=11, testes=13, revisao humana obrigatoria; nao homologado.
- 16.29 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 16.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 17
- 17.01 | Revisao funcional individual pendente | codigo=12, testes=10, revisao humana obrigatoria; nao homologado.
- 17.02 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.03 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 17.04 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 17.05 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 17.06 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 17.07 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.08 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 17.09 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.10 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 17.11 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.12 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 17.13 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 17.14 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 17.15 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 17.16 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.17 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 17.18 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 17.19 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 17.20 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 17.21 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 17.22 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 17.23 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 17.24 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 17.25 | Revisao funcional individual pendente | codigo=3, testes=5, revisao humana obrigatoria; nao homologado.
- 17.26 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 17.27 | Revisao funcional individual pendente | codigo=12, testes=13, revisao humana obrigatoria; nao homologado.
- 17.28 | Revisao funcional individual pendente | codigo=10, testes=11, revisao humana obrigatoria; nao homologado.
- 17.29 | Revisao funcional individual pendente | codigo=9, testes=11, revisao humana obrigatoria; nao homologado.
- 17.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 18
- 18.01 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 18.02 | Revisao funcional individual pendente | codigo=11, testes=11, revisao humana obrigatoria; nao homologado.
- 18.03 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 18.04 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 18.05 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 18.06 | Revisao funcional individual pendente | codigo=6, testes=7, revisao humana obrigatoria; nao homologado.
- 18.07 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 18.08 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 18.09 | Revisao funcional individual pendente | codigo=7, testes=8, revisao humana obrigatoria; nao homologado.
- 18.10 | Revisao funcional individual pendente | codigo=12, testes=14, revisao humana obrigatoria; nao homologado.
- 18.11 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 18.12 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 18.13 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 18.14 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 18.15 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 18.16 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 18.17 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 18.18 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 18.19 | Revisao funcional individual pendente | codigo=14, testes=12, revisao humana obrigatoria; nao homologado.
- 18.20 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 18.21 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 18.22 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 18.23 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 18.24 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 18.25 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 18.26 | Revisao funcional individual pendente | codigo=8, testes=10, revisao humana obrigatoria; nao homologado.
- 18.27 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 18.28 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 18.29 | Revisao funcional individual pendente | codigo=13, testes=14, revisao humana obrigatoria; nao homologado.
- 18.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 19
- 19.01 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 19.02 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 19.03 | Revisao funcional individual pendente | codigo=6, testes=7, revisao humana obrigatoria; nao homologado.
- 19.04 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 19.05 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 19.06 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 19.07 | Revisao funcional individual pendente | codigo=13, testes=12, revisao humana obrigatoria; nao homologado.
- 19.08 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 19.09 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 19.10 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 19.11 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 19.12 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 19.13 | Revisao funcional individual pendente | codigo=7, testes=5, revisao humana obrigatoria; nao homologado.
- 19.14 | Revisao funcional individual pendente | codigo=15, testes=13, revisao humana obrigatoria; nao homologado.
- 19.15 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 19.16 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 19.17 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 19.18 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 19.19 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 19.20 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 19.21 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 19.22 | Revisao funcional individual pendente | codigo=13, testes=13, revisao humana obrigatoria; nao homologado.
- 19.23 | Revisao funcional individual pendente | codigo=12, testes=11, revisao humana obrigatoria; nao homologado.
- 19.24 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 19.25 | Revisao funcional individual pendente | codigo=13, testes=11, revisao humana obrigatoria; nao homologado.
- 19.26 | Revisao funcional individual pendente | codigo=15, testes=16, revisao humana obrigatoria; nao homologado.
- 19.27 | Revisao funcional individual pendente | codigo=18, testes=18, revisao humana obrigatoria; nao homologado.
- 19.28 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 19.29 | Revisao funcional individual pendente | codigo=17, testes=18, revisao humana obrigatoria; nao homologado.
- 19.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 20
- 20.01 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 20.02 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 20.03 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 20.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 20.05 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 20.06 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 20.07 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 20.08 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 20.09 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 20.10 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 20.11 | Revisao funcional individual pendente | codigo=14, testes=13, revisao humana obrigatoria; nao homologado.
- 20.12 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 20.13 | Revisao funcional individual pendente | codigo=13, testes=13, revisao humana obrigatoria; nao homologado.
- 20.14 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 20.15 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 20.16 | Revisao funcional individual pendente | codigo=12, testes=12, revisao humana obrigatoria; nao homologado.
- 20.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 20.18 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 20.19 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 20.20 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 20.21 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 20.22 | Revisao funcional individual pendente | codigo=14, testes=14, revisao humana obrigatoria; nao homologado.
- 20.23 | Revisao funcional individual pendente | codigo=20, testes=20, revisao humana obrigatoria; nao homologado.
- 20.24 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 20.25 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 20.26 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 20.27 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 20.28 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 20.29 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 20.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 21
- 21.01 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 21.02 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 21.03 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 21.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 21.05 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 21.06 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 21.07 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 21.08 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 21.09 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 21.10 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 21.11 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 21.12 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 21.13 | Revisao funcional individual pendente | codigo=9, testes=7, revisao humana obrigatoria; nao homologado.
- 21.14 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 21.15 | Revisao funcional individual pendente | codigo=11, testes=10, revisao humana obrigatoria; nao homologado.
- 21.16 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 21.17 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 21.18 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 21.19 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 21.20 | Revisao funcional individual pendente | codigo=13, testes=14, revisao humana obrigatoria; nao homologado.
- 21.21 | Revisao funcional individual pendente | codigo=11, testes=9, revisao humana obrigatoria; nao homologado.
- 21.22 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 21.23 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 21.24 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 21.25 | Revisao funcional individual pendente | codigo=3, testes=5, revisao humana obrigatoria; nao homologado.
- 21.26 | Revisao funcional individual pendente | codigo=10, testes=8, revisao humana obrigatoria; nao homologado.
- 21.27 | Revisao funcional individual pendente | codigo=13, testes=11, revisao humana obrigatoria; nao homologado.
- 21.28 | Revisao funcional individual pendente | codigo=10, testes=12, revisao humana obrigatoria; nao homologado.
- 21.29 | Revisao funcional individual pendente | codigo=12, testes=13, revisao humana obrigatoria; nao homologado.
- 21.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 22
- 22.01 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.02 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.03 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 22.04 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 22.05 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 22.06 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.07 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 22.08 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 22.09 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 22.10 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 22.11 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 22.12 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 22.13 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.14 | Revisao funcional individual pendente | codigo=3, testes=2, revisao humana obrigatoria; nao homologado.
- 22.15 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 22.16 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.17 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 22.18 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.19 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 22.20 | Revisao funcional individual pendente | codigo=10, testes=11, revisao humana obrigatoria; nao homologado.
- 22.21 | Revisao funcional individual pendente | codigo=8, testes=10, revisao humana obrigatoria; nao homologado.
- 22.22 | Revisao funcional individual pendente | codigo=9, testes=11, revisao humana obrigatoria; nao homologado.
- 22.23 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 22.24 | Revisao funcional individual pendente | codigo=10, testes=11, revisao humana obrigatoria; nao homologado.
- 22.25 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 22.26 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 22.27 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 22.28 | Revisao funcional individual pendente | codigo=14, testes=16, revisao humana obrigatoria; nao homologado.
- 22.29 | Revisao funcional individual pendente | codigo=12, testes=12, revisao humana obrigatoria; nao homologado.
- 22.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 23
- 23.01 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 23.02 | Revisao funcional individual pendente | codigo=12, testes=12, revisao humana obrigatoria; nao homologado.
- 23.03 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 23.04 | Revisao funcional individual pendente | codigo=3, testes=4, revisao humana obrigatoria; nao homologado.
- 23.05 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 23.06 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 23.07 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 23.08 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 23.09 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 23.10 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 23.11 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 23.12 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 23.13 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 23.14 | Revisao funcional individual pendente | codigo=9, testes=7, revisao humana obrigatoria; nao homologado.
- 23.15 | Revisao funcional individual pendente | codigo=17, testes=15, revisao humana obrigatoria; nao homologado.
- 23.16 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 23.17 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 23.18 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 23.19 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 23.20 | Revisao funcional individual pendente | codigo=14, testes=14, revisao humana obrigatoria; nao homologado.
- 23.21 | Revisao funcional individual pendente | codigo=15, testes=15, revisao humana obrigatoria; nao homologado.
- 23.22 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 23.23 | Revisao funcional individual pendente | codigo=15, testes=14, revisao humana obrigatoria; nao homologado.
- 23.24 | Revisao funcional individual pendente | codigo=29, testes=19, revisao humana obrigatoria; nao homologado.
- 23.25 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 23.26 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.
- 23.27 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 23.28 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 23.29 | Revisao funcional individual pendente | codigo=9, testes=9, revisao humana obrigatoria; nao homologado.
- 23.30 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 24
- 24.01 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 24.02 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 24.03 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 24.04 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 24.05 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 24.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 25
- 25.01 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 25.02 | Revisao funcional individual pendente | codigo=6, testes=7, revisao humana obrigatoria; nao homologado.
- 25.03 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 25.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 25.05 | Revisao funcional individual pendente | codigo=4, testes=6, revisao humana obrigatoria; nao homologado.
- 25.06 | Revisao funcional individual pendente | codigo=7, testes=9, revisao humana obrigatoria; nao homologado.

### Etapa 26
- 26.01 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 26.02 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 26.03 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 26.04 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 26.05 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.
- 26.06 | Revisao funcional individual pendente | codigo=11, testes=10, revisao humana obrigatoria; nao homologado.

### Etapa 27
- 27.01 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 27.02 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 27.03 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 27.04 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 27.05 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 27.06 | Revisao funcional individual pendente | codigo=9, testes=8, revisao humana obrigatoria; nao homologado.

### Etapa 28
- 28.01 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 28.02 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 28.03 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 28.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 28.05 | Revisao funcional individual pendente | codigo=4, testes=3, revisao humana obrigatoria; nao homologado.
- 28.06 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.

### Etapa 29
- 29.01 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 29.02 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 29.03 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 29.04 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 29.05 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 29.06 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.

### Etapa 30
- 30.01 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 30.02 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 30.03 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 30.04 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 30.05 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 30.06 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.

### Etapa 31
- 31.01 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 31.02 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 31.03 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 31.04 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 31.05 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 31.06 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.

### Etapa 32
- 32.01 | Revisao funcional individual pendente | codigo=4, testes=5, revisao humana obrigatoria; nao homologado.
- 32.02 | Revisao funcional individual pendente | codigo=5, testes=6, revisao humana obrigatoria; nao homologado.
- 32.03 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.
- 32.04 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 32.05 | Revisao funcional individual pendente | codigo=4, testes=2, revisao humana obrigatoria; nao homologado.
- 32.06 | Revisao funcional individual pendente | codigo=2, testes=3, revisao humana obrigatoria; nao homologado.

### Etapa 33
- 33.01 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 33.02 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 33.03 | Revisao funcional individual pendente | codigo=3, testes=4, revisao humana obrigatoria; nao homologado.
- 33.04 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 33.05 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 33.06 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.

### Etapa 34
- 34.01 | Revisao funcional individual pendente | codigo=4, testes=2, revisao humana obrigatoria; nao homologado.
- 34.02 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 34.03 | Revisao funcional individual pendente | codigo=6, testes=4, revisao humana obrigatoria; nao homologado.
- 34.04 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 34.05 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 34.06 | Revisao funcional individual pendente | codigo=10, testes=8, revisao humana obrigatoria; nao homologado.

### Etapa 35
- 35.01 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 35.02 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 35.03 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 35.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 35.05 | Revisao funcional individual pendente | codigo=13, testes=14, revisao humana obrigatoria; nao homologado.
- 35.06 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.

### Etapa 36
- 36.01 | Revisao funcional individual pendente | codigo=8, testes=6, revisao humana obrigatoria; nao homologado.
- 36.02 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 36.03 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 36.04 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 36.05 | Revisao funcional individual pendente | codigo=11, testes=9, revisao humana obrigatoria; nao homologado.
- 36.06 | Revisao funcional individual pendente | codigo=13, testes=11, revisao humana obrigatoria; nao homologado.

### Etapa 37
- 37.01 | Revisao funcional individual pendente | codigo=3, testes=3, revisao humana obrigatoria; nao homologado.
- 37.02 | Revisao funcional individual pendente | codigo=7, testes=7, revisao humana obrigatoria; nao homologado.
- 37.03 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 37.04 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.
- 37.05 | Revisao funcional individual pendente | codigo=11, testes=10, revisao humana obrigatoria; nao homologado.
- 37.06 | Revisao funcional individual pendente | codigo=13, testes=12, revisao humana obrigatoria; nao homologado.

### Etapa 38
- 38.01 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 38.02 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 38.03 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 38.04 | Revisao funcional individual pendente | codigo=6, testes=7, revisao humana obrigatoria; nao homologado.
- 38.05 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 38.06 | Revisao funcional individual pendente | codigo=8, testes=8, revisao humana obrigatoria; nao homologado.

### Etapa 39
- 39.01 | Revisao funcional individual pendente | codigo=6, testes=5, revisao humana obrigatoria; nao homologado.
- 39.02 | Revisao funcional individual pendente | codigo=10, testes=10, revisao humana obrigatoria; nao homologado.
- 39.03 | Revisao funcional individual pendente | codigo=7, testes=5, revisao humana obrigatoria; nao homologado.
- 39.04 | Revisao funcional individual pendente | codigo=8, testes=9, revisao humana obrigatoria; nao homologado.
- 39.05 | Revisao funcional individual pendente | codigo=8, testes=10, revisao humana obrigatoria; nao homologado.
- 39.06 | Revisao funcional individual pendente | codigo=10, testes=12, revisao humana obrigatoria; nao homologado.

### Etapa 40
- 40.01 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 40.02 | Revisao funcional individual pendente | codigo=7, testes=6, revisao humana obrigatoria; nao homologado.
- 40.03 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 40.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 40.05 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 40.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 41
- 41.01 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 41.02 | Revisao funcional individual pendente | codigo=10, testes=9, revisao humana obrigatoria; nao homologado.
- 41.03 | Revisao funcional individual pendente | codigo=8, testes=7, revisao humana obrigatoria; nao homologado.
- 41.04 | Revisao funcional individual pendente | codigo=6, testes=6, revisao humana obrigatoria; nao homologado.
- 41.05 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.
- 41.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 42
- 42.01 | Revisao funcional individual pendente | codigo=5, testes=5, revisao humana obrigatoria; nao homologado.
- 42.02 | Revisao funcional individual pendente | codigo=11, testes=8, revisao humana obrigatoria; nao homologado.
- 42.03 | Revisao funcional individual pendente | codigo=5, testes=3, revisao humana obrigatoria; nao homologado.
- 42.04 | Revisao funcional individual pendente | codigo=4, testes=4, revisao humana obrigatoria; nao homologado.
- 42.05 | Revisao funcional individual pendente | codigo=8, testes=6, revisao humana obrigatoria; nao homologado.
- 42.06 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.

### Etapa 43
- 43.01 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 43.02 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 43.03 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 43.04 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 43.05 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 43.06 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.

### Etapa 44
- 44.02 | Revisao funcional individual pendente | codigo=2, testes=2, revisao humana obrigatoria; nao homologado.
- 44.03 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.04 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.05 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.06 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.07 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.09 | Revisao funcional individual pendente | codigo=1, testes=1, revisao humana obrigatoria; nao homologado.
- 44.10 | Revisao funcional individual pendente | codigo=5, testes=4, revisao humana obrigatoria; nao homologado.

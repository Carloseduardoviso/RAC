# Etapa 44 — Gestão permanente de melhorias futuras
Planejada em 2026-12-09. Processo transversal contínuo, não uma fila de funcionalidades duplicadas. Reutilizar 16, 19, 21, 22, 42 e 43. Aplicar desde já ao planejamento, sem interromper homologação.

- [x] 44.01 Registro permanente de ideias, solicitações do proprietário, incidentes, feedback e oportunidades, com origem e ID. Implementação local: `tools/RAC.MasterCli/ImprovementRegistry.cs`, `docs/RAC-MELHORIAS-REGISTRO.json`, testes xUnit de gravação, DryRun e concorrência; script legado preservado para rollback. CI remoto e interface Web ainda não homologados.
- [ ] 44.02 Triagem de lacunas e duplicidades contra etapas 01–43 e código existente; vincular melhorias a requisitos canônicos. Parcial: implementação C# `RAC.MasterCli/ImprovementTriage.cs`, triagem heurística do inventário e checklists históricos numerados, vínculos explícitos, títulos repetidos, candidatos textuais e referências de código/testes verificadas por caminho no relatório `RAC-MELHORIAS-TRIAGEM.json` (schema 2); faltam cobertura histórica integral, reconciliação semântica e revisão humana.
- [ ] 44.03 Avaliação de benefício, custo total, risco, viabilidade, licenciamento, segurança e capacidade; comparar alternativa de não implementar. Parcial: avaliador C# `ImprovementAssessment.cs`, oito critérios, pareceres declarados e relatório `RAC-MELHORIAS-AVALIACAO.json`, validação de evidências informadas e testes locais; faltam evidências reais verificadas, revisão humana e CI remoto.
- [ ] 44.04 Priorização P0–P6, dependências, responsáveis, estimativas, critérios de aceite e evidências; aprovação do proprietário quando necessária. Parcial: `ImprovementPrioritization.cs`, ordem consultiva por dependências e prioridade declarada, validação de ciclos e integração com avaliação, relatório `RAC-MELHORIAS-PRIORIZACAO.json` e testes locais; dados reais, validação de dependências, decisão humana e CI remoto pendentes.
- [ ] 44.05 Radar de tecnologias e modelos locais, mudanças de mercado e requisitos regulatórios; propostas fundamentadas, sem instalação automática. Parcial: `ImprovementTechnologyRadar.cs`, observações rastreáveis, validade explícita, verificação estrutural de referências, custos declarados e integração consultiva com inventário/catálogo; relatório `RAC-MELHORIAS-RADAR.json`; faltam coleta periódica, fontes primárias verificadas, integração auditável com propostas e revisão humana.
- [ ] 44.06 Revisão de desempenho, incidentes, dívida técnica, feedback e valor realizado; propor correção, simplificação ou aposentadoria. Parcial: `ImprovementPerformanceReview.cs`, observações rastreáveis, vínculo MEL e inventário, comparação declarada de baseline/resultado, integração com scorecard e recomendações consultivas; relatório `RAC-MELHORIAS-REVISAO-DESEMPENHO.json`; coleta de telemetria, validação de evidências e revisão humana pendentes.
- [ ] 44.07 Experimentos isolados, testes reproduzíveis, revisão independente e homologação PAPER antes de ativação autorizada. Parcial: ImprovementExperiments.cs valida protocolo, criterios, reproducao declarada, isolamento, PAPER, revisao independente e reversao planejada; relatorio RAC-MELHORIAS-EXPERIMENTOS.json; faltam execucoes reais isoladas, verificacao de evidencias e homologacao humana.
- [x] 44.08 Atualização do Master Plan, inventário e histórico no mesmo commit/MR; validar IDs únicos e consistência em CI. Evidência técnica parcial: gerador paralelo `MasterDocumentGenerator.cs` em C# para inventário e histórico, comando `gerar-master --check` equivalente ao PowerShell no ambiente Windows local com 534 IDs; testes de regressão e etapa de comparação adicionada ao workflow. Scripts PowerShell preservados para rollback; CI remoto, commits/MR e substituição definitiva ainda não homologados.
- [ ] 44.09 Painel Web de melhorias: proposta, triagem, aprovada, planejada, em execução, homologada, rejeitada, adiada e aposentada; histórico auditável. Parcial: `src/RAC.Web/wwwroot/improvements.html` + `improvements.js`, rota GET `/api/improvements/dashboard` protegida por `RacRiskReviewer`, resumo consolidado de registro, triagem, avaliação, planejamento, experimentos e observações documentais, apenas leitura. Não constitui trilha de decisões auditadas; histórico formal de transições, fluxo de aprovação humana, persistência operacional, CI remoto e homologação Web continuam pendentes. Evolucao local: RacImprovementDecisionStore e migration de pareceres humanos append-only criados; 15 testes direcionados aprovados, inclusive integracao SQL LocalDB; API de parecer com sessao RAC, CSRF, historico e teste HTTP LocalDB aprovado; proxy Web, interface, workflow, implantacao e autorizacao independente pendentes.
- [ ] 44.10 Revisão periódica proposta mensal e após incidentes relevantes; reavaliar prioridades, capacidade e benefícios, sem calendário de implantação fictício.

## Política permanente
Toda melhoria futura aprovada deve ser registrada no cronograma, com rastreabilidade, antes de implementação. Ideias não aprovadas ficam em backlog de avaliação, sem serem tratadas como entregas autorizadas. Não duplicar requisitos; criar novos IDs somente para lacunas reais. Preservar autoridade do proprietário, risco independente, orçamento externo de tokens R$ 0, IA local, segregação, revisão humana e autorização separada para produção ou operações financeiras. Nenhuma contratação paga, ordem REAL/TESTNET, transferência, saque, alavancagem, alteração unilateral de políticas ou autoelevação de privilégios. O processo não garante lucro nem autoriza execução autônoma de mudanças.

## Progresso 44.09.05 - 2026-12-17

Proxy Web estrito, painel de parecer humano APROVAR/REJEITAR (opiniao auditavel, nao aprovacao de implantacao), justificativa, historico persistido, CSRF e verificacao fail-closed dos indicadores de nao autorizacao implementados no repositorio RAC. Testes HTTP com RAC.Web real e backend isolado, e navegador Edge isolado com dados sinteticos. Workflow de transicao de estado, homologacao independente, migracao operacional e implantacao permanecem pendentes. Nenhum direito financeiro habilitado.

## Progresso 44.09.06 - 2026-12-18

Politica consultiva da maquina de estados e endpoint GET autenticado de pre-avaliacao implementados, exibindo rotas candidatas e bloqueios. Pareceres distintos por papel e identidade, versao SHA-256, rejeicoes e pendencias sao considerados; autorizacao do proprietario, revisao de evidencias e ledger de transicoes permanecem bloqueantes. Nada altera o status documental, implanta software ou habilita operacao financeira. A etapa 44.09 continua parcial.

## Progresso 44.09.07 - 2026-12-18

Implementada solicitacao de transicao auditavel em SQL append-only (migration criada apenas no repositorio), API GET/POST com sessao RAC, CSRF, validacao de candidato/digest e protecao contra repeticoes, proxy restrito e formulario/historico no painel. Solicitacoes permanecem PENDENTES e nao alteram o status documental. Atestado de evidencias, autorizacao formal do proprietario, transicao atomica autorizada, homologacao e implantacao pendentes. Nao concede permissoes financeiras.

## Progresso 44.09.08 - 2026-12-18

Declarações documentais de autorização de proprietário e revisão independente implementadas como documentos NÃO VERIFICADOS, nunca como aprovações. Tabela SQL append-only com FK para pedido pendente, regras de papéis e independência no backend, GET/POST com CSRF, painel de evidências declaradas, testes isolados. É indispensável validar identidade real do proprietário e conteúdo do documento antes de qualquer autorização: todas as flags continuam false. Projeto permanece parcial e não altera estados, negociações ou ambiente operacional.

## Progresso 44.09.09 - 2026-12-18

Conferencia server-side SHA-256 de bytes temporarios de arquivos ate 1 MiB implementada com recibos SQL imutaveis e conferente humano de papel distinto do declarante e solicitante. O resultado HASH_MATCH_ONLY prova somente correspondencia dos bytes apresentados com o digest anteriormente declarado, jamais titularidade, custodia ou assinatura. O painel, proxy RAC e API exigem sessao propria e CSRF. Todos os indicadores de autorizacao, transicao e financas seguem false, etapa parcial. Testes locais: 44 .NET e 33 frontend aprovados. Migration nao aplicada em producao.

## Progresso 44.09.10 - 2026-12-19

Preflight de evidencias consultivo na API RAC: detecta inconsistencias e pendencias de declaracoes, recibos SHA-256, papeis e versao da proposta; sempre retorna BLOCKED_ADVISORY_ONLY e autorizacoes false. Tres testes novos aprovados, 47 testes RacImprovement no total, build API sem erros. Nao comprova identidade, custodia ou assinatura, nem executa transicoes. Homologacao Web/HTTP, revisao humana e migracao operacional ainda pendentes. Sem ordens financeiras.

## Complemento 44.09.10 - 2026-12-19

Proxy e painel de preflight consultivo integrados, 47 testes .NET, proxy e Edge isolados aprovados. Incremento consultivo tecnicamente validado; 44.09 continua parcial e todas as autorizacoes permanecem false.

## Progresso 44.09.11 - 2026-12-19

Prototipo isolado de assinatura ECDSA P-256 com vinculo ao pedido e evidencia, chave publica fixada e expiracao; 48 testes RacImprovement aprovados. Nao verifica titularidade real e nenhuma autorizacao concedida. Pendente cadastro formal, custodia/revogacao da chave, anti-replay, integracao e revisao independente; 44.09 parcial.

## Progresso 44.09.12 - 2026-12-19

Perfil SQL runtime impede UPDATE/DELETE de quatro historicos de melhorias; validacao LocalDB descartavel confirma SELECT/INSERT permitidos e UPDATE/DELETE/ALTER negados, com teste de idempotencia. Sem aplicacao operacional. Continuar tarefas independentes mantendo pendencias documentadas da 44.09.11.


## Incremento 44.09.13 - anti-replay em laboratorio - 2026-12-19

Prototipo anti-replay local limitado e sincronizado, bloqueando reutilizacao do ID da solicitacao sem eviction e recusando excesso de capacidade. Regressao RacImprovement: 52 aprovados, 0 falhas. Sem persistencia ou autorizacao; registro duravel atomico, revogacao e titularidade formal continuam pendentes. 44.09 parcial.


## Incremento 44.09.14 - vigencia e revogacao em laboratorio - 2026-12-19

Politica isolada de vigencia/revogacao da chave fixada, com vinculo de identidade, fingerprint e prazo do pedido; 53 testes RacImprovement aprovados, zero falhas. Snapshot sintetico apenas, sem cadastro real, persistencia ou integracao operacional. Avancar na revisao consultiva 44.10 mantendo gates pendentes de 44.09.


## Incremento 44.10.01 - revisao periodica consultiva - 2026-12-19

Implementado `ImprovementPeriodicReview` e comando consultivo `dotnet run --project tools/RAC.MasterCli -- revisao-periodica --data 2026-12-19` (opcional `--ultima-revisao AAAA-MM-DD`, somente se conhecida). A data explicita evita agenda ficticia; sem ultima revisao declarada, o resultado recomenda revisar e nao inventa vencimento. Indica ciclo mensal, incidentes declarados altos/criticos ou sem severidade e ainda abertos ou posteriores a ultima revisao, observacoes antigas (>30 dias) e registros sem revisao. Pauta: prioridades/dependencias, capacidade/custos, beneficios, incidentes/riscos e pendencias. Regra mensal/data de corte e severidades sao configuracao inicial consultiva, sujeita a revisao humana. 93 testes MasterImprovement/RacImprovement aprovados, zero falhas/ignorados, e comando local executado com dados documentais existentes, retornando ULTIMA_REVISAO_NAO_INFORMADA. Sem execucao de agenda, alteracao de prioridades, aprovacao ou deploy; 44.10 parcial ate registro verificavel da revisao, dados reais e processo humano.


## Incremento 44.10.02 - historico declarado de revisao periodica - 2026-12-19

`ImprovementPeriodicReviewHistory` valida historico JSON schema 1 (limite 1 MiB/1.000 revisoes), identificadores REV-PER unicos, data nao futura, declaracao de revisor, referencia documental, SHA-256 declarado e cobertura dos cinco temas da pauta. Rejeita propriedades extras/duplicadas e registros incompletos; deriva a ultima data declarada sem inventar revisoes. CLI `revisao-periodica --data 2026-12-19` usa o historico vazio versionado por padrao; `--historico` alternativo ou `--ultima-revisao` declarada sao mutuamente exclusivos. Regressao MasterImprovement/RacImprovement: 96 aprovados, 0 falhas/ignorados, CLI confirmou ULTIMA_REVISAO_NAO_INFORMADA. Historico somente leitura, sem prova de identidade, custodia ou integridade real de documento, sem homologacao, deploy, migracao operacional ou autorizacao financeira. 44.10 permanece parcial por falta de revisao humana e evidencias reais.


## Incremento 44.10.03 - validacao automatica consultiva no CI - 2026-12-19

Script `tools/Testar-RacRevisaoPeriodica.ps1` executa o CLI em modo somente leitura, valida data de referencia, tipos booleanos, revisao humana obrigatoria e ausencia de autorizacoes; historico vazio deve retornar pendencia sem sugerir data ficticia. Integrado ao workflow de build/testes existente com permissao contents: read, sem agenda de implantacao nem operacoes financeiras. Validacao local Release: build MasterCli 0 erros/avisos e script aprovado para 2026-12-19. Regressao anterior 96 testes direcionados aprovados; execucao remota do CI ainda nao confirmada. 44.10 permanece parcial ate revisao humana documentada e verificacao real das evidencias.


## Incremento 44.10.04 - conferencia local de hash de evidencia de revisao - 2026-12-19

CLI `verificar-revisao-periodica --data AAAA-MM-DD --historico <arquivo-json> --id REV-PER-000001 --arquivo <documento>` associa declaracao validada a arquivo local indicado explicitamente, le no maximo 1 MiB sem persistir bytes e calcula SHA-256. Retorna HASH_MATCH_ONLY ou HASH_MISMATCH (codigo de saida 2 para divergencia), rejeita arquivos vazios/grandes e ID inexistente. Nao autentica identidade, custodia ou homologacao; todas as flags de autorizacao permanecem false. Regressao MasterImprovement/RacImprovement: 98 testes aprovados, zero falhas/ignorados. CLI ponta a ponta com arquivos sinteticos descartaveis confirmou correspondencia e divergencia. Nenhuma evidencia real cadastrada, deploy, migracao operacional ou operacao financeira; 44.10 parcial pelas pendencias humanas e reais.

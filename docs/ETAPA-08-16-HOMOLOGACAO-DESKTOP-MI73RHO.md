# RAC — Homologação parcial no computador principal (03/12/2026)

Host: DESKTOP-MI73RHO. Commit de base: 38ae5d2. Sem habilitar negociação ou ativar agentes.

## Verificações concluídas

- Repositório main atualizado e limpo; Docker Desktop iniciado.
- Nove containers em execução, com API, Web e SQL saudáveis. Prometheus pronto.
- Testes direcionados de autenticação e memória no computador principal: **9 aprovados, 0 falhas**. Regressão global prévia no secundário: **860 aprovados, 6 ignorados, 0 falhas**; não repetida aqui.
- Backups locais criptografados de 03/12/2026 recuperados; tarefa de backup e monitor retornaram código 0. HMAC/AES/SHA-256 verificados.
- Restauração do backup em banco temporário separada, DBCC CHECKDB aprovado; 50 tabelas, 4 ordens, zero Testnet. Banco temporário removido.
- Quatro migrações primeiro ensaiadas em cópia restaurada e depois aplicadas em RAC_Isolated: AgentCredentials (20261203023251), ScientificAssessmentAudit (20261203145405), IndependentReviewerDeclarationAudit (20261203165000), HumanScientificDecisionAudit (20261203170315). Quatro tabelas novas confirmadas, banco íntegro e 4 ordens preexistentes preservadas, zero Testnet.
- API recompilada e recriada com configuração Docker Compose verificada por hash, volume persistente rac-isolated_api-dpkeys preservado, rede rac-isolated_egress reconectada. Imagem anterior identificada localmente por rac-isolated-api:pre-agent-homologation-20261203.
- HTTP: /api/health = 200; /api/agents/me, /api/agents/me/memory, /api/agents/me/collective-review-queue e /api/research/human-scientific-queue sem autenticação = 401.
- Prometheus: sete séries up=1; cinco probe_success=1, incluindo saúde da API, Web, SQL e endpoints públicos Binance. O log da API exibiu seis eventos de cooldown público; necessita análise separada.
- Ana, Rebeca e Carlos permanecem REGISTERED, cada qual com função COORDINATION, RESEARCH e RISK; nenhuma credencial armazenada. TestnetExecutionStates.Enabled=0; zero ordens Testnet. Nenhuma flag de integração de memória ou execução financeira foi ativada nesta intervenção.
- A chave DataProtection foi preservada em volume com permissões do diretório 700 e arquivo 600.

## Pendências e restrições

- A confirmação da autenticação real via credenciais válidas e a persistência de sessões autenticadas após novo restart ainda não foi realizada no computador principal, porque os três agentes continuam REGISTERED e sem credenciais. Não marcar homologação operacional como completa.
- Integração de memória individual dos três agentes é opt-in e consultiva, não validação de execução autônoma. Testes realizados localmente utilizam bancos descartáveis; não alteram os estados do banco operacional.
- A validação de credenciais de administrador, criptografia adicional da chave DataProtection, privilégios SQL mínimos, aprovação científica independente e itens abertos da etapa 02.17 permanecem pendentes.
- Não atualizar flags de trading/Testnet, emitir credenciais de agente, ativar membros, enviar ordens ou migrar segredos sem plano e aprovação explícitos.

## Validação complementar

- Bateria ampliada de autenticação dos agentes, memória individual e consulta/revisão coletiva no computador principal: **14 testes aprovados, nenhum ignorado e nenhuma falha**. Execução concluída com código 0; casos com LocalDB são isolados do banco operacional.

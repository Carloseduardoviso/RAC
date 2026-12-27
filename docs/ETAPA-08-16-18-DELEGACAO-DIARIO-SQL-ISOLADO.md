# Etapa 08.16.18 - Diario SQL isolado de delegacao

Base b303978, worktree Stage08-DelegationSql-b303978, DESKTOP-MI73RHO, 27/12/2026. Complementa o ensaio em memoria de ETAPA-08-16-18-DELEGACAO-REGRA-ISOLADA.md. Nenhuma autorizacao financeira.

## Incremento implementado

- RacIsolatedDelegationSqlJournal recebe exclusivamente GUID nao vazio, monta por dentro o catalogo RAC_DELEGATION_REHEARSAL_<GUID N> e conecta somente a (localdb)\MSSQLLocalDB, autenticacao integrada, sem pool ou connection string configuravel. Verifica catalogo efetivo antes de ler.
- Um agregado sintetico por catalogo descartavel. Journal append-only pelo contrato, evento GUID unico, versao esperada e head/clock persistidos sob transacao serializable e applock exclusivo. Reinstancia o motor existente e reexecuta os eventos aceitos em ordem; verifica contagem, versoes, evento/command, JSON canonico, cadeia SHA-256, head e clock. Inconsistencia bloqueia a leitura; nao existe reparo automatico ou concessao.
- Clock UTC monotono persiste tambem em leituras e rejeicoes com horario valido; recriar instancia nao permite retroceder o relogio. Revogacao e veto terminais sobrevivem ao replay; repeticao exata nao reabre elegibilidade nem gera nova aprovacao. Resultado somente apos commit.
- Schema de fixture criado apenas pelos testes, sem alteracao do RacDbContext, migrations, cadastro, credenciais, permissoes, DI, HTTP, executor, Worker, risco ou flags. Dados sinteticos. A cadeia digest detecta inconsistencias, nao autentica a custodia nem impede adulteracao privilegiada coordenada. Nao e armazenamento operacional.

## Evidencias

- Harness temporario cache-only com fontes reais da worktree, .NET 10, SqlClient 6.1.1, Release, warnings-as-errors: 52/52 aprovados, zero falhas/ignorados, exit 0, 12,6252 s de VSTest. 9 novos casos + 43 regressoes de preflight/competencias/ensaio em memoria. 8 novos casos SQL usam catalogos GUID descartaveis; 1 teste puro rejeita GUID vazio. Consulta count-only ao master LocalDB: zero catalogos RAC_DELEGATION_REHEARSAL_ apos o ensaio.
- Recuperacao em novas instancias por evento; revogacao e veto terminais; retrocesso do clock apos leitura rejeitada e expiracao; concorrencia entre duas instancias/CAS e replay conflitante; trigger sintetico falha apos INSERT e rollback de journal+head; truncamento/mutacao do payload/head rejeitados.
- Logs locais temporarios: RAC-DelegationSql-Harness-b303978/test.log. Restore de cache local, NuGetAudit=false: nao e auditoria de dependencias.
- Limite: recuperacao de instancia/registro SQL, nao restart do servico SQL, backup/restore, resiliencia a falha do host ou prova de identidade independente. Persistencia real, esquema operacional, integracao com executor e autenticacao/aceite independente continuam pendentes. Resultados IdentityVerified, GrantsPermission, TradingAuthorized permanecem false. Nenhum deploy ou ordem real/Testnet.


- Revalidacao no projeto oficial RAC.Tests: restore cache-only de 8 projetos, build Release serial (m:1, nr:false, UseSharedCompilation=false), zero erros e cinco avisos preexistentes CS8620/xUnit2031 em arquivos nao alterados. Filtro de 4 classes: 52/52 aprovados, zero falhas/ignorados, VSTest 13,6573 s, REAL_TEST_EXIT=0; total do processo 211,62 s. Cleanup LocalDB count-only novamente zero. Log temporario RAC-DelegationSql-Harness-b303978/test-real.log. Suite integral nao executada.

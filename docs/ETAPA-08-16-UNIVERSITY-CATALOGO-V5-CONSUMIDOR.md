# Etapas 08/16 — consumidor University V5 e lacunas remanescentes

A rota versionada ja existente aceita exclusivamente version=3, 4 ou 5;
V2 continua padrao na mesma pagina e usa sua rota anterior. Nenhuma
mudanca nos catalogos/digests V1 a V5. O novo consumidor seleciona apenas
V5, verifica digest por reexecucao, projeta resultados conhecidos dos
16 casos, jamais valores, linhas, fontes privadas, autor ou autoridades.
Mesma fronteira owner/session/registro/plano corrente Serializable.
Proxy 15s, browser 20s, cookie unico, no-store, 8 KiB e 7x4, sem execucao
automatica, cancelamento em troca de versao/membro/saida, cinco flags falsas.
UI distingue explicitamente guardas de contagem de conciliacao de trades
ou veto independente. Sem alteracao operacional, financial, migration
real, orders, captura de treino, deployment ou dados reais.

## Inventario de lacunas — sem marcar aceite

Complementa (nao substitui nem reclassifica automaticamente) a matriz
ETAPA-08-16-MATRIZ-FECHAMENTO-UNIVERSITY da base 05bfcb6. Revisao do codigo
e documentos da base b46aacf com V5 consumidor em desenvolvimento.
Os incrementos locais sao comprovacao tecnica, nao homologacao de etapas.

08.01–08.15: permanecem as dependencias documentadas. Em especial
08.10–15 dependem de janela prospectiva completa jan–jun/2027, custodia
de 12 evidencias, revisor independente, estrategia qualificada e
continuidade PAPER autorizada. Nao fabricar resultados ou reduzir janela.

08.16.03/16.05: consulta de demanda, capacidade declarada e templates
implementados API/Web; falta fonte atual autenticada para demanda real,
capacidade medida, executores homologados e formacao validada.
08.16.06/16.03: API/Web curriculo, evidencias de pratica declaradas
agregadas e laboratorios V2–V5. Falta vinculacao a licoes Brain de
fonte explicitamente compartilhavel com ACL/proveniencia autenticada,
pratica independente, avaliacao e certificacao. Catalogos nao treinam.
08.16.14: captura explicita owner/CSRF de demanda agregada, API/Web
com fixture; coleta/medicao real e parecer independente pendentes.
08.16.01–02,04–05,07–13,15–23: componentes e lacunas detalhados na
matriz. Nao cobertos pelos consumidores University: cadastro/executor
operacional, ACL memoria, revisao autenticada de contratacao, metricas
qualidade/custo/risco, capacidade e equipes reais, ciclo de
sucessao/desativacao/reativacao, hierarquia dinamica sob concorrencia,
delegacao/autorizacao autenticada, historico, rollback e continuidade.
08.17–20: implantacao, credenciais/lease revogaveis, expiracao e
comunicacao/reinicio no ambiente autorizado exigem comprovacao atual.

16.01–02: simulacao probabilistica e contrafactual integrada, dados
temporais/custos e validacao independente. Nao autorizadas neste ciclo.
16.04,06–10: pratica por identidade, certificacao/reciclagem,
promocao/sucessao, Guardian/risco e auditoria independente. Laboratorios
apenas testam politicas; nao substituem aceite real desses requisitos.
16.11–14: deteccao integrada de vieses/fraude, auditoria Brain,
inventario de dependencias continuo vinculado ao commit e workflow
supervisionado de experimentos. Possivel proximo pacote tecnico
independente de operacao: 16.13 read-only inventario vinculado ao
commit, sem arquivos secretos/servicos externos. Requer revisao
de escopo antes de implementar.
16.15–17: Git/CI/MR/Sonar/SBOM/licencas/vulnerabilidades e rollback,
servicos externos, custodia e autorizacao. Nao usar novos servicos
ou instalar componentes de forma autonoma.
16.18–21: War Room, runbooks de recuperacao autorizada, painel por
funcao/estrategia/departamento, benchmarks por papel e revisor.
16.22–24: contrato/identidade executora e mensageria idempotente,
transportes MCP/A2A apenas apos necessidade e isolamento verificados;
sem dispatch/ativacao.
16.25–26: laboratorio Alpha integrado e vantagem liquida revisada
independentemente; depende de fontes financeiras/criterios autorizados.
16.27–30: isolamento operacional por ambiente, Command Center/RBAC,
homologacao PAPER integrada e criterios/revisor/rollback por modulo.

### Modulos especializados sem exercicio de laboratorio neste ciclo
ADVISORY_ONLY_CAPACITY, LEDGER_RECONCILIATION, LIQUIDITY_EVIDENCE,
COST_RECONCILIATION. Necessitam escopo financeiro independente; nao
criar casos que gerem recomendacao, sinal, preco, valor, fill ou ordem.
V5 VIRTUAL_LEDGER_RECONCILIATION so verifica guardas sem linhas,
nao fechamento de trades. RISK_EVIDENCE_RECONCILIATION apenas
relevancia do aviso ficticio, sem identidade/autenticidade real.
Nao confundir cobertura sintetica dos demais modulos com competencia.

## Evidencias do consumidor
RED API 1 HTTP BadRequest em vez de 200; Web 2 falhas esperadas
(404 por seletor fechado e botao V5 desabilitado), 7 aprovados.
GREEN .NET 20/20, zero falhas/ignorados (1,0872 min, Release),
inclui HTTP V2–V5, curriculo e V5 dominio. LocalDB descartavel 0
fixtures remanescentes. GREEN University Web 33/33, zero falhas
(83,230 s), builds Release/Debug/Homologation zero erros e
avisos. Mocks loopback/DOM, nenhuma chamada operacional.

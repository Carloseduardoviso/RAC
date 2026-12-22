# Etapa 08.01 - Catalogo versionado de experimentos

2026-12-22. Desenvolvimento tecnico concluido no repositorio RAC, sem ativacao, PnL ficticio ou integracao financeira. Catalogo descreve experimentos planejados; nao equivale a execucao, resultado, aprovacao ou rentabilidade.

## Entrega
- ResearchExperimentCatalog.Create gera inventario deterministico, ordenado por SHA256 de configuracao, versao do motor REPLAY_V1 e identidade SHA256 do conjunto. Reutiliza o plano e as regras de identidade existentes; nao altera o significado das estrategias nem o artefato congelado.
- Verify exige o universo esperado informado pelo chamador, igualdade integral dos registros, identificadores, versao e flags. Rejeita entradas ausentes, duplicadas, parametros adulterados, identidade errada, modo/flags inseguras e universo divergente.
- CLI offline: dotnet run --project src/RAC.HistoryResearch -- --research-experiment-catalog [SIMBOLOS_USDT]. Sem simbolos usa os 12 legados; aceita ate 20 simbolos distintos validos. Comando legado --research-experiment-plan preservado. O catalogo nao se conecta a SQL, nao executa pesquisa, nao cria ordens ou autoriza estrategia.

## Evidencias verificadas
- RED: teste novo falhou por ausencia da classe (CS0103/CS0246); GREEN: 21/21 testes Release aprovados (quatro novos, plano, identidade, engine, manifesto, digest e persistencia SQL temporaria). Build de todas as dependencias executado pelo dotnet test; exit 0. Log stage08-catalog-green-20261222.log. Regressao total separada iniciada, resultado ainda nao registrado neste incremento.
- CLI real: 288 entradas legadas, ID 3F2F4EC20D8102AD8DE4EC3D58E076419AC787629B23706BB814F25C4C29DF3F; 480 entradas unicas para 20 ativos, ID 1D1E51038519A7ED0AA3106C16B4ED599AB4D9B0845C6CB81B6F03498A4F50F1. Alteracao da ordem do universo produziu JSON identico. Duplicidade rejeitada exit 2; plano legado 288.
- Artefato local JSON SHA256 DE06239512B0E175C7B9D43B1A845E13D1EACF86E4D7A3341ED79E7E8BA19428. Health local SIMULACAO_LOCAL, realOrdersEnabled=false e testnetOrderEnabled=false.
- Proximo: 08.05 reproducao completa e verificacao dos resultados e hashes persistidos. 08.02-08.04 implementadas anteriormente, regressao focal aprovada; homologacoes externas/prospectivas nao inferidas.

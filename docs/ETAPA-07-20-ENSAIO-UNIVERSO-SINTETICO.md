# 07.20 - Ensaio integrado do universo sintetico

2026-12-23 | base 55e6787 | Release | ambiente LocalDB descartavel.

## Escopo

Amplia o teste de integracao DanielTaskExecutorSqlTests de um ativo valido
para universos ficticios de 538 e 541 mercados elegiveis, correspondentes
somente aos tamanhos observados anteriormente, nao aos simbolos reais.
O Fake HttpMessageHandler cria exchangeInfo e tickers em memoria; usa
o mesmo contrato de parser e persistencia do fluxo real. A fonte nao
e consultada e nao ha alteracao do relogio. Apenas ABCUSDT passa a
triagem economica; os demais mercados sao observacoes validas de baixo
volume ficticio, nao candidatos. Nao ha inferencia de lucro.

| Caso | Cobertura | Ausentes | Rejeitados | Resultado |
|---|---:|---:|---:|---|
| Universo 538 completo | 538/538 | 0 | 0 | RESEARCH_CANDIDATES_AVAILABLE; parecer vinculado |
| Universo 541 completo | 541/541 | 0 | 0 | RESEARCH_CANDIDATES_AVAILABLE; parecer vinculado |
| Universo 538 parcial | 535/538 | 1 | 2 | PARTIAL_COVERAGE; sem tarefa Gabriel |
| Universo 541 parcial | 538/541 | 1 | 2 | PARTIAL_COVERAGE; sem tarefa Gabriel |

Nos casos incompletos, um ticker tem 3 minutos de atraso, outro tem
timestamp 3 minutos no futuro; ambos rejeitados como STALE_OR_FUTURE_DATA.
O universo original permanece intacto. O terceiro ticker esta ausente.
O contrato de 120 segundos permanece igual.

Nos completos, a descoberta persistida em LocalDB cria o relatorio
Daniel para Rebeca e a tarefa quantitativa Gabriel, vinculada pelo
identificador original. O leitor verifica frescor e correspondencia,
o teste recupera lease interrompido e dois executores concorrem sem
duplicar processamento. O relatorio Gabriel para Rebeca preserva os
IDs de mensagem e tarefa Daniel. Matriz exploratoria sintetica,
TradingAuthorized=false, nenhuma validacao independente simulada e
zero ordens reais/Testnet e PaperFills em todas as bases descartaveis.
Nos parciais, o relatorio diagnostico Daniel existe, mas o leitor
Gabriel rejeita a evidencia e nao se cria tarefa/opiniao vinculada.

## Resultado

Restore apenas cache NuGet local. dotnet test Release -m:2, colecoes
serializadas; testes selecionados dos executores SQL (excluindo live),
parser, hardening, Gabriel, Rebeca e PaperStrategyLineage.
52 aprovados, 0 falhas, 0 ignorados, exit 0; 36,8843 s de testes.
Quatro novos casos na mesma teoria. Duplicatas de metadados/tickers
e de evidencias, dados invalidos, ausentes, atrasados, futuros ou
parciais rejeitados nos testes de regressao. Ensaio virtual 07.19
tambem revalidado. Log local stage07-universe-rehearsal-20261223.log.

Nenhum codigo de producao, cronograma, configuracao, banco operacional,
ordem, permissao, risco ou regra de aceitacao alterado. Nenhum registro
V2 criado na base operacional. Bases descartaveis removidas em finally.

## Limites

Esta e evidencia tecnica de escala e encadeamento, nao evidencia de
cobertura real de mercado nem homologacao operacional. A fonte real
deve fornecer observacoes genuinas, frescas e completas; os 120 s
nao podem ser relaxados. A pesquisa 07.19 requer validacao prospectiva
independente real por seis meses/dois cenarios de custos. A simulacao
do contrato de aceite e a regressao nao substituem esse periodo.
Nao alterar o status operacional/manual com base neste ensaio.
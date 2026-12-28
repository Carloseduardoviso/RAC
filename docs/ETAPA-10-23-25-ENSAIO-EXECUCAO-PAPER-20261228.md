# 10.23/10.25 - Ensaio de execucao PAPER ficticio Windows/Linux

Data: 2026-12-28. Base 753f185.

## Entrega
Ferramenta RAC.PaperRoutingHarness executa o componente de 10.23
com dados fixos e inteiramente ficticios. Nao aceita parametros,
nao conecta conta, corretora, API, banco ou motor operacional.
O relatorio JSON registra os oito criterios e exit code distinto
para falha; flags operationalAcceptance e realExecutionEnabled false.

## Evidencias executadas
- Restore local e publish Release do harness: exit 0, sem avisos.
- Windows: 8/8 cenarios, exit 0.
- Linux amd64: 8/8 dos mesmos cenarios, exit 0, container efemero
  usando imagem RAC candidata ja existente (4c3098e), somente
  entrypoint dotnet com DLL do harness; nao iniciou API/worker.
- SHA-256 da DLL antes/depois:
  66FCB3EEC7ADB75CA5BFFC172D28DEDE2B45F84796A5422AFA8CFAA6EB037EE7
- Container sem rede, sem portas/segredos, bind mount read-only,
  filesystem read-only, cap-drop ALL, no-new-privileges, limites
  256 MiB/1 CPU/64 PIDs; removido ao terminar (cleanup confirmado).
- API/Web/SQL ativos continuaram healthy; flags RealOrdersEnabled
  e TestnetOrdersEnabled false observadas. Nenhum restart ou deploy.

| Cenario executado | Windows | Linux |
|---|---|---|
| Compra parcial, conservacao do saldo e estoque | OK | OK |
| Venda confirmada, conservacao do estoque e saldo | OK | OK |
| Replay e conflito de payload/resultado | OK | OK |
| Ambiguidade, sem fallback, cancelamento final | OK | OK |
| Cotacao vencida/futura, falta de profundidade/saldo/estoque e moeda | OK | OK |
| Empate e veto sintetico | OK | OK |
| Reserva concorrente, sem dupla alocacao | OK | OK |
| Fixture nova sem persistencia | OK | OK |

## Limites do aceite
Ensaio de execucao em dois sistemas operacionais, nao homologacao
do runtime ativo ou de SOR conectado. Os mesmos oito cenarios
nao sao dezesseis criterios distintos. Nao valida persistencia,
recuperacao duravel, custodia, conta/cotacao real, adaptador ou
integracao ao motor. A etapa 10 permanece parcial com aceite
operacional independente pendente. Nao autoriza ordem financeira.
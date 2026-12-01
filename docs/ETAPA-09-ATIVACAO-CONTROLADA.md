# Etapa 09 — Ativação controlada da revisão financeira

Baseline: 6f1bdd9, 665 testes aprovados. Homologação LocalDB isolada, não operacional.

## Configuração

O worker Ana e a revisão de capital são opt-in independentes. Para uma instância de homologação isolada, configurar:

- Specialists__AnaAdvisory__Enabled=true
- Specialists__AnaAdvisory__PersistedCapitalReviewEnabled=true
- Specialists__AnaAdvisory__ReviewRequestsEnabled=false
- Specialists__AnaAdvisory__CarlosBatchEnabled=false

Não aplicar ao processo operacional sem verificar o banco de destino, o estado PAPER e as travas. Não iniciar uma segunda instância do motor operacional. Não enviar ordens Testnet ou reais.

## Aceitação operacional pendente

- Confirmar backup e estado PAPER antes de qualquer mudança.
- Confirmar evidências recentes de Rafael e Carlos; ausência de evidência não equivale a aprovação.
- Observar pelo menos três ciclos de um minuto, com janela de evidências de quinze minutos.
- Conferir AnaAdvisories, divergências e ausência de duplicidade; verificar que saldos, posições, ordens e travas não foram alterados pela revisão.
- Em falha, desabilitar PersistedCapitalReviewEnabled e reiniciar somente mediante janela autorizada; preservar registros de auditoria.

A revisão é consultiva. Não autoriza alocação real, não remove travas e não encerra as etapas 08 ou 09. A habilitação operacional e a observação sustentada ainda não foram realizadas.

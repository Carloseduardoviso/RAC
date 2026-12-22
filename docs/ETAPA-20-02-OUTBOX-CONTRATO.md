# Etapa 20.02/20.03 - Outbox de eventos: transicoes e isolamento

Base a196a13. Complemento ao envelope versionado existente (2912fbe/93491a6). O estado de entrega deve respeitar a mesma rota, correlacao, tipo, schema e sequencia; nao cria outra identidade do evento. A transicao e uma proposta de estado (lease novo aleatorio), nunca despacha nem executa a mensagem.

## Contrato proposto
- Uma unidade de concorrencia por stream (schema/remetente/destinatario/tipo/correlacao).
- Sequencias contiguas desde 1; duplicata integral idempotente e conflito de digest rejeitado inclusive apos recibo. O historico tem limite de tamanho; nenhuma eliminacao silenciosa.
- Apenas o primeiro evento ainda nao reconhecido pode receber lease; lease limitado, tentativa incrementada nesse ponto. Expiracao e falha expressa liberam com atraso de retry, ate tres tentativas; apos isso dead-letter interrompe a stream. Nenhum skip automatico.
- Recibo exige ID e digest coincidindo, lease atual e nao expirado; relogio UTC nao pode regredir. Nao comprova identidade de um consumidor nem executa efeitos de negocio.
- Compare-and-swap por revisao: a gravacao atomica deve rejeitar concorrencia/versao desatualizada; nenhuma entrega e autorizada por simples proposta em memoria. O contrato de persistencia ainda exige implementacao e protecao autentica. Snapshot v1 de stream nao vazia permite serializar/reidratar com chave e revisao lidas independentemente de armazenamento confiavel. Revalida envelope, ordem, estados, tentativas, prazos, revisao reconstruida (enqueue + claim/disposicao) e rejeita truncamento/estado contraditorio antes de qualquer recuperacao. Nao autentica bytes nem protege contra falsificacao completa do armazenamento confiavel. Ausencia da stream implica insercao atomica do primeiro evento, nao checkpoint vazio.
- Sem migracao, banco operacional, codigo arbitrario, servico, API, transporte, alteracao de risco, credenciais, ordens ou ativacao de worker.

## Lacunas abertas
Persistencia transacional na mesma transacao do produtor (a decidir com schema existente), identidade/autorizacao, recibo de consumidor autenticado e transacao inbox/efeito idempotente, armazenamento duravel do estado e revisao, retencao/limpeza aprovada, locks e telemetria, recuperacao/teste de restart SQL, tratamento de dead-letter revisado por humano e homologacao PAPER. Nao confundir ACK de transporte declarado com prova de efeito exatamente uma vez. Sem checkpoint marcado; checklist 30 IDs permanece inalterado.

## Verificacao
- RED inicial: CS0234/CS0246 (contrato ausente), DOTNET_EXIT=1; RAC-Stage20Outbox-RED.log.
- GREEN inicial: Release 26/26 aprovados, 5 novos + 21 regressao, DOTNET_EXIT=0; RAC-Stage20Outbox-GREEN.log.
- RED snapshot: CS0103/CS0246 (Capture/Restore/Snapshot ausentes), DOTNET_EXIT=1; RAC-Stage20Outbox-SNAPSHOT-RED.log.
- GREEN final: Release 27/27 aprovados, 6 novos + 21 regressao, zero falhas/ignorados, 4,0044s, DOTNET_EXIT=0; RAC-Stage20Outbox-FINAL.log. Guard final: CPU 36% e 49%, RAM 9,38/9,44 GiB livres, nenhum testhost antes do build. Sem suite integral concorrente.
- Teste de concorrencia utiliza CAS em memoria; roundtrip JSON reproduz restart estrutural em memoria e rejeita truncamento, revisao antiga, lease ausente, ultrapassagem de head e digest alterado. Nao representa recuperacao de banco nem recibo autentico.

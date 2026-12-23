# Etapa 11.02/11.07 - diagnostico fechado de sintaxe CVM

Base 6fc5be7. Leitura publica unica autorizada anterior, no binario da idempotencia exata 6a94155, resultou em REJECTED/CsvSyntax em 696 ms, exit do teste 1. Todos agregados, timestamps e hashes nulos; flags de listagem e negociacao false. A causa especifica ainda e desconhecida. Nenhuma nova leitura real neste incremento.

## Contrato

O enum interno CvmCsvSyntaxDetail classifica exclusivamente o primeiro ramo de rejeicao deterministico: MissingColumns, ExcessColumns, NoData, UnexpectedQuote, UnterminatedQuote, BareCr, AfterQuote, Tab, AsciiControl, C1Control. O enum legado e a mensagem generica continuam CsvSyntax e Invalid CVM issuer evidence format. O enum secundario e nullable e nao aceita valores fora do enum nem quando a razao principal nao e CsvSyntax. HeaderSchema mantem o comportamento anterior. O smoke acrescenta apenas CsvSyntaxDetail (string do enum fechado ou null) ao relatorio agregado. Nenhuma linha, posicao, coluna, valor, byte, nome, contato, payload, excecao interna, contagem parcial ou hash de artefato rejeitado e retornado.

Nao altera condicoes de aceitacao, quoting/escaping, encoding, limites, deduplicacao, cancelamento, destino do cliente ou origem. Latin-1/semicolons/aspas duplas/CRLF ou LF permanecem a gramatica revisada de fixture; nao se presume dialeto real. Tab e C1 sao subcategorias diagnosticas, nao prova de codificacao, e continuam rejeitados. Dicionario oficial previamente revisado descreve campos, nao comprova gramatica de aspas/codificacao. Sem recuperar ou armazenar CSV real, nao ha como atribuir a falha a uma coluna ou variante. Nao continuar parse depois de sintaxe invalida: limites dos registros e aspas podem estar comprometidos. Para evitar sondagens repetidas, preferir especificacao oficial do dialeto ou fixture sanitizada de origem, sem contato/PII. Uma eventual leitura real exige consentimento novo e pode demonstrar somente a primeira falha, nao homologacao global.

## Evidencia tecnica

- RED: guard CPU 19/16%, RAM 8023928/8026620 KiB, restore local exit0; compilacao falhou CS1061 em CsvSyntaxDetail ausente (esperado), teste exit1. Log stage11-cvm-syntax-diagnosis-red.log.
- GREEN: guard CPU 14/6%, RAM 8773796/8774044 KiB, Release -m:2, testes seriais; 100/101 aprovados, zero falha, 1 skip de smoke real default OFF, exit0, 34.8813s. Doze novos testes (11 cenarios e regressao schema/CSV valido) aprovados, alem de CVM, catalogo e Binance public. Avisos preexistentes CS8620 University e xUnit2031 Archive. Log stage11-cvm-syntax-diagnosis-green.log.
- Artefatos SHA256: RAC.Tests.dll B3530F988ABC43BCE0028CB3268EC463DFBAD8E7B933BA4AE1D43435AFF260CD; RAC.Infrastructure.dll 7F80061323C30762037E786792A31D0BC92B38CAFE830A070AAFAD640AE189EE.
- Revisao: diff mantem predicados de rejeicao e limites exatos, excecao sem dados, projeção agregada restringe chaves JSON, dados sinteticos. Sem ingressao em DB, consulta publica real, mudanca de operacao, deploy, ordem, risco ou push. Etapa 11.02/11.07 ainda parcial.
Regressao main 91f3436: PID10224 .NET Release filtro RacCvm, 75 aprovados/76, 1 opt-in externo ignorado, zero falhas, exit0. Nenhuma nova leitura publica.

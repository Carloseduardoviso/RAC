# Etapa 11.02/11.07 - diagnostico CVM sem detalhes de registros

Base d9dc350. A consulta publica opt-in anterior foi REJECTED (sem motivo especifico nem dados parciais). A causa real nao esta determinada. Este incremento classifica a regra de rejeicao em categorias fixas, sem alterar limites, regras de dados, parser, fonte ou autorizacao. Nenhuma nova leitura real ate autorizacao separada; sem DB, DI, API, Web, operacao financeira ou deploy.

## Proposta

- Enum fechado: HeaderSchema (coluna desconhecida/duplicada/ausente, nao seu nome), CsvSyntax (aspas/controles/cardinalidade), Identity (CNPJ numerico/codigo), Duplicate (identidade/codigo repetidos), Date (data invalida/futura/inconsistente), Status (texto fora do dominio permitido), Limit (bytes/linhas/campo), UnsupportedEncoding (charset/compressao HTTP explicitamente nao suportado; nao presumir encoding apenas a partir de sintaxe), HttpStatus, HttpMetadata, Freshness, Transport, Deadline, Projection e Unknown. Sem valores, numeros de linha, coluna especifica, CNPJ, nomes, headers raw, exception inner/data ou CSV. Erros desconhecidos classificados Unknown sem eco.
- Excecoes internas especializadas derivam de FormatException e InvalidOperationException, mantendo semantica/catches existentes e mensagem constante. Testes existentes verificam tipo base atribuivel (xUnit ThrowsAnyAsync porque ThrowsAsync exige tipo exato) e casos dedicados verificam categoria especifica, mensagem fixa e ausencia de detalhes. Caller cancel preservado, nao contado como deadline. Deadline nao renovado, fonte GET fixa, 4MiB/10 mil linhas/20s e demais regras identicas.
- Smoke opt-in permanece OFF por padrao. Relatorio ganha somente FailureReason textual do enum (nulo se accepted/not run), sem timestamps/hash/contagem quando falha, sem texto de erro arbitrario. Projection para contrato de evidencia malformado; Unknown para excecao nao classificada. Nao usar categoria para afrouxar validacao ou selecionar fallback; nao publicar como API ou usar como prova de mercado B3.
- Testes offline sinteticos RED preparados antes da implementacao, sem CSV real: seis regras de formato, campo excedente, sete regras de metadado, falha de transporte/deadline/cancelamento, projecao segura no smoke (inclui excecoes antigas, nenhum raw ou estado parcial). Regressao reader contratual e default skip. Aguardar slot para RED/GREEN; nao repetir consulta real automaticamente.

Homologacao CVM e 11.02/11.07 pendentes ate evidencia de nova leitura especificamente autorizada, analise segura de motivo e aceite real. Fontes B3/FII, CNPJ alfanumerico e mapeamento ticker/ISIN seguem fora deste incremento.

## Evidencia tecnica offline

- RED: CPU 16/19 RAM 11315628/11178768 KiB, Release -m:2, CS0246/CS0103 enum CvmEvidenceFailureReason ausente, dotnet exit1. Log stage11-cvm-diagnostic-red.log.
- GREEN: CPU 24/20 RAM 10324684/10334148 KiB, Release -m:2, 71/72 aprovados (16 novos diagnosticos, 55 regressoes reader/contrato/catalogo/Binance/broker), 1 skip live intencional, zero falhas, exit0, suite 3.6276s. Unico warning xUnit2031 anterior ArchiveSqlTests. Log stage11-cvm-diagnostic-green.log.
- Revisao: mesmo conjunto de regras do reader, sem mudar formato aceito, tamanho, idade, timeout, fonte ou opt-in; UnsupportedEncoding se limita aos headers declarados, demais motivos nao presumem encoding. Excecoes derivadas com mensagens fixas e enum validado, sem inner/Data, cancelamento caller propagado. Smoke exibe exclusivamente FailureReason fechado e demais agregados ja permitidos; ausencia/erro continuam sem hash/timestamps/contagens. Unknown para falhas genericas, Projection para evidencias incoerentes.
- A leitura real anterior permaneceu REJECTED sem causa determinada. Nenhuma nova leitura foi executada, nenhum registro/CSV/PII foi coletado, nenhum DB/DI/operacao. Nova consulta unica requer autorizacao separada e somente diagnostico agregado. Homologacao CVM segue pendente.

## Consulta diagnostica autorizada - 2026-12-23 09:28 UTC-04

- Worktree 4c569cf limpa, artifact opt-in existente, CPU24/21%, RAM >11M KiB. Uma unica leitura do endpoint oficial fixado, sem retry, PID7096, 858ms; resultado REJECTED, FailureReason=Duplicate, DOTNET_EXIT=1 intencional, consentimento removido. Log stage11-cvm-diagnostic-live-once.log.
- Nenhum valor/linha/PII/CSV persistido ou exposto; contagens, timestamps e hash nulos; ListingVerified=false, TradingAuthorized=false. Duplicidade em CNPJ/codigo detectada; nao prova se registros sao identicos, conflitantes ou colisoes cruzadas. Preservar rejeicao integral e diagnosticar categoria mais especifica sem relaxar criterios. Nenhuma nova leitura autorizada por este registro.

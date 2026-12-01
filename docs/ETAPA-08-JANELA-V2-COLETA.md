# Etapa 08 - janela prospectiva V2 e coleta independente

- V1 preservada: congelamento novembro de 2026, evidencias dezembro de 2026 a maio de 2027.
- V2: congelamento dezembro de 2026, evidencias janeiro a junho de 2027, avaliacao a partir de 1 de julho de 2027 UTC.
- Nenhum congelamento retroativo. Identidade V2 vinculada ao congelamento; identidade V1 preservada.
- Migracao aditiva versiona congelamentos; downgrade bloqueado quando existem registros V2.
- Coletor usa arquivos publicos com checksum SHA256, sem credenciais ou ordens. Ciclos sequenciais de 30 minutos, ate 24 registros e 10 minutos por ciclo. Retoma registros ausentes apos falha.
- IndependentCollectionEnabled desativado por padrao; requer DynamicHistoricalEnabled, QuantitativeMemoryEnabled e IndependentFreezeEnabled. IndependentWindowVersion seleciona V1 ou V2.
- Homologacao isolada com arquivos sinteticos: falha HTTP, retomada, persistencia de duas evidencias e repeticao sem duplicidade. Nao demonstra rentabilidade.
- Auditoria Ana e aprovacao humana usam a janela selecionada. Nenhuma autorizacao de negociacao.
- Pendente: migracao e ativacao operacional autorizadas, congelamento prospectivo real, coleta real, acompanhamento dos seis meses e homologacao coletiva operacional.

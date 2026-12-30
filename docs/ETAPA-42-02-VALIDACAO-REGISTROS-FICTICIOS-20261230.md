# 42.02 - Validacao de registros nos contratos ficticios

RacSyntheticDataRecordValidation interpreta registros JSON ficticios contra versao exata do registry existente, inclusive quando recuperado de snapshot. Distingue campo opcional ausente de valor nulo conhecido, campos declarados e nao declarados, obrigatoriedade, tipos sem coercao, limites de texto, numeros inteiros e decimais, booleanos e datas ISO do calendario. Resultado identifica contrato, versao, digest do registry e achados; nao seleciona schema operacional, nem ativa runtime.

RED: classe ausente CS0234. GREEN: 32/32 testes locais, oito novos de validacao do consumidor, 24 de regressao de contratos, snapshot e grafo. Casos normais de dados ficticios, incluindo leitura de historico, valores opcionais, data bissexta e round-trip do registry.

CI 1144 do commit 9e9f14d3 aprovado integralmente. Novo CI pendente.

Limite: consumidor isolado ficticio; armazenamento operacional, schemas reais, integracao dos consumidores do RAC e homologacao independente pendentes.

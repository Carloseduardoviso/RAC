# 42.02 - Registry versionado de contratos ficticios

RacSyntheticDataContractRegistry integra o comparador existente a um inventario imutavel, ordenado por identidade e versao. Cada historico inicia na versao um, exige continuidade sem duplicidades, preserva declaracoes incompatíveis e registra comparacoes consecutivas. Consulta por identidade e versao exata, ou ultima declaracao, sem ativacao de schema. O digest inclui declaracoes canonicas e comparacoes. O snapshot nao muda se o array original for modificado.

RED: classe ausente CS0246. GREEN: 18/18 testes locais, seis novos de registry e doze de regressao de contratos e grafo. Cobrem consulta, historico, incompatibilidade, digest, continuidade, validacao inicial e imutabilidade.

Limite: registry ficticio em memoria, sem persistencia, API, schema real, consumidores ou homologacao integrada. Nenhuma alteracao de runtime.

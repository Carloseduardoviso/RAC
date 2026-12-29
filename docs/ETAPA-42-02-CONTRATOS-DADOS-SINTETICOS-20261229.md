# 42.02 - Comparacao de contratos de dados sinteticos (29/12/2026)

RacSyntheticDataContractComparison compara declaracoes planas ficticias de versoes consecutivas, na direcao de leitura retrocompativel: novo leitor fechado aceita registros anteriores. Considera campos adicionados/removidos, tipo, obrigatoriedade, nulabilidade e limite de texto.
Alteracoes restritivas sao discriminadas; ampliacoes e campos opcionais sao descritos. Ordenacao canonica e digest vinculam os dois contratos. Sem registro persistente, validacao de payload real, alteracao de API/migracao ou ativacao.

## Evidencia
RED: classe ausente (CS0234/CS0246). GREEN: 23/23 testes aprovados (6 novos, 17 regressao de CSV, scorecard e calendario). Cinco avisos anteriores em suites nao alteradas, sem falhas.

## Limite
Comparador declaratorio isolado validado. Registry versionado integrado, schemas reais, compatibilidade de consumidores e homologacao integral nao demonstrados; ID parcial.

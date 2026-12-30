# Consulta e comparacao de snapshots documentais ficticios

O repositorio local oferece consulta explicita de um snapshot pela identidade canonica. A selecao combina topico, versao, fonte e somente grupos conflitantes. O filtro de fonte retorna o grupo completo, preservando valores concorrentes e todas as fontes da revisao; nao converte uma divergencia em valor unico. Identidade inexistente nao seleciona outro arquivo.

A comparacao somente leitura de dois snapshots identifica IDs acrescentados, ausentes, alterados e grupos que passaram a ter conflito. A propriedade de extensao sem alteracao exige que nenhum registro anterior tenha sido removido ou alterado; identidades iguais nao produzem diferencas. Nao escolhe uma versao como verdadeira nem realiza fusao ou exclusao.

RED: tipo de consulta ainda inexistente; compilacao falhou. GREEN: 105/105 testes .NET direcionados, seis novos e 99 de regressao; zero ignorados e cinco avisos preexistentes. Ensaios em repositorio descartavel verificaram filtros, preservacao de conflitos, comparacao de versoes, diferencas e ausencia de mudancas nos bytes armazenados.

Limites: somente arquivos de exemplo, sem consulta a documentos reais, indexacao Brain, integracao operacional, compartilhamento, validacao independente ou implantacao.

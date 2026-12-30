# 21.26 e 21.27 - integracao de calendario e exportacao executiva

RacSyntheticExecutiveReportSeries compoe diretamente RacExecutiveReportPeriods e RacSyntheticExecutiveReport. Seleciona janelas fechadas pelas cinco cadencias, com recorte explicito, uma carteira e ambiente ficticios. Agrupa observacoes por janela, usa o validador/exportador existente em cada uma e concatena as linhas cronologicamente com um unico cabecalho. Se uma janela tiver ausencia, desconhecimento, conflito ou falta de conciliacao declarada, nao retorna nenhum CSV da serie; conserva apenas os resultados documentais por janela e digest. Rejeita observacao de periodo ou escopo diferente. Limite de 10.000 observacoes e guardas existentes por janela.

## Evidencia
RED CS0246 por componente ausente; GREEN 17/17 testes aprovados, 5 novos e 12 regressoes de calendario e CSV, zero falhas ou ignorados. Janeiro/fevereiro bissexto, unica linha de cabecalho e zero conhecido, omissao/desconhecido numa janela, conflito, misturas de escopo, identidade e ordem deterministicas. Nenhuma fonte externa, servidor, conta, mensagem, agenda ou ordem financeira.

## Limite
Composicao real entre componentes locais com fixtures ficticias; ainda nao comprova integracao API/Web, PDF/Excel, preferencias, dados operacionais reconciliados ou homologacao integral. Ambos os requisitos permanecem com evidencia tecnica parcial.

# Lote de cinco - recuperacao de relatorios de componentes existentes

29/12/2026 - Cinco ensaios novos com saidas JSON produzidas por componentes RAC existentes, em diretorios temporarios isolados; nenhuma API, SQL, ordem ou implantacao.

| ID | Componente | Prova do ensaio |
|---|---|---|
| 11.18 | RacSyntheticExposureReport | Recupera a exposicao ficticia original e preserva outra conta |
| 12.20 | RacCorrelationIntelligence | Recupera relatorio de correlacao historica e preserva outro relatorio |
| 14.25 | RacFxCashExposurePlanning | Recupera relatorio cambial ficticio e preserva outra conta |
| 20.30 | RacSyntheticArchiveCategorySummary | Recupera relatorio do inventario e preserva outra categoria |
| 21.30 | RacSyntheticRegulatoryNoticeInventory | Recupera relatorio de avisos ficticios e preserva outra fonte |

Cada teste serializa a saida real da biblioteca, guarda copia em arquivo temporario, comprova hash alterado apos revisao ficticia, restaura os bytes originais, confirma igualdade de hash e reprodutibilidade. Verifica preservacao do relatorio separado.
41/41 testes aprovados (5 novos, 36 regressoes), nenhuma falha/ignorado; Release. Suite global nao executada.

## Limite
Prova parcial de preparacao da recuperacao de artefatos de relatorio; nao restaura binarios, configuracoes ou estado operacional, nem demonstra monitoramento, autorizacao, gate de classe/conta/mercado/estrategia, aceite independente ou ativacao. Nao executar ordens ou alterar permissoes. Todos os gates originais continuam pendentes.

# Etapas 17 a 21 - Ensaios entre componentes consultivos

29/12/2026 - Cinco novos casos usam saidas de bibliotecas existentes como entradas declaradas do exportador CSV, com hashes e periodos explicitos. Execucao em worktree isolada.

| ID | Componentes e evidencia |
|---|---|
| 17.29 | Cadastro ficticio e revisao das referencias da carteira ativa, exportacao de contagens |
| 18.29 | Exposicao por conta e cobertura documental de referencias fiscais ficticias, exportacao de contagens |
| 19.29 | Inventario de metadados de modelos e revisoes documentais, sem executar modelos |
| 20.29 | Inventario de arquivo e revisao de retencao protegida, sem excluir registros |
| 21.29 | Janela mensal encerrada, inventario de avisos ficticios e CSV com periodo comum |

Cada ensaio valida duas metricas oriundas de relatorios reais das bibliotecas em memoria, preserva digest e peita ausencia de metrica (CSV indisponivel). A ordem das observacoes nao altera o fingerprint. Nenhuma entrega externa.
62/62 testes aprovados (5 novos, 57 regressoes), nenhuma falha/ignorado, Release; suite global nao executada.

## Limite
Composicao local de saidas consultivas no teste, nao fluxo integrado do runtime PAPER; os gates de seguranca, autorizacao, calibracao, custos reais, liquidacao, operacao, falhas, revisao independente e homologacao integral ainda nao comprovados. Os digests nao autenticam origem. Checklists e estados de homologacao preservados.

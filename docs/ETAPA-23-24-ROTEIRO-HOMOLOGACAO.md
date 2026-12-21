# Etapa 23.24 - Roteiro de homologacao independente

Estado: PREPARADO, NAO EXECUTADO. Nenhuma autorizacao financeira.

## Precondicoes
- Nomear autoridade independente, custodiante e operador de laboratorio distintos.
- Registrar revisao Git, escopo, ambiente descartavel, backup e janela autorizada.
- Usar somente dados sinteticos e chaves efemeras; manter flags operacionais desativadas.
- Segregar armazenamento, chaves privadas e distribuicao de pins por canal autenticado.
- Definir validade, rotacao, revogacao, RTO e RPO antes do ensaio.

## Matriz de aceite
| Caso | Procedimento em laboratorio | Resultado esperado |
|---|---|---|
| H01 | Verificar snapshot e manifesto com ancora independente | Verificacao valida, sem autorizacao financeira |
| H02 | Rotacionar chave e distribuir novo pin | Novo manifesto aceito; rollback rejeitado |
| H03 | Revogar chave e atualizar ancora | Chave revogada rejeitada |
| H04 | Interromper gravacao em ambiente descartavel | Recuperacao consistente ou bloqueio seguro |
| H05 | Simular perda de marcador e divergencia de checkpoint | Bloqueio e preservacao das evidencias |
| H06 | Testar perda de energia em equipamento exclusivo autorizado | Recuperacao ou bloqueio seguro; medir RTO/RPO |
| H07 | Restaurar backup em ambiente segregado | Comparacao com ancora independente; sem rollback silencioso |

## Registro obrigatorio por caso
Identificador, revisao Git, ambiente, UTC inicial/final, hashes de evidencias,
checkpoint anterior/posterior, resultado observado, RTO/RPO quando aplicavel,
responsaveis, desvios e decisao humana. Nunca registrar chaves privadas.

## Limites
H06 exige autorizacao presencial e equipamento descartavel; nao interromper
o host de desenvolvimento nem servicos compartilhados. Evidencia automatizada
nao substitui aceite independente. Todos os casos permanecem NAO EXECUTADOS
neste roteiro. Homologado=false ate decisao independente documentada.

## Evidencia automatizada - 21/12/2026

Revisao afdced7c12735fe28630be3560e5d211c4abf96e: 127/127 testes aprovados, zero falhas e ignorados, TEST_EXIT=0. Oito projetos compilados em worktree isolada; 50,88 s totais. Relatorio local acceptance-2324.trx, SHA256: B989007527D2B86D9A6E97422542687F78F9F76099F771AC4C848A30F19B0507. Filtro ResearchAbstention ou ResearchCustody. Evidencia de regressao, nao execucao formal dos casos H01-H07 nem aceite independente.

## H07 - regressao de restauracao (21/12/2026)
Teste Restored_custody_backup_requires_external_floor_and_preserves_head: 1/1 aprovado, TEST_EXIT=0, 27,65 s totais, base 11c86705. Copia de arquivos sinteticos, preservacao do head e checkpoint, rejeicao de backup antigo por ancora externa e ausencia de autorizacao financeira. Nao equivale a restauracao integral nem aceite independente.

## H06 - preparacao do ensaio fisico
Estado: NAO EXECUTADO. Usar equipamento descartavel autorizado, sem conexao a corretora ou servicos compartilhados. Registrar revisao, tipo de armazenamento, politica de cache, backup e ancora externa antes do ensaio. Definir limites RTO/RPO com o custodiante antes da interrupcao. Apos religamento, medir tempo ate leitura autenticada ou bloqueio seguro; comparar checkpoint e head com ancora externa, preservar evidencias e registrar perdas. Qualquer divergencia impede aceite. A simulacao de excecao dos testes H04/H05 nao comprova durabilidade fisica. Nao interromper DESKTOP-MI73RHO.

## Regressao integrada apos H07 - 21/12/2026
Revisao d6ac4633cd3ec23f83b8858e56f43ba9aa3283e7: 128/128 aprovados, zero falhas e ignorados, TEST_EXIT=0, 37,24 s. TRX SHA256: 127568F9151D5ACC82AF2E80E7718166C2D8412DB1184F14020C132D526167DB. Seis de sete cenarios possuem evidencias automatizadas relacionadas; H06 fisico e aceite independente permanecem pendentes. Nenhuma autorizacao financeira.

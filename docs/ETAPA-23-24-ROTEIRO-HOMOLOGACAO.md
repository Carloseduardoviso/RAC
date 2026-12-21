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

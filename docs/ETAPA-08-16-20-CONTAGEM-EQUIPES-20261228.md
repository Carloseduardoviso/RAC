# 08.16.20 - Contagem de equipes no organograma e escritorio

Data: 2026-12-28. Base isolada 61328a4.

## Entrega
O renderizador compartilhado de cadastro organizacional agora exibe a
quantidade de subordinados diretos e de descendentes, derivados do mesmo
snapshot declarado, no painel administrativo e no escritorio. A soma e
iterativa, de baixo para cima, sem consultas adicionais e sem modificar
cadastro, relacoes, permissoes, transporte ou configuracao.

## Evidencias
- Baseline: 2/2 testes DOM existentes, exit 0.
- RED: 0/2 novos (contagens ausentes no modelo e na apresentacao), exit 1.
- GREEN: 4/4 no recorte DOM (2 novos + 2 existentes), exit 0.
- Suite do renderizador compartilhado: **7/7** (2 novos e 5 existentes),
  exit 0. Sintaxe Node validada. Fixtures locais em memoria, sem rede.
- Casos novos: transferencia e reversao em grafo ficticio; contagens
  diretas e totais coerentes em dois destinos usando o renderizador comum.
  A contagem inclui os membros presentes no cadastro, nao desempenho,
  capacidade, qualificacao nem autoridade.

## Limites
Este incremento complementa o ensaio SQL de transferencia/reversao ja
documentado (53/53). Nao executa transferencia real, teste de navegador
integrado ou nova homologacao SQL; nao comprova sincronizacao operacional,
aceites independentes ou execucao autorizada. 08.16.20 permanece parcial.
Nenhuma operacao financeira, deployment, autorizacao ou migration real.

# 08.16.13 - Distribuicao de cargos declarados no cadastro

Data: 2026-12-28. Base b4c90ee.

## Entrega
O renderizador compartilhado de organograma/painel e escritorio
agora calcula, por cargo exato declarado no snapshot, total de
membros, estado cadastral ACTIVE e PENDING_HOMOLOGATION.
Aceita cargos dinamicos ja presentes no cadastro sem lista fixa
de funcoes. Atualiza os totais ao receber novo snapshot.
Nenhuma consulta adicional, escrita, alteracao de cargo ou
permissao. ACTIVE e estado do cadastro, nao prova executor,
competencia, certificacao ou autoridade.

## Evidencias
- Baseline 4/4 DOM, exit 0. RED 0/2 novos, campos ausentes, exit 1.
- GREEN suite do renderizador compartilhado **9/9** (2 novos,
  7 regressoes), exit 0; sintaxe Node validada.
- Fixtures: cargo dinamico com membro ACTIVE e pendente;
  distribuicao independente dos demais cargos, atualizacao do
  mesmo membro em nova leitura.
- Evidencia anterior localizada: [competencia de lideranca configurada](ETAPA-08-16-13-15-COMPETENCIA-LIDERANCA.md)
  (22/22 em ensaio anterior), [organograma snapshot](ETAPA-08-16-10-ORGANOGRAMA-SNAPSHOT.md)
  e [transferencia SQL](ETAPA-08-16-20-TRANSFERENCIA-ENSAIO-SQL.md).
  Resultados sobrepostos nao somar. Nenhum novo teste SQL ou
  aceite operacional nesta entrega.

## Limites
Complementa o cadastro persistente e hierarquia ja implementados.
Alteracoes autorizadas de cargos/competencias e supervisores,
formacao/certificacao autentica, execucao e aceite independente
continuam pendentes. 08.16.13 parcial; sem deploy ou ordem real.

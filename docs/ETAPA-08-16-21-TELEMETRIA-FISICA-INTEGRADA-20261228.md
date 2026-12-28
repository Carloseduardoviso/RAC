# 08.16.21 - Integracao de telemetria fisica e fila em isolamento

Data: 2026-12-28. Base 277f7b3.

## Implementacao
RacOperationalResourceReader.ReadHistoryAsync usa o leitor ja existente
para compor observacoes reais do host e leituras da fila, em janela manual
de 2 a 12 amostras, espacamento 100 ms a 5 s e prazo total de 90 s.
Preserva timestamps individuais e observacoes usadas no resumo
RacResourceHistorySummary. Rejeita timestamps repetidos/regressivos em
cada fonte, fora da janela, fontes divergentes ou valores invalidos;
cancelamento interrompe novas leituras. Nao cria scheduler, fila,
persistencia ou mudanca de politica; o resumo continua consultivo.

## Evidencias
- Releitura agregada fisica do Windows preexistente, 1/1, CPU 7,55%,
  RAM 51,33%, volume 54,20% ocupado. Amostra pontual anterior ao build.
- RED: CS1061 por ReadHistoryAsync inexistente, exit 1.
- GREEN inicial Release: 64/64 (3 novos), exit 0. RED adicional:
  timestamp repetido contou duas vezes, teste 0/1, exit 1.
- GREEN final Release: **65/65** (4 novos, 61 regressoes), exit 0,
  zero falhas/ignorados, cinco avisos preexistentes. Suite global nao
  reexecutada. Execucao inclui coleta, calculo de historico, politicas
  de capacidade, orcamento, janela, leitor fisico e fila SQL.
- Ensaio final real: 3 amostras nativas do Windows, medias aritmeticas
  CPU 19,79%, RAM 53,77%, volume 53,34% ocupado; fila SQL LocalDB GUID
  exclusivamente ficticia, 3 leituras. GPU/VRAM sem fonte: desconhecidas.
- Politica preexistente, limites declarados de fixture, GPU requerida:
  EVIDENCE_INCOMPLETE e zero candidatos; nenhuma autorizacao de
  execucao ou negociacao. Cadastro, tarefas e ordens preservados.
  LocalDB descartado, contagem final 0 nos prefixos HISTORY e QUEUE.

## Limites
Integra a fonte fisica real ao historico em ensaio controlado e valida
a resposta consultiva da politica. Nao prova fila/limites operacionais,
GPU/VRAM, quotas de Docker, medicao energetica, serie persistida,
monitor runtime, acionamento de controles ou homologacao independente.
A etapa segue parcial; nao foi implantado ou acionado controle real.
Sem mudanca de orcamento, suspensao, migration operacional ou ordem real.

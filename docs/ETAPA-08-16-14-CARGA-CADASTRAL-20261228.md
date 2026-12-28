# 08.16.14 - Carga declarada por membro e equipe direta

Data: 2026-12-28. Base 9b2722d.

## Entrega
O renderizador compartilhado do cadastro passa a mostrar as tarefas
Pending e Running atribuidas a cada membro e a soma dos membros
diretamente subordinados, com base no mesmo snapshot existente.
Completed e Failed nao integram a contagem em aberto. Estado
desconhecido invalida apenas a contagem dependente, exibindo
Indisponivel, sem converter em zero. Nao soma descendentes indiretos,
nao interpreta reserva como custo ou capacidade e nao atribui
roteamento ao lider. Nenhuma nova consulta, fila, escrita ou decisao.

## Evidencias
- RED 0/2 novos, contagens ausentes, exit 1.
- GREEN suite compartilhada **11/11** (2 novos, inclui os 9 do lote
  anterior), exit 0; sintaxe Node validada.
- Fixtures: Pending/Running, terminal, equipe direta sem dupla soma,
  estado desconhecido e ausencia de tarefas. Nenhum SQL operacional.
- Evidencia anterior localizada em [demanda de lideranca](ETAPA-08-16-14-DEMANDA-LIDERANCA.md)
  (32/32 leitura, 6/6 arquivo SQL em lotes historicos) e
  [demanda sustentada por escopo](ETAPA-08-16-21-DEMANDA-SUSTENTADA-ESCOPO.md).
  Nao somar denominadores sobrepostos. Nenhum novo teste integrado SQL.

## Limites
Contagem consultiva nao prova sobrecarga, custo-beneficio, capacidade,
qualidade, reputacao nem necessidade de contratacao. A fila e
homologacao operacional continuam adiadas conforme orientacao do
proprietario; nao houve tentativa de consultar fila real.
08.16.14 parcial; sem ativacao, deploy ou operacao financeira real.

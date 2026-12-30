# Correção de concorrência na captura de tarefas SQL (CI #1169)

O log fornecido pelo usuario do CI #1169 confirmou um SqlException 1205 (deadlock) em RacAgentTaskStore.ClaimAsync durante ConcurrentClaimsAndExpiredLeaseRecovery. A auditoria documental passou; 3616 testes passaram, 16 opt-in foram ignorados e um falhou.

A correção aplica retentativa limitada apenas para o erro de deadlock, reutilizando a política existente de atraso progressivo com jitter e cancelamento, com contexto novo por tentativa. SQL Server escolhe a vítima e desfaz a transação; nenhuma retentativa para erro ambíguo ou mudança de política. A verificação do especialista e a concorrência otimista continuam iguais; conflito de atualização permanece sem captura. Não modifica ordens, permissões ou autoridade.

Ensaio novo em LocalDB descartavel: três rodadas de doze capturas concorrentes, única captura por tarefa, três leases distintos, uma tentativa contabilizada por tarefa, nenhuma mensagem ou ordem. Regressão direcionada 7/7, incluindo teste original de CI, mais dois retestes 2/2 das duas provas concorrentes (11 execuções aprovadas, 1 teste novo), zero falhas/ignorados, cinco avisos preexistentes. Consulta posterior: zero bancos descartáveis dos dois prefixos de teste restantes. A falha foi observada no CI, não reproduzida localmente antes da correção; retentativa não garante ausência de deadlocks.

Sem deploy, migrations operacionais, operação financeira, ativação de agente ou homologação integral; CI remoto da correção pendente.
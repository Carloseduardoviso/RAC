# Etapa 13.21 — Composição isolada do diagnóstico SQL da fila local

Base RED: f21e0c3361025828dc4f644f49a4865a9316ccab.
Base GREEN: 49ad40b1f8c6f5916cf5e81d11e70e278878ccf4.
Continuação da evidência ETAPA-13-21-CHECKLIST-QUEUE-READER-ISOLADO.md.
A composição havia sido preparada em checkout isolado e foi revalidada sem
alterar o projeto operacional.

## Escopo e limites

- A rota existente GET literal /api/admin/local-checklist-queue/status
  conserva o gate, autenticação RacWalletOwner, CSRF, no-store e contrato.
- Registrar somente o leitor SQL read-only se **ambos** os valores exatos
  lowercase "true" estiverem presentes no startup do processo.
  As chaves QueueDiagnostic:Enabled e QueueDiagnostic:SqlReaderEnabled
  permanecem ausentes/desativadas na configuração operacional; a prova
  usa somente configuração em memória da fixture. Um valor ausente,
  inválido, false, uppercase, ou reload/revogação não registra/permite
  o leitor SQL. Não resolve contexto com a mera criação do contêiner
  de DI. Retomar valor true após revogar não reativa gate no processo.
- Reutiliza o reader já testado, consulta SQL global de metadados ativos
  limitada, sessão real vinculada no mesmo snapshot serializável, sem
  hashes de pedido, usuários, leases privados, prompt ou conteúdo.
- Sem alterações de grants, ACL, identidade SQL, banco operacional,
  configuração, worker, executor, model/provider, modelo, IA, rede
  externa, fila real, dispatch, autorização financeira ou implantação.

## Evidência TDD

RED (nova reprodução em worktree test-only da base f21e0c3, teste original
preservado): 8 testes; 6 controles aprovados e 2 falhas esperadas.
Com dois valores "true" faltou registro do reader (esperado true, obtido
false); GET com cookie protegido válido e LocalDB GUID retornou 503 em vez
de 200. VSTest 16,1870s, exit1. Build Release cache-only de oito projetos,
0 erros, cinco avisos preexistentes. Guard inicial ACTION_PRESENT (nenhuma
execução); única espera natural25s, CPU3/33/18%, RAM livre
10496832/10505724/10546772 KiB, ACTION0 e seis candidatos estáveis.
Prefixo RAC_LOCAL_QUEUE_DIAG_TEST_ antes/depois=0.

GREEN: 34/34 aprovados (8 novos e 26 regressões reader, HTTP e writer),
zero falhas/ignorados, VSTest37,8864s, exit0; Release 0 erros e cinco
avisos preexistentes; restore cache local de oito projetos, m:1,
no-restore, node reuse/shared compilation desativados. Guard CPU16/14/4%,
RAM livre10601048/10583352/10549808 KiB, ACTION0, seis candidatos estáveis.
Dois prefixos GUID RAC_LOCAL_QUEUE_DIAG_TEST_ e RAC_LOCAL_CHECKLIST_TEST_
contagem conjunta antes/depois=0.

O ensaio real em loopback usa ticket/cookie protegido de sessão fictícia
persistida, banco LocalDB GUID, DI da implementação concreta. GET autorizado
retornou 1 pending, 2 running (1 expirado), capacidade100 e remaining97.
Somente GLOBAL_ACTIVE_METADATA, dez campos, sem dados privados;
dispatchAuthorized, executionAuthorized e tradingAuthorized=false.
Sem CSRF = 403, sem cookie ou sessão revogada = 401, sem ler fila.
Revogar o gate durante SELECT = 503 sem corpo, não reativa restaurando
o valor; nenhum comando de mutação e rowversions preservadas.
Sete cenários de registro DI verificaram as duas opções exatas e ausência
de contexto SQL quando apenas se resolve o reader.

Validação executável isolada da composição fonte/DI/HTTP/SQL, **não**
homologação operacional da etapa 13.21. Identidade SQL dedicada,
ACL/grants mínimos, backup/restore, custódia, direitos de fontes,
monitoramento e aceitação independente continuam pendentes; não houve
ativação de diagnóstico no runtime operacional, consumo da fila,
inferência ou autorização operacional. Suite global não executada.

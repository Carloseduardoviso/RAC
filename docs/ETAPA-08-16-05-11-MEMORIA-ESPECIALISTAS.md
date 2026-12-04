# RAC — 08.16.05.11 Integração das memórias com os especialistas

## Escopo implementado
- Os seis executores de tarefas (Daniel, Gabriel, Rafael, Samuel, Miguel e Lucas) podem receber uma leitura individual opcional e somente de metadados de mensagens e tarefas.
- O adaptador `RacSpecialistExecutorMemoryAccess` associa a instância real do executor ao ID fixo e à competência declarada em `RacOrganization.Specialists`; não aceita que o executor selecione arbitrariamente outro ID.
- `RacIndividualMemoryReader.ReadActiveExecutorSnapshotAsync` exige a identidade exata, estado `ACTIVE` e função correspondente, usando leitura transacional do SQL com filtros por remetente/destinatário e responsável/especialista.
- Quando habilitada, a leitura ocorre antes de `RacAgentTaskStore.ClaimAsync`: falha de autorização ou leitura aborta a execução antes de assumir a tarefa, consultar provedores externos ou publicar relatórios.
- `Specialists:{Daniel|Gabriel|Rafael|Samuel|Miguel|Lucas}:IndividualMemoryEnabled` habilita cada integração separadamente. O valor padrão é `false`; a implantação não ativa essas chaves.
- A integração não concede ordens reais ou Testnet, nem acesso a conteúdo de mensagens de outros membros. Não há novo endpoint externo, migração ou credencial.

## Homologação automatizada
- `RacSpecialistExecutorMemorySqlTests`: seis cenários em bancos SQL LocalDB descartáveis, um para cada especialista.
- Verifica bloqueio para `REGISTERED`, papel incorreto e `PAUSED` antes de assumir tarefas; identidade exata da instância; consulta somente à própria mensagem/tarefa; reconstrução do leitor e executor; e ausência de alterações de ordens.
- A execução operacional dos especialistas com as chaves habilitadas fica pendente de homologação controlada, sem ligar essas funções na implantação regular.

## Validação e entrega
- Testes direcionados: 6 aprovados, nenhuma falha.
- Regressão completa: **878 aprovados, 0 falhas, 6 ignorados; 884 testes**, execução bem-sucedida.
- Deploy da API Release no Docker `rac-isolated` concluído; somente o contêiner `rac-isolated-api-1` foi recriado, após criar a imagem de retorno `rac-isolated-api:pre-specialist-memory-20261203`.
- Os nove contêineres estão em execução, API/Web/SQL saudáveis; `/api/health` retornou HTTP 200 pelo proxy HTTPS.
- SQL operacional consultado apenas para leitura: Ana, Rebeca, Carlos e os seis especialistas em `REGISTERED`, 0 credenciais não revogadas, 4 ordens preexistentes, 0 ordens Testnet, execução Testnet desativada.
- Publicação operacional: nenhum especialista foi ativado e nenhuma chave `IndividualMemoryEnabled` foi alterada. Não houve migração ou alteração direta de dados.

# 13.02 - historico SQL de rascunhos locais, sem ativacao

Base b53b3ba. A consulta anterior permite visualizar a configuracao declarada;
este incremento estabelece uma trilha persistente separada, ainda nao
conectada a API/Web nem a execucao de modelos.

- Uma cadeia por proprietario: CREATE, REPLACE (snapshot integral), ARCHIVE
  (tombstone sem apagar), CREATE posterior. CAS de revisao esperada.
- Idempotencia por RequestId por proprietario e hash canonico do pedido
  integral (ordenacao ordinal, revisao, operacao, identificadores, snapshot
  e vinculacao ao endpoint). Repeticao exata devolve o recibo original;
  mesmo ID com outro conteudo ou revisao obsoleta bloqueia.
- Identidade RacSession administrativa exata, conta habilitada/nome/papel
  revalidados no SQL sob transacao Serializable e lock por proprietario.
  Nao autentica sessao por si: futuro controller deve usar politica owner,
  sessao, CSRF, limites e validacao da configuracao atual.
- Maximo 256 revisoes, 16 modelos por snapshot, 8192 caracteres JSON,
  100 entradas por pagina; tags/pins validados pela mesma regra pura
  do gateway, tarefa ANA_CHECKLIST e limites declarativos existentes.
  Rascunho pode conter modelos inelegiveis; nao seleciona ou ativa nenhum.
- O endpoint e exclusivamente entrada interna a ser fornecida da
  configuracao autorizada pelo futuro controller, nao input do navegador.
  Validacao canonica loopback; armazena apenas vinculacao hash, nao URI.
- Os pins sao conteudo interno da trilha, nunca projetados no recibo
  ou historico; ToString da declaracao os omite. Leitura valida canonizacao
  e digest antes da projecao. Hash nao prova custodia ou assinatura.
  A futura adocao exige logging sem dados sensiveis, sem corpo privado,
  preservacao/retencao e grants de menor privilegio aprovados.
- Migration aditiva 20261223160000_LocalModelDraftRevision, rac_ai
  (fora do esquema rac com DML de rac_runtime), indices unicos por
  proprietario/revisao e proprietario/request, CHECK de limites e trigger
  append-only. Down recusa qualquer registro sob TABLOCKX/HOLDLOCK.
  Identidade auditada permanece mesmo se a conta for excluida; nenhum
  FK com exclusao em cascata e nenhum grant criado.
- Nenhuma instalacao, modelo real, configuracao, endpoint externo,
  API paga, migracao operacional, registro DI, execucao ou ordem.

## Evidencia isolada

RED PID10152: restore cache e CS0246 esperado (tipo ausente), exit 1.
GREEN PID15276: Release .NET10, quatro suites SQL em LocalDB descartavel,
19 s, rollback protegido; 125 testes HTTP/gateway/advisory/arquitetura,
3 s; zero falhas/ignorados, exit 0, total 55,71 s.
PID23768: contagem prefixo RAC_LOCAL_MODEL_DRAFT_ descartavel = 0.
Sem migracao operacional ou acesso a credenciais reais. O inventario,
administracao Web autenticada da trilha, vinculo a endpoint especificamente
autorizado, grants auditados, licencas, medicoes e homologacao permanecem
pendentes. Nao marcar 13.02 integralmente concluida por este incremento.

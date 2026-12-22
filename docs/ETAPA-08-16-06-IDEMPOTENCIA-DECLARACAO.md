# Etapa 08.16.06 - integridade de idempotencia da declaracao

Base 620a8bbd96e966bc207b342ddb35de8ebb4618bb. RacOrganizationTrainingAssessmentStore localiza declaracao existente por AssessmentSha256, compara EvidenceJson, AssessmentStatus e SubmittedById, mas nao confirma MemberId, PlanId, VerificationStatus e cronologia de RecordedUtc. A mesma chave/envelope com metadata desencontrada pode retornar recibo Created=false apesar de conflito. O trigger append-only impede UPDATE/DELETE, nao INSERT malformado. Esta e uma lacuna de consistencia, nao prova de invasao da base real.

## Correcao implementada

Reutilizar RacOrganizationTrainingDeclarationIntegrity.Inspect(plan,existing,now) alem das comparacoes canonicas existentes para assegurar membro/plano/ator/status/verificacao/digest e cronologia (observacao <= registro <= leitura da repeticao). Nao exigir RecordedUtc igual ao relogio da segunda chamada: a repeticao valida posterior deve retornar a declaracao original sem alteracao. Limitar EvidenceJson recuperado do banco com DATALENGTH antes de materializar, como no leitor de sucessao. Retornar conflito generico se a linha existente nao e coerente; nao sobrescrever/excluir registros nem devolver conteudo.

Preservar SHA e formato V1, permissao original Administrador/RiskReviewer, verificacao de conta ativa, applock, transacao serializavel e flags false. Nao comprova autenticidade, autoria historica, validade independente da prova ou treinamento; RecordedUtc nao faz parte do SHA V1. Nenhum schema, migration operacional, API, Program, risco, agente, credencial, memoria real, ordem, deploy ou push.

## Aceite e evidencias

Teste SQL escrito antes da correcao: LocalDB descartavel aleatorio, duas identidades registradas sem ativacao, revisor ficticio, repeticao valida posterior preserva hash e instante originais. Quatro INSERTs isolados com envelope e hash canonicos, mas metadados incorretos (outro membro, outro plano, registro futuro, registro anterior a observacao), devem ser rejeitados com conflito generico e sem mudar contagens/estados/ordens. A prova valida continua declarada/unverified. Regressoes do store original e integridade compartilhada planejadas separadamente.

- RED Release -m:2: 0/1, falha comportamental comprovada em Assert.Throws sem excecao para primeiro INSERT conflitante (MemberId diferente), DOTNET_EXIT=1, tempo 25,5535 s. Guard CPU40/10%, RAM11,07/11,17 GiB. Retry legitimo anterior preservou o registro.
- GREEN Release -m:2: 7/7 aprovados (1 SQL novo e 6 regressoes puras de integridade/politica), zero falhas/ignorados, DOTNET_EXIT=0, 16,1064 s. Guard CPU26/49%, RAM10,08/10,27 GiB.
- Regressao SQL original serial separada: 1/1 aprovada, DOTNET_EXIT=0, 10,0484 s; guard CPU37/23%, RAM10,47/10,85 GiB. Total GREEN 8/8.
- Quatro metadata conflitantes rejeitadas (member, plan, recorded futuro, recorded anterior a observacao) mesmo com JSON/hash coerentes; repeticao posterior correta idempotente sem sobrescrever registro/contagens. Limite de leitura no SQL DATALENGTH <=64.000 bytes, digest exato, verificador estrutural atual reutilizado; nenhum novo hash ou mudanca de formato. Nao declara autenticidade.
- Logs stage08-training-idempotency-red-20261222.log, stage08-training-idempotency-green-20261222.log, stage08-training-idempotency-regression-20261222.log.
- Alteracao somente no store, teste novo e doc. Bancos descartaveis, sem schema, migrations operacionais, autoridade, credencial, risco, memoria real, ordem, deploy ou push. Suite global nao executada nesta worktree; nenhuma homologacao operacional ou subetapa integral concluida.

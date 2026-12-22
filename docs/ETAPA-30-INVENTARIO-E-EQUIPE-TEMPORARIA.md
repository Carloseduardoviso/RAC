# Etapa 30 — organizacao avancada: inventario e equipe temporaria consultiva

Base 7e67613. Fonte: ETAPA-24-43-PLANO-DIRETOR.md e RAC-MASTER-INVENTARIO.md. Convergencia 08.16/16/19/22, adicionalmente 17/18. Nenhum item integral homologado por esta entrega.

| ID | Cobertura real encontrada | Lacuna / criterio de aceite futuro |
|---|---|---|
|30.01|RacOrganizationHiringPolicy/Review/HumanApprovalPreflight, TrainingPolicy/Exercise, RacCompetencyCertification|Executar treinamento e certificacao pratica isolada com identidade, evidencia de sandbox e provas de aprovacao/validade; nao contratar automaticamente. Dep.:08.16,16,19.|
|30.02|RacLeadershipPerformance/Policy, TransferPolicy, DrainPolicy, SuccessionPolicy, Hierarchy|Revisao independente, evidencias de continuidade, sem elevar privilegios; persistencia e aceite de rollback. Dep.:08.16,16,19.|
|30.03|RacDepartmentPolicy (criar/mesclar/desativar), RacOrganizationHierarchy e comunicacao hierarquica; falta equipe temporaria|Incremento: proposta consultiva de equipe com janela finita, patrocinadores existentes, auditor distinto, disponibilidade declarada e conflito de calendario verificavel. Falta fonte operacional autenticada, aprovacao e fluxo de revisao/resolucao segregado. Dep.:08.16,16,17.|
|30.04|RacLeadershipPerformance, OrganizationDemand/CapacityPolicy e OperationalWorkPlanner|Consolidar indicadores departamentais, atribuicao e custo com evidencias e limites de orcamento aprovados; planejamento real requer dados e aceite separados. Dep.:17,19,22.|
|30.05|RacOrganization.All, TrainingPolicy, CompetencyCertification e matriz 08.16|Catalogo unificado com proveniencia, validade/revogacao, ferramentas homologadas e consulta autorizada; nao conceder permissao implicitamente. Dep.:08.16,16,18,19.|
|30.06|Testes e evidencias tecnicas dos componentes anteriores|Inventario por ID, estimativas e responsaveis sujeitos a revisao da coordenacao; homologacao integrada isolada, rollback e autorizacao explicita; sem ativacao. |

## Desenho e testes previstos (30.03)

Nao criar outro cadastro ou scheduler: reutilizar DepartmentPolicy, OrganizationHierarchy, estado REGISTERED e papeis do RAC para validar snapshot declarado. RacTemporaryTeamPlanning inspeciona uma proposta finita (max 14 dias), exclusivamente RESEARCH_ISOLATED, objetivo vinculado a digest, membros e patrocinadores hierarquicos, departamento ativo/competencia, unidades de capacidade declaradas e agenda com frescor e completude declarados. Lideranca, risco, auditoria, saude de exchange, agentes PAPER e papeis desconhecidos nao sao trabalhadores opcionais. Auditor registrado, fora da equipe e dos patrocinadores, pode ser indicado para revisao; nenhuma revisao e executada. Disponibilidade ausente, condicao nao registrada, trabalho protegido, capacidade insuficiente, falta de conhecimento sobre calendario ou compromisso sobreposto bloqueiam proposta. Intervalos semiabertos permitem adjacencia. Identidade de equipe anterior nao e reciclada. Relacao de conflitos nao resolve, cancela ou modifica agenda. Nenhum cadastro, transferencia, acesso, reserva, execucao ou risco pode resultar deste componente.

Hash canonico reproduz proposta e snapshot estrutural; nao autentica identidades, origem do calendario, unidade real de capacidade ou validade de aprovacao. Nao substitui o agendador operacional da etapa17, autorizacao da etapa08, recursos de 16/19/22. Estado maximo: revisao independente de declaracoes.

Plano de teste RED/GREEN: equipe entre departamentos, hierarquia preservada, conflitos e intervalos adjacentes, identidade repetida, snapshot incompleto/obsoleto/futuro, capacidade/trabalho protegido, status, papeis, auditor separado, aliases/roster duplicado, janela e digest deterministico. Regressao focal DepartmentPolicy/OrganizationHierarchy/OperationalWorkPlanner/Leadership/Training. Sem build ate janela autorizada.


## Evidencia em 22/12/2026

- RED Release: CPU 93/90 exigiu espera; samples subsequentes 79/33 liberaram. Restore apenas cache local exit 0; CS0246 classe ausente, dotnet exit 1.
- GREEN Release: CPU 30/51, 57/57 aprovados (11 novos + 46 regressoes), zero falhas/ignorados, nenhuma advertencia/erro CS, exit 0, 20,3497 s. Regressao focada de hierarquia, capacidade, transferencia, treinamento, planejamento e contribuicao; incluido teste existente de SQL Reader isolado.
- Revisao: valido somente para proposta declarada de pesquisa, janela maxima de duas semanas e inicio ate duas semanas; conflito de agenda impede proposta, sem solucao automatica, e papeis existentes protegidos nao podem ser relabelados. Cadastro, fila, hierarquia, permissoes, estado de agentes e risco permanecem intocados. A unidade declarada nao representa dinheiro nem reserva.
- Logs locais stage30-team-red-20261222.log e stage30-team-green-20261222.log.
- Suite integral, integracao e revisao operacional ficam a cargo da coordenacao. 30.03 parcial, demais IDs inventariados, sem homologacao integral.

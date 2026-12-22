# Etapa 33 - infraestrutura: inventario tecnico e aceite

Base 9e2dce85e326caeb698556debd3c887b78fbba6e. Fonte ETAPA-24-43-PLANO-DIRETOR.md e RAC-MASTER-INVENTARIO.md, 33.01-33.06. Escopo isolado: topologia exclusivamente sintetica, sem inspecionar host, credenciais, rede, containers ou banco operacional.

| ID | Reutilizacao e lacuna | Aceite restante |
|---|---|---|
| 33.01 | RacOperationalResourcePolicy, RacOperationalResourceReader, RacOperationalWorkPlanner (17): capacidade e observacoes consultivas. | Inventario autenticado de hosts, energia, armazenamento, limites, telemetria e consistencia; nao duplicar politica de capacidade. |
| 33.02 | Dockerfile, Dockerfile.web, compose.yaml, docker-compose.full.yaml e arquivos compose especializados; nao afirmar que estao implantados. | Reprodutibilidade de imagens, limites e agendamento, health checks e observacao de balanceamento/GPU em ambiente autorizado. |
| 33.03 | Incremento implementado: teste sintetico N-1 por dominio fisico declarado, minimo de replicas e dependencia transitiva. Projecao nao e scheduler nem orquestrador. | Topologia inventariada/autenticada, dominios independentes comprovados, consenso/fencing, rede, capacidade pos-falha e failover integrado. |
| 33.04 | RacSafetyDiagnostics, PaperRecoveryRehearsal, RacRecoveryObjectiveAssessment e scripts de backup/restauracao; preservar risco e autorizacao. | Catalogo estrito de acoes reversiveis, dry run, aprovacao, cooldown, rollback, trilha, comprovar idempotencia e nao interferencia. |
| 33.05 | Compose, monitoramento, Backup-RacSql.ps1, Test-RacSqlBackupRestore.ps1, seguranca e custodia das etapas 02/32. | IaC versionada/invariantes e validacao de mudanca, RPO/RTO e alertas integrados sob autorizacao especifica. Nao revisar segredo ou modificar ambiente. |
| 33.06 | Este inventario distingue evidencia tecnica de homologacao. | Atribuir responsaveis e estimativas, evidencia de teste integrado, independencia de dominios e criterios de aceite; nenhum checkbox mestre alterado. |

## Incremento implementado 33.03

RacInfrastructureFaultDomainAssessment: funcao pura de simulacao deterministica, recebe somente identificadores sinteticos e opacos de componentes, replicas e dominios de falha, minimo de replicas definido pelo chamador e dependencias de servicos. Valida grafo aciclico, unicidade de IDs, referencias, contagens e limites de entrada. Para cada dominio simula perda de todas as replicas colocalizadas; computa disponibilidade *declarada no modelo* pelo minimo local e disponiblidade transitiva de todas as dependencias. Motivos distinguem minimo local insuficiente e dependencia indisponivel, inclusive ambos juntos. Relatorio canonico com SHA256 do modelo e avaliacao. Nenhum contato com host, descoberta de rede, API, service restart, decisao de failover, alteracao de quorum, politica, infraestrutura, segredo ou operacao financeira.

A tolerancia N-1 e condicional apenas ao modelo fornecido. Replicas nao provam capacidade, compatibilidade, consenso, quorum de escrita, fencing, persistencia, isolamento real de dominios, conectividade, latencia, recuperacao ou ausencia de falhas correlacionadas. Relatorio nao autentica infraestrutura nem comprova HA, nao concede autorizacao para mudar infraestrutura ou operar financeiramente. Nao usar como gate operacional.

## Evidencias

- RED Release: seis testes escritos antes do codigo; CS0246 (RacInfrastructureService inexistente), DOTNET_EXIT=1. Guard CPU47%/67%, RAM9,17/9,38 GiB.
- GREEN Release -m:2: 56/56 aprovados, zero falhas ou ignorados, DOTNET_EXIT=0, tempo 14,4717 s. Seis novos e 50 regressoes de RacOperationalResourcePolicy, RacOperationalResourceReader, RacOperationalWorkPlanner e RacRecoveryObjectiveAssessment. Guard CPU30%/48%, RAM8,57/8,61 GiB. Regressao existente incluiu leitura agregada de recursos Windows e SQL descartavel sem mutacoes operacionais; a nova simulacao nao consulta recursos vivos.
- Logs stage33-topology-red-20261222.log e stage33-topology-green-20261222.log.
- Valida entradas limitadas a 100 servicos, 1000 replicas totais, 100 dominios e 2000 dependencias, identificadores ASCII opacos, duplicatas/referencias/ciclos. Cenarios independentes por dominio, todas as dependencias obrigatorias, nenhuma deducao de capacidade ou verdadeira independencia fisica.
- Incremento parcial 33.03. Sem qualquer infra real alterada, failover, credencial, mudanca de risco, ordem, deploy, migration ou push. Suite global e homologacao integrada pendentes; nao declarar 33.03 nem etapa 33 integralmente concluida.

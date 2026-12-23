# 16.27 / 08.16.12 e 23 - preflight de fronteiras declaradas

Base 6ef3e72. Stage02 possui RacRecoveryObjectiveAssessment para ensaio isolado de restauração e preservação de risco/ausência de ordens. Stage33 RacInfrastructureFaultDomainAssessment analisa falha de domínio de uma topologia declarada, não prova isolamento de credenciais/dados/permissões. Stage10 BrokerAccountDirectoryPolicy/Vault separa metadados/identidades de contas, sem assegurar fronteira dos oito ambientes RAC. Não duplicar essas responsabilidades.

## Escopo
- Inventário fechado e completo de oito propósitos DEVELOPMENT, LABORATORY, TRAINING, SIMULATION, PAPER, TESTNET, PRODUCTION, DISASTER_RECOVERY. Não provisionar tudo automaticamente: subset declarado configurado >=1; demais entradas explicitamente desativadas sem metadados. TESTNET/PRODUCTION sempre desativados neste contrato: autorização separada não é simulada nem processada.
- Cada ambiente declarado configurado indica seis digests SHA256 canônicos e distintos globalmente para armazenamento, fila, identidade de serviço, escopo de credencial, namespace de conta e política de permissões. Apenas digests fictícios, sem chaves/senhas/endpoints/identidade real. Reuso dentro ou entre fronteiras é rejeitado. Digests são declarações, não comprovam objetos separados ou ACL efetiva.
- Área gravável deve corresponder exatamente a seu próprio propósito. Nenhum acesso entre ambientes, ordens externas, dados reais ou egress. Somente dados sintéticos ou sintéticos com cache público de leitura; DR exige RESTORE_SYNTHETIC_COPY, origem sintética habilitada distinta do DR, hashes distintos origem e destino, digest de linhagem independente, limites RPO/RTO positivos congelados e evidência temporal limitada. Não conectar fonte externa nem executar restauração.
- Reutilizar RacRecoveryObjectiveAssessment.Assess para validar RPO, RTO, integridade, motor pausado, trava de risco e zero ordens declarados. Não inferir disponibilidade/HA nem homologação operacional; Stage33 é referência complementar, não repetir análise de topologia no contrato de isolamento.
- Resultado sintético e consultivo, digest canônico de manifesto/linhagem para auditoria, todas flags de identidade/autorização/isolation operacional/testnet/trading falsas. Sem runtime/worker/API, persistência, credenciais, migração, provisionamento, mudanças de permissões ou ordens.

## Testes
RacEnvironmentIsolationPreflightTests (9 casos): subset e flags, inventário exato, restrição Testnet e Production, digests ausentes/malformados/reutilizados, escopos e dados/egress, DR com falha de linhagem/RPO/RTO/controles, digest determinístico, tempo/idade. RED antes de produto; GREEN seletivo com slot. Usar exclusivamente dados fictícios nos testes.

## Aceite e limites
16.27 permanece parcial até inventário autenticado, configuração efetiva separada, ACL e evidências reais independentes. 08.16.12/23 podem reutilizar este preflight para escopo isolado, mas homologação SQL/PAPER, treinamento, recuperação física, autorização humana e regressão integrada continuam pendentes. 16.28 Command Center, 16.29 homologação integrada e 16.30 ativação dependem de controles adicionais e não são promovidos por este contrato.

## Evidencia tecnica isolada
- RED PID24252: restore cache-only exit0, teste exit1 CS0234/CS0246 esperado, CPU37/52 RAM>8 GiB, uma sessao concorrente.
- GREEN PID33196: Release, 36/36 aprovados, zero falhas/ignorados, 396 ms (nove casos novos + 27 regressoes dirigidas). CPU48/27 RAM>8 GiB HEAVY1. Quatro avisos de teste preexistentes, sem falhas.
- Implementacao RacEnvironmentIsolationPreflight valida cobertura, fronteiras, escopo de escrita, bloqueia ambientes restritos, declarações incompletas/reutilização/tempo inválido e usa Stage02 para recuperação declarada. Fonte DR exclusivamente sintética, alvo distinto; duração declarada precisa terminar antes da avaliação. Digest canônico vincula todas as fronteiras e linhagem.
- Nenhum SQL, rede, credencial, ambiente real, configuração ou efeito financeiro. Nenhuma prova de isolamento, permissão ou restauração efetiva. Testnet e Production permanecem não configuráveis por este contrato.

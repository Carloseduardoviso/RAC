# Etapa 02.17 — Homologação operacional de segurança (ambiente isolado)

Data da execução: 2026-12-02. Máquina: DESKTOP-MI73RHO. Estado: **parcial — etapa não encerrada**.

## Escopo e isolamento

- Ambiente Docker Compose `rac-isolated`, banco exclusivo `RAC_Isolated` no SQL Server 2022 Developer; não foi utilizado banco operacional nem credenciais de corretoras.
- API e SQL Server sem portas publicadas ao host. Interface Web somente `127.0.0.1:15081`; proxy Caddy somente `127.0.0.1:15443`; observabilidade também limitada a loopback.
- Endpoint `/api/health` via Web HTTP e proxy HTTPS retornou `200` e informou `realOrdersEnabled=false`, `testnetOrderEnabled=false`, `environment=SIMULACAO_LOCAL`.
- Certificado HTTPS `tls internal` do Caddy funciona com `curl -k`, mas **não foi homologada a cadeia de confiança no Windows**. Não tratar como TLS público confiável.

## Banco e migrations

- SQL Server saudável após substituição da senha SA de teste que excedia o tamanho aceito pelo container.
- Banco `RAC_Isolated` criado de forma condicional; script idempotente do EF Core 10 gerado e executado com `sqlcmd -I -b` exclusivamente nesse banco.
- O script revelou falha de `CREATE TRIGGER` em bloco condicional da migration `20261202004816_OrganizationRegistry`; a definição foi encapsulada em `EXEC(N'...')`, com corpo `BEGIN...END` e bloqueio de UPDATE/DELETE.
- O script revelou compilação antecipada da coluna `Asset` após `ALTER TABLE` na migration `20261202020524_OrganizationMemberAsset`; o preenchimento foi encapsulado em SQL dinâmico com constantes literais da migration.
- Verificação SQL após correção: **34 migrations**, última `20261202103128_CollectiveMemoryReviewTriggerMetadata`; **21 membros organizacionais**, **12 ativos PAPER preenchidos**, triggers `TR_OrganizationLifecycle_AppendOnly` e `TR_CollectiveMemoryReviews_AppendOnly` presentes, **0 registros na tabela rac.Orders**.

## Serviços e testes de fumaça

- Nove containers iniciados: sql, api, web, proxy, prometheus, blackbox, grafana, alertmanager e container-metrics. SQL, API e Web reportaram `healthy`; os demais reportaram `Up`.
- `GET https://localhost:15443/api/health` retornou `200` com validação TLS relaxada apenas para diagnóstico do certificado local.
- `GET /api/state`, `/api/research/robustness` e `/api/auth/me` sem cookie retornaram `401`.
- Prometheus `/-/ready` e Alertmanager `/-/ready` retornaram `200`.
- Testes focados `OrganizationRegistrySqlTests`, `RacOrganizationProvisioningSqlTests`, `ProductionRiskPolicyHttpHomologationTests` e `AuthenticationModelTests`: **6 aprovados, 0 falhas**.

## Pendências obrigatórias para encerrar 02.17

- [x] Homologar regressão completa do repositório e registrar resultado final: `dotnet test RAC.slnx --no-restore --verbosity minimal` — **807 aprovados, 0 falhas, 6 ignorados, 813 total, duração de 3m40s, exit code 0**.
- [ ] Trocar e validar a senha administrativa padrão do Grafana: acesso `admin:admin` ainda respondia `200` na API local; alteração está sujeita à revisão de segurança do acesso remoto. **Não considerar Grafana homologado até a troca.** A tentativa de troca por ferramenta remota foi bloqueada e encaminhada à revisão; nenhuma alteração de senha foi confirmada.
- [ ] Confirmar a persistência segura de segredos e aplicação efetiva das opções de autenticação após reinícios.
- [ ] Configurar administrador RAC com `RAC.AdminSetup` em terminal interativo e comprovar login, logout, lockout, CSRF, sessão e restrições de função no ambiente implantado.
- [ ] Homologar TLS com certificado/CA confiável apropriado, identidade SQL de menor privilégio e políticas de rotação; o laboratório ainda usa `sa` e `TrustServerCertificate=True` no enlace interno.
- [ ] Executar backup/restauração isolada, restart, parada de emergência, persistência do bloqueio de risco, rollback, monitoramento e confirmação de alertas; registrar responsáveis e evidências.
- [ ] Confirmar ausência de ordens financeiras e de ativação não autorizada ao final; revisar documentação e aprovar fechamento humano.

**Conclusão:** este laboratório confirma inicialização, esquema, isolamento e verificações iniciais; não representa homologação completa de produção nem autorização para operar em Testnet ou com dinheiro real.

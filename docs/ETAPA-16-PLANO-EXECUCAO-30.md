# Etapa 16 - Plano de execucao das 30 subetapas (23/12/2026)

Base 3867a51. Solicitacao: implementar as 30 entregas originais de
[ETAPA-16](ETAPA-16-EVOLUCAO-ORGANIZACIONAL.md), em paralelo com etapa 13.
Referencia anterior [matriz 08/16](ETAPA-08-16-MATRIZ-FECHAMENTO-UNIVERSITY.md).
Nao altera o checklist original nem declara superinteligencia ou beneficio.

## Abordagem e limites

Reutilizar os componentes atuais de University/Brain/Guardian, simuladores,
governanca, auditoria, engenharia de software, outbox e paineis. Seis
frentes de trabalho isoladas, primeiro resolver lacunas concretas e integrar
ao consumidor existente, depois revisar regressivamente a main. Evitar
duplicar mecanismos ou instalar plataformas externas para satisfazer rótulos.
Validacao sintetica/autenticacao independente/implantacao sao distintas.
Sem operacoes REAL/Testnet, mudanca de risco, transferencia, elevacao de
privilegios, autoaprovacao, deploy, push, alteracao operacional SQL, contato
externo ou credencial. Sem provedor pago e sem consulta/inferencia externa
nao autorizada. No maximo dois builds simultaneos; CPU duas amostras <80%,
RAM >=5 GiB, cache-only -m:2 e SQL serial/disposable. Integracao real de
GitLab/SonarQube/MCP/A2A/Graphify ou modelos requer escopo adicional.

## Matriz de trabalho

| ID | Item | Primeiro aceite tecnico / gap |
|---|---|---|
| 16.01 | Intelligence | Cenario sintetico multi-regime e stress via motor puro existente, custos e limites, sem previsao |
| 16.02 | Contrafactual | Comparar alternativas predeclaradas inclusive nao operar sobre mesmos inputs point-in-time, sem causalidade |
| 16.03 | University | Curriculo e painel ja existentes; integrar criterio de competencias e lições autorizadas Brain |
| 16.04 | Formacao inicial | Laboratorio por identidade/limites e prova declarada sem acesso operacional |
| 16.05 | Especializacao | Modulos por papel, demanda e executar somente competencias conhecidas |
| 16.06 | Certificacao | Criterios objetivos, evidencias/pratica, validade, revisao e revogacao; declaracao nao licencia privilegio |
| 16.07 | Carreira | Integrar sucessao e progressao consultiva com segregacao/risco/custo |
| 16.08 | Reciclagem | Identificar gaps, expiracao/revogacao e encaminhar reavaliacao, sem alterar acesso |
| 16.09 | Guardian | Revisao de risco e metas independente, diagnostico auditavel sem poder financeiro |
| 16.10 | Auditoria | Verificar trilha, decisoes, dados/experimentos/permissoes e conflitos |
| 16.11 | Manipulacao | Rejeitar leakage, cherry-picking, duplicatas e fraude de metricas |
| 16.12 | Evolution | Analise versionada e proposicao segura; Graphify/Brain separados |
| 16.13 | Codigo/dependencias | Inventario SHA pinado existente; comparar revisoes sem restore/rede |
| 16.14 | Sandbox | Preflight de proposta/testes isolados, recursos limitados e revisao humana |
| 16.15 | GitLab | Contrato MR/CI restrito e evidencias; integracao remota nao autorizada |
| 16.16 | SonarQube | Quality Gate por versao/escopo, sem fingir resultado real |
| 16.17 | Atualizacoes | Diferenca de dependencias, SBOM/licencas/vulnerabilidades e rollback supervisado |
| 16.18 | War Room | Aprimorar painel seguranca existente com diagnostico/triagem read-only |
| 16.19 | Crises | Runbooks limitados, travas preservadas, recuperacao somente autorizada |
| 16.20 | Performance | Medidas por papel/agente/estrategia/departamento, custos e risco sem inferir dados |
| 16.21 | Competencias | Benchmarks por funcao, revisao e recomendacao consultiva |
| 16.22 | Comunicacao | Contratos outbox existentes, vinculos/identidade e integracao Brain sem duplicacao |
| 16.23 | MCP | Avaliar necessidade, allowlist, schemas e isolamento; sem instalar/ativar |
| 16.24 | A2A | Avaliar beneficio e autenticar escopo/comunicacao; sem criar rede redundante |
| 16.25 | Alpha | Laboratorio de oportunidades com fontes/hipoteses delimitadas e abstenção |
| 16.26 | Quantitativo | Protocolo reproduzivel walk-forward/holdout, custos, multiplicidade e rejeicao |
| 16.27 | Ambientes | Isolamento por finalidade e identidade, sem provisionar Production/Testnet |
| 16.28 | Command Center | Reuso dos paineis, RBAC, confirmacao de efeitos criticos, auditoria |
| 16.29 | Homologacao PAPER | Regressao integrada do escopo e evidencias genuinas sem cobranca IA |
| 16.30 | Ativacao | Preflight por modulo, revisao independente, autorizacao humana e rollback |

Cada frente registra evidencias, testes, commit, lacunas restantes e
origem das fontes. Sem validar dados reais apenas por teste ficticio.

## Desenvolvimento conjunto 08/16 autorizado em 23/12 15h23

Ver [plano integrado 08/16](ETAPA-08-16-PLANO-INTEGRADO.md).
16.03-08: 3506aa2, 59/59 testes isolados. Composicao da politica
de competencias, curriculo, criterios, revisao declarada e reciclagem;
sem permissao de certificacao, pratica autenticada ou promocao.

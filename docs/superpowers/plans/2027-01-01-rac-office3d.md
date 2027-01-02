# RAC Office 3D Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement task-by-task.

**Goal:** Representacao 3D expansivel da equipe sem inventar atividades.
**Architecture:** Contrato puro de layout e eventos, demonstrador local e integracao read-only posterior.
**Tech Stack:** JavaScript, Node tests, Three.js WebGL local, Blender/glTF para ativos futuros.
**Spec:** docs/superpowers/specs/2027-01-01-rac-office3d-design.md

## Global constraints
Somente consulta; sem operacoes reais, dados reais, mudanca de identidade ou autorizacao; nao modificar painel original. Dependencia oficial fixa com licenca/integridade; sem CDN ou instalacao global. Compilacao/browser somente em slot >=8GiB sem processos concorrentes.

## Review focus
- Reordenar registro e adicionar agente/especialista preserva suas vagas.
- Overflow cria andares e move superiores sem misturar categorias.
- Evento obsoleto, futuro, duplicado ou visitante desconhecido nao anima.
- Evento confirmado entre andares gera percurso de elevador correto, retorno somente por evento explicito.
- A UI de demonstracao nunca se confunde com dados reais ou faz requisicoes a API.

## Tarefa 1 - core test-first
Arquivos: src/RAC.Web/wwwroot/office3d-core.js, tests/frontend/office3d-core.test.js.
Interface: buildLayout(roster, capacity?, previous?) -> {floors,members}; projectEvents(layout,events,asOf) -> estados por ID; routeBetween(layout,fromId,toId) -> fases; todos sem efeitos externos.
- [ ] RED teste dos tres lideres, 13+ agentes, 7+ especialistas, overflow, acrescimo/fidelidade de vagas, invalidos e series de eventos confirmados/stale.
- [ ] Executar node --test tests/frontend/office3d-core.test.js; observar falha correta por modulo ausente.
- [ ] Implementar core puro, andar logico/slot, duas maquinas por estacao, passos de percurso e projecao estrita.
- [ ] GREEN node --test tests/frontend/office3d-core.test.js, regressao dos testes do trading floor, git diff --check. Commit separado.

## Tarefa 2 - demonstrador WebGL
Arquivos previstos office3d-demo.html/.css/.mjs, vendor versionado, fixture sintetica explicita, testes Node/Chromium.
- [ ] Verificar cache e distribuicao oficial Three.js MIT, integridade SHA512 e licenca; impedir CDN. Se indisponivel, preservar core e registrar bloqueio.
- [ ] Implementar predio, andares selecionaveis, mesas/duas telas, figuras humanas geometricas em demo, camera, rota somente de fixture explicitamente confirmada. O modelo nao simula trabalho autonomamente.
- [ ] Testar layout, DOM acessivel, rotulo DEMONSTRACAO, render WebGL verdadeiro e recursos liberados; slot de browser coordenado.

## Tarefa 3 - ativos e eventos
- [ ] Modelar/obter ativos humanos rigados e animacoes com licenca rastreavel; testar poses sentar/trabalhar/levantar/caminhar/conversar/retornar e elevador. Revisao visual humana Full HD, medidas de GPU/RAM/FPS, degradacao acessivel.
- [ ] Identificar fonte de eventos e roster de leitura com identidade/autorizacao existentes; testar payload valido, stale/unknown, lacuna, desconexao, reordenacao e replay. Nenhum endpoint mutador, polling de acoes, credencial ou runtime real durante desenvolvimento.
- [ ] Testar navegador, regressao completa dirigida, revisao independente, atualizar cronograma e criterios operacionais sem inferir homologacao. Publicacao pela coordenacao.
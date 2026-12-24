# 08.16.19 / 16.20 - evidencia consultiva de tarefas de lideranca

Base f725965. O leitor RacLeadershipPerformanceReader ja existia e validava
hierarquia, atribuicao e relatorios, mas nao tinha consumidor HTTP. A API
University passa a aceitar uma consulta manual somente leitura:

GET /api/admin/university/leadership-task-evidence?leaderId=rebeca&from=2020-01-01&until=2020-02-01

Datas UTC, intervalo semiaberto [from,until), no maximo 366 dias completos,
sem alias, codificacao alternativa, campos extras, body ou data futura.
Somente proprietario autenticado, sessao revalidada antes e depois, incluindo
leitura do registro, migrations e tarefas no mesmo snapshot serializavel.
O leitor existente e reutilizado, sem duplicar regra de hierarquia.
Tarefas e reports sao limitados a 10.000 registros cada e invalidacoes
falham fechadas; o retorno e restrito a 4 KiB, sem cache ou dados internos.

O retorno mostra apenas contagens por lider solicitado (tarefas, concluidas,
concluidas com report, falhas e abertas), janela e status explicito
CURRENT_TASK_STATE_SNAPSHOT_NOT_INDEPENDENT_REVIEW.
Nao e um historico de eventos nem mede qualidade: um report nao e aceite.
Custo e entregas aceitas permanecem null; revisao independente, promocao,
ativacao e trading permanecem false. Sem IDs de tarefas/relatorios,
conteudo, hierarquia, memoria ou digest no payload.

## Evidencias de execucao isolada

- RED PID 13268, 3/3 falharam pela rota inexistente (404), restore 0,
  dotnet 1, zero ignorados, 29s de testes.
- GREEN PID 18768, 21/21 aprovados, zero falhas/ignorados, restore 0,
  dotnet 0, 45s de testes. Release, cache local somente, xUnit serial,
  guardas CPU 45/48%, RAM 7,52/7,51 GiB, HEAVY 0.
- Fixture HTTP usa LocalDB GUID descartavel, credenciais ficticias e
  DataProtection efemera; verifica owner/operador/revisor/anonimo, alias,
  datas/body, atribuicao divergente, cookie revogado, isolamento entre
  lideres, exclusao do limite superior e payload exato. Zero ordens.
- PID 20012 conferiu catalogo LocalDB: FIXTURES_REMAINING=0.
- git diff --check aprovado. Avisos de nulidade e xUnit preexistentes
  em classes nao alteradas. Regressao completa na main apos integracao.

Nao comprova qualidade, custo, risco, resultado, parecer independente,
desempenho real ou certificacao. Painel Web ainda nao consome esta
projecao. Nao houve migration ou leitura/escrita de dados operacionais,
mudanca de privilegio, credencial real, rede externa, ativacao ou deploy.
Somente avanco tecnico de 08.16.19/16.20, sem fechar requisito integral.

## 2026-12-24 - consumidor Web
- RED PID29292 cinco falhas esperadas; GREEN PID32892 5/5, Release 0 avisos/erros. Teste adicional de identidade literal; DOM 4/4. Regressao integral no checkout isolado PID5252, 42 arquivos, 133/133 Node, zero falhas/ignorados, NODE_EXIT0; Debug/Homologation builds aprovados.
- Commit isolado 4f229cb integrado 4495742, oito blobs exatos. Pagina consultiva vinculada ao curriculo, GET literal e cookie de sessao, datas UTC canonicas ate 366 dias, proxy 4096 bytes/limite tempo, resposta exata e particao de tarefas consistente, custo/aceite nulos e quatro autoridades falsas. Nenhuma consulta automatica de tarefas, escrita, treinamento, ordem, ativacao ou certificacao.
- Sem dados de qualidade/custo/aceite independente ou fontes autenticadas; nao fechar requisito integral.

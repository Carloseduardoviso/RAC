# Etapa 13.02 - cadastro local declarado, consulta administrativa

Base 1f77c55, worktree isolada. O cadastro imutavel do operador (13.01-03)
agora possui uma projecao autenticada de somente leitura:

- GET literal /api/ana/local-checklist/registry, habilitado apenas no runtime
  explicitamente configurado; nenhuma consulta, corpo ou seletor de modelo.
- Politica RacWalletOwner, principal exato, CSRF, no-store; a API nao
  aceita identidade declarada pelo navegador.
- Registro integral validado e equivalente ao snapshot de inicializacao.
  Configuracao revogada, modificada, invalida, sem candidato elegivel ou
  endpoint nao canonico: indisponivel, sem revelar valores privados.
- Ate 16 modelos declarados: tag, tarefa ANA_CHECKLIST, qualidade em bps,
  latencia em ms, contexto em tokens, capacidade em slots, elegibilidade e
  selecao deterministica. O modo legado informa os quatro indicadores como
  null, sem fabricar numeros.
- Nenhum digest, endpoint, caminho, segredo, prompt ou configuracao bruta.
  Todos os flags de verificacao/autoridade sao falsos e externalTokens=0.
  A consulta nao acessa Ollama, SQL ou outro servico externo.
- Proxy Web literal, somente cookie de sessao e CSRF, limite 8 KiB de JSON,
  prazo total 15 s e cancelamento do cliente. Valida chaves exatas, tipos,
  limites, duplicatas de propriedades e modelos, elegibilidade e rank.
- Painel consultivo existente: consulta manual, revalidacao da sessao antes
  e depois, renderizacao textContent, limpeza de resultado em falha,
  nova consulta, perda de sessao ou pagehide.

Indicadores sao declaracoes do operador, nao medicoes nem comprovacao
de disponibilidade, identidade, licenca ou qualidade. A consulta nao
seleciona, altera, ativa, instala ou autoriza modelos. CRUD persistente
autenticado, trilha de auditoria de alteracoes, evidencias de medicao e
homologacao operacional continuam separados e pendentes.

## Testes isolados

RED API PID 11224: oito falhas esperadas por rota ausente, exit 1.
RED Node PID 24180: tres falhas esperadas por rota e controle ausentes, exit 1.
GREEN API PID 29824: 125 aprovados, zero falhas e ignorados; Release .NET 10,
restore somente cache; filtro checklist HTTP, advisory service, Ollama gateway
e architecture guard. Sem inferencia/ordens reais.
GREEN Web PID 29824: 15 aprovados, zero falhas/ignorados, 57.7 s;
execucao sequencial total 92.64 s, exit 0. Includes 12 invalid upstream variants
and existing readiness transport/cancellation tests.

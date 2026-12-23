# Etapa 13 - Smoke opt-in do modelo local existente

Baseline 2cfad1b. Sondagem somente leitura em DESKTOP-MI73RHO: Ollama 0.40.25, listener 127.0.0.1:11434, um modelo qwen2.5-coder:7b (7.6B Q4_K_M, 4683087561 bytes, digest fixado no utilitario), nenhum modelo residente em /api/ps. No instante da verificacao, uma conexao estabelecida do processo Ollama, zero nao-loopback; isso nao comprova ausencia de egress futuro ou atesta o servidor. CPU 17%, RAM disponivel 9799868 KiB de 33274664 KiB, GPU dedicada MX330 2GiB. O modelo pode precisar de memoria CPU/offload e carregamento frio pode exceder prazo.

## Protocolo (preparado, nao executado)

- Ferramenta isolada tools/RAC.LocalChecklistSmoke, sem dependencia do host API/Web, DB, worker, config operacional, conta ou executor. Sem iniciar/instalar/descarregar modelo/servico; sem alterar firewall, keep_alive, prazo, modelo, digest ou habilitar flags de API. Gateway ja existente recusa host nao-loopback, proxy/redirecionamento, tag cloud e digest incompativel; nao atesta egress do processo Ollama.
- Sem argumentos (ou argumentos desconhecidos): exit 2, sem conexao. --verify-gates: tres cenarios sintéticos bloqueados, teste com listener sentinela em porta efemera loopback, verifica zero socket. --run-synthetic-local --confirm-pinned-model: repete gate e autoriza uma unica inferencia consultiva com fixture sintetica identica a API. O gateway confere /tags, usa limite fixo 10s/1024 ctx/128 output, nenhum fallback/retry/aquecimento; resposta e descartada apos extrair checklist/recibo validado. Saida apenas status, duracao, contagens, digests; nenhum prompt bruto, dados do usuario ou credencial.
- Antes de executar live: janela exclusiva, duas amostras CPU <80% e RAM livre >=8 GiB (mais conservador devido a 4.7GB de modelo), listener local existente e mesmo digest, sem outros modelos carregados, verificar conexoes atuais (nao sao garantia de rede). Nao executar se recursos insuficientes. A inferencia pode carregar o modelo no processo existente e deixa-lo residente conforme comportamento padrao, mesmo apos timeout; nao alterar keep_alive nem descarregar automaticamente.
- Build offline usando apenas cache local de pacotes, -m:2. Rodar default off e verify-gates antes da unica execucao live. Exit 0 somente checklist valido (live) ou gates negativos OK (verify); exit 2 disabled; exit 3 rejeicao/indisponibilidade/cancelamento sem checklist; exit 1 violacao de contrato. Recebimento timeout/rejeicao e evidencias de falha fechada, nao homologacao de inferencia.
- Nenhuma verificacao real de owner/session/API/Web, verdade semantica, custodia independente ou autorizacao financeira.

Aguardando janela exclusiva e autorizacao do coordenador da execucao. Nenhuma inferencia, build ou ativacao real nesta preparacao.

## Resultado efetivo - 22/12/2026 22:10 (UTC-04)

- Restore offline e build Release: exit 0. Sem argumento: exit 2 (desabilitado). Tres gates de risco, relatorio malformado e incompleto: exit 0, todos ZERO_SOCKET.
- Janela exclusiva antes da inferencia: CPU 16% / 23%, RAM disponivel 9,51 GiB, listener loopback, modelo/digest fixados e zero modelos residentes. Uma chamada sintetica, sem dados privados, iniciada em 23/12/2026 02:10:45.6236168Z.
- Resultado: LOCAL_INFERENCE_UNAVAILABLE / TIMEOUT em 10042 ms. Exit da ferramenta 3, checklist nao aceito, nenhum recibo ou foco parcial, nenhum retry, nenhum aquecimento. A invariancia de seguranca foi verificada pelo utilitario.
- Sondagem posterior: zero modelos residentes, 10,01 GiB disponiveis. Nao se alterou prazo, modelo, configuracao, firewall ou autorizacao operacional.
- Evidencia: log local stage13-ollama-local-smoke-20261222.log. O timeout comprova falha fechada, NAO adequacao do modelo, isolamento permanente de rede ou homologacao integral. Proximo gate: avaliar modelo local compativel com recursos e orcamento existente, com aprovacao de download/instalacao se necessario; repetir apenas em ensaio novo explicitamente autorizado.
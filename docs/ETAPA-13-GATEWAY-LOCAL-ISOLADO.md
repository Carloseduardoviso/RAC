# Etapa 13 - Gateway de inferencia local (primeira entrega isolada)

Data: 2026-12-22. Baseline b8df3ba. Incremento tecnico de 13.01, 13.03, 13.17, 13.19 e 13.23; nenhuma dessas entregas e integralmente homologada por este ensaio.

## Inventario e decisao

Pesquisa Git no baseline por Ollama, /api/generate, /api/chat e politica de tokens externos retornou documentacao, nao um adaptador de inferencia implementado. Clientes HTTP existentes destinavam-se a outras fontes (mercado e pesquisa); nao foram alterados. O novo RacLocalOllamaGateway delimita um adaptador concreto de inferencia consultiva. Nenhum registro DI, endpoint Web, worker, executor ou banco foi ativado.

## Controles implementados

- Endpoint HTTP canonico e explicito apenas 127.0.0.1 ou [::1], porta obrigatoria, sem DNS, userinfo, path, query, fragment, redirecionamento, proxy, cookies, credenciais ou cliente HTTP injetavel. Nao ha endpoint de fallback, provedor pago ou token externo emitido pelo adaptador. O transporte consulta exclusivamente /api/tags e /api/generate no mesmo endpoint.
- Allowlist privada copiada da configuracao, ate 16 nomes e tags explicitos, digest SHA-256 hexadecimal de 64 caracteres. Rejeita tags cloud, modelo nao listado, modelo ausente, digest divergente, metadados remotos declarados e resultados sem identidade e conclusao validas. O digest e a origem sao informados pelo servidor local; nao constituem atestado criptografico do servidor nem garantia contra troca concorrente de modelo.
- Prompt limitado a 4096 bytes UTF-8, resposta a 32768 bytes inclusive sem Content-Length, cabecalhos 16 KiB, JSON com profundidade 16, contexto 256-8192 e saida 1-1024 tokens, com contagens retornadas validadas. Requisicao nao streaming. Um prazo compartilhado de ate 120 segundos cobre readiness e geracao. Uma inferencia simultanea por instancia compartilhada, sem fila interna ilimitada. Falha fechada com status estruturado, sem retornar texto de erro do servidor e sem registrar prompt ou resposta.
- Resultado consultivo inclui modelo, digest informado, contagem local e duracao monotona. ExternalTokens=0 representa chamadas efetuadas por este adaptador, nao medicao do egress do servidor. ExecutionAuthorized e TradingAuthorized permanecem false. Texto gerado e dado nao confiavel, nao comando, nem autoridade financeira.

## Evidencia reproduzivel

Restore apenas cache local NuGet (NuGetAudit=false para evitar rede neste ensaio; nao e auditoria de dependencias). RED com os testes primeiro: CS0246, tipo inexistente, DOTNET_EXIT=1. GREEN inicial 22/22; revisao fortaleceu casos de resposta invalida, redirecionamento e timeout durante geracao. GREEN final Release -m:2, filtro FullyQualifiedName~RacLocalOllamaGatewayTests, xUnit serial: 26 aprovados, 0 falhas, 0 ignorados, 4,1179 s de testes, DOTNET_EXIT=0. Build dos projetos referenciados concluido.

Servidor TCP descartavel em loopback, portas aleatorias, sem Docker/servico Ollama real, dados exclusivamente sinteticos. Validou consulta de tags precedendo POST, digests e modelo, opcoes de contexto/saida, sem Authorization, destino redirecionado sem conexao, indisponibilidade, concorrencia, cancelamento previo, timeout tanto readiness quanto geracao, resposta gigante, JSON malformado, campos duplicados, identidade, conclusao e contagem de tokens. Nao houve chamadas a API externa, ordens, alteracao de credenciais, modelos baixados ou configuracao de ambiente operacional.

## Pendencias reais

Antes da ativacao, escolher modelos locais e licencas autorizadas, verificar inventario/hardware, benchmark, isolamento do servidor Ollama (bloqueio de egress e cloud, acesso local restrito, integridade da imagem/modelo e processo), controle de troca de modelos e proveniencia persistida/auditada, interface administrativa autenticada, DI com uma instancia compartilhada e limites globais, roteamento multimodelo, filas, RAG, politicas de classificacao/retencao de prompts, testes contra injecao, observabilidade e homologacao integrated offline com Ollama real. Endpoint loopback sozinho nao comprova que o processo local e confiavel ou que seu egress esta bloqueado. O timeout do cliente nao garante interrupcao do trabalho no servidor; testar recuperacao/carga antes de ativar. A etapa 13 permanece parcial, sem autorizacao financeira ou de execucao de codigo gerado; demais requisitos permanecem em aberto.

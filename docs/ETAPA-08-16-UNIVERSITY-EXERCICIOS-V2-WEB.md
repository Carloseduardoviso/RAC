# RAC University — laboratório V2 manual na interface de currículo

Incremento 08.16.06, 16.03/04/05/21. Após consultar um currículo autenticado na
University, o proprietário pode pressionar "Executar simulação sintética V2".
Nenhuma execução automática, armazenamento local, POST ou conversão em evidência
de prática. A sessão é revalidada e o resultado deve pertencer exatamente ao
memberId/planId/status/módulos do currículo anteriormente consultado. Mudança de
identidade/plano, falha, expiração ou pagehide limpam o painel e invalidam o
resultado tardio. O orçamento total do navegador é 20 s.

Proxy GET literal /api/admin/university/synthetic-lab?memberId=<canônico>,
cookie RAC único e canônico, sem corpo/consulta extra, sem cabeçalhos de identidade
ou respostas privadas, no-store, limite de 8 KiB e prazo total de 15 s incluindo
corpo, cancelamento pelo cliente. Não há retry, redirect ou compressão.
Valida o contrato V2 de campos exatos (incluindo duplicatas), digest em maiúsculas,
versão/modo/status, templates/digest do plano V1 quando não vazio, 7 módulos × 4 casos,
ordem, IDs de catálogo e resultados esperados exatos. Resultados observados
só são aceitos em allowlist de tokens conhecidos; resultado desconhecido falha
fechado, sem renderizar texto arbitrário. Comparação expected/observed e status
de módulo devem ser coerentes. Todas as cinco flags de autoridade são false.
O navegador valida novamente os dados e a relação com o currículo carregado.

A tela mostra status por módulo, resultados esperados/observados dos casos,
versão e hash da simulação, sem entradas brutas, nomes, outras identidades,
símbolos, memória ou evidências privadas. A aceitação desta consulta é
somente demonstração de execução de políticas em dados fictícios; não demonstra
execução por um agente, competência, prática, certificação, disponibilidade ou
autoridade operacional. V1 não é alterada.

## Evidências

RED: cinco falhas esperadas (rota Web 404 e botão manual ainda não implementado).
GREEN 29/29 University, 3 builds Release/Debug/Homologation com 0 erros/avisos. Acrescentados testes positivos do catalogo Lucas e divergencia legitima: final focado 6/6, total 30 casos distintos aprovados. Logs stage0816-syntheticlab-web-red.log, -green.log, -final.log.
Testes HTTP reais em loopback com upstream fictício e DOM simulado. Nenhum endpoint
operacional, captura/gravação, migration, deployment, push ou ordem executado.
Homologação independente e prática/competência real continuam pendentes.

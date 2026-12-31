# CI - sincronizacao do teste Web local

CI #1201 (12/13 Edge) e #1185: teste ana-advisories-browser recebeu DOM vazio, em vez de class ana-critical. #1200 e #1202-1204 passaram. Causa remota ainda nao comprovada. Baseline local 6/6; RED controlado com fixture ficticia atrasada 8,5 s falhou na espera antiga. O RED reproduz insuficiencia temporal, nao o DOM vazio remoto.

Novo teste inicia alvo blank, navega explicitamente para fixture loopback e aguarda renderizacao concluida com prazo limitado; as quatro assercoes originais sao preservadas, incluindo texto escapado e aviso de nao autorizacao. Sem mudanca da aplicacao ou de protocolo operacional. GREEN isolado 1/1; regressao da frente 15/15 (10 Edge locais, 5 Node); consolidacao 9/9 (4 Edge e 5 Node), zero falhas/ignorados. CI remoto da mudanca ainda pendente.

Apenas infraestrutura de teste; nenhum ID homologado ou marcado como concluido. Sem dados reais, rede externa, ativacao, SQL operacional, financeiro ou deploy.

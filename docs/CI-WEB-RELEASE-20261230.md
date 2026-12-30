# CI Web Release - correcao e ampliacao da cobertura de navegador

Candidato isolado 9641149e sobre d2199092: 226/226 Web aprovados. Candidato c17622df sobre d78c54ea: replay local integral finalizado com exit 0 em 30/12/2026 17:09 UTC-04:00. Geradores, verificadores, restore e build aprovados; frontend 95 aprovados, 6 ignorados; Web 226 aprovados, zero ignorados; .NET 3645 aprovados, 16 opt-in ignorados e zero falhas (3661 total). Logs no diretorio RAC-CI-Isolated/20261230-web-release-c17622df. Este resultado nao certifica commits posteriores.

- Dois testes Web de inicializacao foram corrigidos para consumir o binario Release (em vez de Debug/Homologation), sem remover assercoes.
- Job web-integration independente compila Release e executa a suite Web serial; acrescida etapa explicita dos testes de navegador em Edge com fixtures locais. O job nao implanta nem ativa servicos operacionais.
- Reaplicacao sobre 53ec2ea7 confirmou que os tres arquivos afetados nao divergiram desde d78c54ea; nenhuma mudanca nas evolucoes Brain/portfolio da main. Build Web sem avisos/erros, regressao 3/3 e navegador 10/10 sem falhas/ignorados, incluindo Brain documental, carteira, University e cronograma.
- Matriz 534 IDs unicos, 532 com evidencia parcial e 2 mapeados sem evidencia direta; nenhum aceite ou percentual alterado. Replay integral do novo candidato e CI GitHub posteriores ainda nao comprovados.

Sem operacoes financeiras reais, migrations operacionais, deploy, mudanca de autoridades ou de flags.

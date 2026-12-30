# Consulta Web local do Brain documental ficticio

Painel brain-document-review.html consome por selecao explicita o JSON real RAC_SYNTHETIC_ARCHIVE_BRAIN_EXPORT_V1. A amostra versionada docs/fixtures/brain-document-review-v1.json foi gerada pelo ExportJson .NET, com dois grupos de versao, tres declaracoes e cinco nos; teste C# reproduz os bytes. Filtro por fonte conserva ambos os valores concorrentes do grupo. Exibe versoes, valores ficticios, origem, declaracao de validacao, vinculo e digests informados, sem atribuir autenticidade ou autoridade.

O parser exige escopo ficticio, flags falsas, janela UTC exata (ate 7 casas de segundos), identidades unicas, grupo/status/filtro consistente, correspondencia das relacoes e proveniencia dos nos; rejeita datas invalidas e relacoes incompletas, preserva consulta vazia sem inventar nodes. Nenhum arquivo enviado ou persistido; selecao nova invalida limpa resultado e invalida leitura obsoleta.

IDs de expansao com evidencia parcial ampliada: 15.04, 15.19, 20.15, 25.01, 25.05 (consumidor documental ficticio); 39.03, 39.05 (consulta Web local e responsiva). Nao comprova o runtime do Brain, memoria operacional, autenticidade, grafo de dados reais, leitor de tela ou homologacao integral.

RED: quatro testes novos falharam por pagina/modulo ausentes, e teste adicional encontrou perda de precisao temporal; GREEN: sete Node novos, suite frontend 102 aprovados e sete opt-in ignorados, zero falhas; Edge real 1/1 em viewports 320,390,1366; 55/55 .NET direcionados (um novo reproduz bytes), zero falhas/ignorados, cinco avisos preexistentes e cleanup0 de SQL fixture. Nove testes novos incluindo Edge. Suite CI completa a confirmar.

Limites: somente fixture local, sem upload, dados reais, memoria operacional, autenticidade ou autoridade; nenhum deploy, migration, agente operacional ou operacao financeira.

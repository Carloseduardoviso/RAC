# Consulta Web local da conciliacao ficticia de carteiras

O painel portfolio-cash-review.html consome o formato RAC_SYNTHETIC_PORTFOLIO_CASH_EXPORT_V1 mediante selecao explicita de JSON local. Amostra versionada docs/fixtures/portfolio-cash-review-v1.json gerada pelo ExportJson real com tres contas ficticias em BRL e USD (uma divergencia declarada), reproduzida byte a byte pelo teste C#. Exibe periodo, versao cadastral, identidade, moeda, cobertura, diferenca, achados e digest informado nao verificado. Agrupamentos incompletos mostram Indisponivel, nao zero; grupos completos permanecem separados. Rejeita escopo incompativel, alegacoes de autorizacao, datas, duplicidades, totais parciais, inteiros imprecisos, contagens inconsistentes; leitura assincrona obsoleta nao substitui selecao nova. Nenhum dado e enviado ou persistido.

IDs com evidencia parcial ampliada: 11.11, 11.35, 11.36, 11.44, 11.45, 11.48 (consulta de caixa ficticio e versoes, nao posicoes/ativos/reconciliacao real); 39.01 e 39.05 (consulta navegavel, sem alegar cobertura Web/mobile ou acessibilidade integral).

RED: quatro testes Node falharam porque pagina/modulo nao existiam. GREEN: 6/6 novos Node; suite frontend 95 aprovados, 6 opt-in ignorados, zero falhas; Edge real isolado 1/1 aprovado em viewports 320, 390 e 1366, com selecao invalida/limpeza e sem chamadas externas; 43/43 .NET direcionados (1 novo de reproducao byte a byte, cinco avisos preexistentes). Suite CI completa a confirmar.

Limites: sem upload, dados reais, verificacao de autenticidade/custodia, integracao da API operacional, teste em dispositivos reais, homologacao assistiva ou financeira. Sem ordens, transferencias, Testnet, deploy ou migrations. Todos os IDs continuam em evidencia parcial.

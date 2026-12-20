# RAC — Validação isolada de previsões probabilísticas (12.09 / 23.22 / 23.23)

Implementação: `src/RAC.Application/ResearchForecastCalibration.cs`.
Testes: `tests/RAC.Tests/ResearchForecastCalibrationTests.cs`.

## O que foi implementado
- Auditoria offline determinística de previsões **binárias**, com datas de emissão e observação do resultado.
- Rejeição segura de menos de 30 amostras, probabilidades e baseline fora de [0,1], observações futuras ou anteriores à previsão, dados declarados in-sample, fontes não verificadas e rótulos de uma só classe.
- Brier score de previsão e baseline informado pelo chamador, com exigência de melhoria estrita.
- Erro de calibração observado em 5 faixas fixas; limite diagnóstico de 0,15. Resultados retornam razões estruturadas de bloqueio.
- Estado máximo `RESEARCH_REVIEW_ONLY`, com `TradingAuthorized=false` em todos os casos. Não há integração com executor de ordens.

## Limites e aceite pendente
- O baseline deve ser fixado **antes** de observar os resultados de teste. A implementação não consegue provar esse compromisso nem a independência do split; os flags fornecidos não substituem auditoria externa.
- Brier, cinco faixas e 30 amostras são diagnósticos iniciais, não garantias estatísticas. Falta estimar intervalos, controlar deriva, classes/múltiplas hipóteses, validação prospectiva independente e amostras mais extensas.
- Não há um modelo preditivo treinado, nem autorização de PAPER, Binance Testnet ou REAL. Revisão humana e homologação em ambiente isolado continuam obrigatórias.
- Executar `dotnet test tests/RAC.Tests --filter FullyQualifiedName~ResearchForecastCalibrationTests` para reproduzir os testes.

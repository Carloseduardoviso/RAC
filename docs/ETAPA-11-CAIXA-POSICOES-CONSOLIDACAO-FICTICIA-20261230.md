# Etapa 11 - Caixa e posicoes consolidados em revisao ficticia (30/12/2026)

Base isolada: ceb22a58, DESKTOP-MI73RHO, Remote Desktop Commander.

- RacSyntheticPortfolioCombinedReview usa o cadastro canonico recuperado do snapshot de caixa, a data final declarada e a mesma revisao de carteira/conta/moeda.
- A soma declarada por carteira/moeda so existe quando ambos os grupos estao conciliados; os componentes disponiveis permanecem separados. Moedas nao sao somadas entre si.
- Exportacao JSON deterministica com hashes das fontes e do relatorio, apenas em stream novo e vazio.
- O ensaio SQL restaura caixa em outro LocalDB descartavel e recompoe a mesma exportacao usando declaracoes de posicoes fornecidas pela fixture; nao persiste posicoes.
- Nao comprova sincronismo intradiario, precificacao independente, custodia, passivos, patrimonio liquido real, API/Web operacional, autenticacao, ordens ou transferencias.

## Evidencias

50/50 testes .NET direcionados em Release, 0 falhas, 0 ignorados (8 novos: sete de composicao e um de restauracao SQL); exit 0. Consulta ao master do LocalDB confirmou zero bancos RAC_PORTFOLIO_CASH_TEST_ remanescentes. Log local: %LOCALAPPDATA%/RAC-CI-Isolated/combined-review-ceb22a58.log. CI GitHub anterior de 5b875a64: sucesso, run 52850654692 (nao equivale ao CI deste lote).

IDs 11.11, 11.36, 11.40, 11.44 e 11.48: evidencia parcial ampliada, sem alterar checklist, homologacao ou percentuais. Nenhuma operacao financeira real, migration operacional ou deploy.

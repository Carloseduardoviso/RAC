# Etapa 44.02 — Triagem local inicial de duplicidades (parcial)

Data: 2026-12-10. Escopo: diagnóstico documental de propostas, sem mutação de propostas, aprovação, exclusão ou operações financeiras.

- `tools/Triar-RacMelhorias.ps1`: lê `docs/RAC-MELHORIAS-REGISTRO.json`, compara vínculos explícitos com IDs existentes no inventário de expansões e sugere até cinco requisitos candidatos por sobreposição de palavras; identifica títulos repetidos ou propostas associadas ao mesmo requisito.
- O JSON de saída `docs/RAC-MELHORIAS-TRIAGEM.json` inclui estado da análise, IDs associados e `revisaoHumanaObrigatoria=true`, sempre em modo SOMENTE_LEITURA.
- `-Check` compara o relatório gerado com o esperado sem efetuar gravação; integrado ao workflow CI local. A saída não altera o estado original da proposta (`PROPOSTA`).
- Testes isolados `tests/powershell/Triar-RacMelhorias.Tests.ps1`: vínculo válido, duplicidade, vínculo inexistente, ausência de correspondência, verificação do relatório, preservação do registro.
- Limitações: a análise textual é apenas heurística, não identifica todas as duplicidades semânticas e não equivale a inspeção do código existente. Ainda não contempla integralmente requisitos históricos antigos (01–10). Essas lacunas impedem considerar a subetapa 44.02 concluída integralmente.
- Próxima melhoria: acrescentar fontes históricas, sinais de componentes implementados e aprovação humana da triagem, evitando decisões automáticas.

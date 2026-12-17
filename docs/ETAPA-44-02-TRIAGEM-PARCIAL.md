# Etapa 44.02 — Triagem local inicial de duplicidades (parcial)

Data: 2026-12-10. Escopo: diagnóstico documental de propostas, sem mutação de propostas, aprovação, exclusão ou operações financeiras.

- `tools/Triar-RacMelhorias.ps1`: lê `docs/RAC-MELHORIAS-REGISTRO.json`, compara vínculos explícitos com IDs existentes no inventário de expansões e sugere até cinco requisitos candidatos por sobreposição de palavras; identifica títulos repetidos ou propostas associadas ao mesmo requisito.
- O JSON de saída `docs/RAC-MELHORIAS-TRIAGEM.json` inclui estado da análise, IDs associados e `revisaoHumanaObrigatoria=true`, sempre em modo SOMENTE_LEITURA.
- `-Check` compara o relatório gerado com o esperado sem efetuar gravação; integrado ao workflow CI local. A saída não altera o estado original da proposta (`PROPOSTA`).
- Testes isolados `tests/powershell/Triar-RacMelhorias.Tests.ps1`: vínculo válido, duplicidade, vínculo inexistente, ausência de correspondência, verificação do relatório, preservação do registro.
- Limitações: a análise textual é apenas heurística, não identifica todas as duplicidades semânticas e não equivale a inspeção do código existente. Ainda não contempla integralmente requisitos históricos antigos (01–10). Essas lacunas impedem considerar a subetapa 44.02 concluída integralmente.
- Próxima melhoria: acrescentar fontes históricas, sinais de componentes implementados e aprovação humana da triagem, evitando decisões automáticas.

## Evolução C# — 2026-12-17
- A triagem complementa o inventário com checklists numerados dos documentos `ETAPA-*.md`, preservando a precedência do inventário e ordenando as fontes históricas. A cobertura histórica continua parcial; não reconstrói IDs por inferência.
- O relatório passa ao schemaVersion 2: `referenciasTecnicas` vincula requisitos explícitos e candidatos textuais aos caminhos de código e testes validados pelo mapeamento técnico da auditoria, com seus limites e revisão humana obrigatória. Ausência de referência não significa ausência de implementação.
- Mapeamentos inválidos, testes ausentes e IDs desconhecidos são rejeitados; não alteram o registro de propostas nem sobrescrevem um relatório existente quando a análise falha.
- Testes focados `FullyQualifiedName~Master`: 13 aprovados, 0 falhas, 0 ignorados, exit 0, no computador 080001325ADPLAN com SDK .NET 10.0.403. Não houve implantação ou autorização financeira.
- Pendências: levantamento integral dos requisitos históricos e reconciliação semântica com o código, revisão humana e homologação. A etapa 44.02 permanece parcial.

# RAC — Status de desenvolvimento e próximas etapas

Atualizado em 2026-12-10. Este acompanhamento é independente da homologação e não presume conclusão pelo checklist.

## Etapa atual
**43.06 — Consolidação técnica de lacunas e dependências (PARCIAL).** Backlog C# de 534 requisitos com 6 vínculos técnicos explícitos de código/testes e 528 ainda sem mapeamento. O plano diretor fornece sugestões de dependências de etapa para 120 requisitos; todas permanecem **não confirmadas**, sem dependências por ID aprovadas. Critérios genéricos de verificação em ambiente isolado foram incluídos; responsáveis, estimativas, critérios individuais e homologação permanecem pendentes.

## Próxima etapa priorizada
**43.01 — Modelo de maturidade baseado em evidências independentes**, começando com uma avaliação C# somente leitura e verificável, sem promoção automática de nível. A 43.06 continua aberta para revisão humana e enriquecimento dos dados.

## Pendências principais
- **43.01–43.03:** implementação, testes de comportamento e homologação ainda não comprovados integralmente.
- **43.04:** revisão funcional de todos os 534 requisitos e evidências individuais.
- **43.05:** benefícios reais, capacidade, custo, prioridade, decisão humana e periodicidade.
- **43.06:** dependências por ID, possíveis duplicidades, donos reais, estimativas, critérios específicos, testes e homologação isolada.
- **44.02:** triagem heurística ainda sem cobertura integral do histórico e do código.
- **44.03–44.07 e 44.09–44.10:** governança futura aberta; 44.08 tem evidências locais parciais.
- **Migração C#:** três scripts PowerShell substituídos por componentes C#; 12 scripts administrativos e operacionais aguardam migração segura.
- **Segurança financeira:** somente PAPER; nenhuma negociação REAL/TESTNET, margem, alavancagem, saque, transferência ou ativação autônoma.

## Controle de avanço
Etapa atual -> próxima -> pendências -> evidências -> testes -> revisão humana -> aceite -> commit. Relatórios automáticos não equivalem a homologação.

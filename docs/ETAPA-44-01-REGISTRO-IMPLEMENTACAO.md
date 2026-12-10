# Etapa 44.01 — Registro local de melhorias

Data: 2026-12-10. Escopo: ferramenta local, sem API pública, sem execução financeira e sem aprovação automática.

## Funcionamento

- `tools/Registrar-RacMelhoria.ps1`: categorias IDEIA, SOLICITACAO, INCIDENTE, FEEDBACK e OPORTUNIDADE; campos obrigatórios título, descrição e origem; opcional ID canônico de requisito e responsável.
- IDs estáveis no formato `MEL-000001`, `MEL-000002` etc. Registro persistente JSON versionado em `docs/RAC-MELHORIAS-REGISTRO.json`, começando com estado `PROPOSTA`.
- `-DryRun` fornece visualização sem alterar o JSON. `-RegistroPath` permite testes em arquivo descartável. Lock exclusivo durante a operação evita colisões de IDs e perda de gravações paralelas; arquivo lock local ignorado no Git.
- Entrada inicial `MEL-000001`: solicitação para priorizar subetapas simples e rápidas, sem antecipar implantações de alto risco.

## Testes locais

`powershell -NoProfile -ExecutionPolicy Bypass -File tests/powershell/Registrar-RacMelhoria.Tests.ps1`

Casos: duas inserções sequenciais, estado PROPOSTA, IDs distintos, DryRun não modifica registros e quatro inserções concorrentes com IDs exclusivos. Validação local aprovada em 2026-12-10. A execução do CI remoto ainda não foi confirmada.

## Limites e próximos itens

44.01 implementada como mecanismo de cadastro local. Não inclui painel Web, busca de duplicidades semânticas, avaliação financeira, aprovação ou execução operacional — escopos respectivos das etapas 44.02, 44.03, 44.04 e 44.09. Nenhum registro equivale a autorização para negociar, movimentar capital, alterar política ou implantar serviços.

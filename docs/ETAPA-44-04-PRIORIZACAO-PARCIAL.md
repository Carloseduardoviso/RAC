# Etapa 44.04 — Priorização consultiva de melhorias (parcial)

Data: 2026-12-17. Continuidade das etapas 44.01–44.03; não concede aprovação, alteração de políticas ou autorização financeira.

## Entrega local
- `tools/RAC.MasterCli/ImprovementPrioritization.cs`: recalcula a avaliação 44.03 diretamente das fontes; não confia em relatório salvo que possa estar desatualizado.
- Entradas: cadastro de propostas, evidências de avaliação, `RAC-MELHORIAS-PLANEJAMENTO.json` (schema 1) e inventário mestre. Saída derivada: `RAC-MELHORIAS-PRIORIZACAO.json` (schema 1). Todas as fontes são preservadas.
- Prioridade P0–P6 segue as ondas do Master Plan, informada e justificada pelo revisor. Ausência não vira P0, estimativa zero ou prioridade inventada. Estimativa em horas deve ser positiva e acompanhada de referência; responsável, critério de aceite e referência de evidência devem ser declarados.
- Dependências identificadas por ID MEL ou requisito existente no inventário. Lista vazia significa ausência declarada de dependências; omitida ou nula significa informação pendente. Referências históricas não contempladas no inventário exigem reconciliação prévia. Checklists marcados não comprovam satisfação.
- Rejeita dependência própria, inexistente, repetida e ciclos entre propostas, além de prioridades fora de P0–P6, estimativas inválidas e planos duplicados. Ordem topológica de consulta: dependência MEL antes do dependente; entre itens elegíveis, menor nível P e ID ordinal. Não é uma fila de execução.
- Avaliação incompleta ou restrita bloqueia planejamento. Vínculo canônico não reconhecido, status diferente de PROPOSTA, dados faltantes ou qualquer dependência aguardando validação humana mantêm pendência. Mesmo item completo é apenas pronto para revisão; `aprovado=false` sempre.
- Testes focados `FullyQualifiedName~Master`: 25 aprovados, 0 falhas, 0 ignorados, exit 0, computador 080001325ADPLAN. Seis novos testes cobrem dados ausentes, ordenação, avaliação atualizada, entradas inválidas e ciclos, vínculo/status e proteção das fontes.
- Workflow local inclui `priorizar --check`; CI remoto e regressão integral não executados.

## Uso
```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- priorizar
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- priorizar --check
```

Estrutura ilustrativa de planejamento (não representa decisão real):
```json
{
  "schemaVersion": 1,
  "planos": [
    {
      "id": "MEL-000001",
      "prioridade": null,
      "justificativaPrioridade": null,
      "responsavel": null,
      "estimativaHoras": null,
      "referenciaEstimativa": null,
      "dependencias": null,
      "criterioAceite": null,
      "referenciaAceite": null
    }
  ]
}
```
Preencher apenas com dados e referências reais. A lista inicial permanece vazia. A confirmação independente de dependências, estimativas, prioridade, critérios, evidências e aprovação expressa do proprietário continua pendente; não marcar a etapa como homologada.

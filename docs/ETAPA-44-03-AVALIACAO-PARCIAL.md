# Etapa 44.03 — Avaliação documental de melhorias (parcial)

Data: 2026-12-17. A avaliação é consultiva e não concede aprovação, implantação ou autorização financeira.

## Entrega local
- `tools/RAC.MasterCli/ImprovementAssessment.cs`: avalia as propostas cadastradas, cruza os pareceres declarados com IDs existentes e gera relatório determinístico de oito critérios.
- Entradas: `RAC-MELHORIAS-REGISTRO.json` e `RAC-MELHORIAS-EVIDENCIAS-AVALIACAO.json` (schema 1). Saída derivada: `RAC-MELHORIAS-AVALIACAO.json`. O comando não modifica as entradas.
- Critérios: BENEFICIO (resultado esperado e métrica); CUSTO_TOTAL (implantação, manutenção, operação e reversão); RISCO (probabilidade, impacto e mitigação); VIABILIDADE (dependências e ensaio técnico); LICENCIAMENTO (permissões, termos e custo); SEGURANCA (segregação, segredos, risco independente); CAPACIDADE (CPU, RAM, armazenamento, filas e equipe); NAO_IMPLEMENTAR (comparação fundamentada com manter o estado atual, adiar ou simplificar).
- Dados de avaliação são pareceres declarados por revisores. Cada item identifica uma proposta existente, cada critério exige parecer FAVORAVEL, DESFAVORAVEL ou INCONCLUSIVO, justificativa e referência identificável. FAVORAVEL em NAO_IMPLEMENTAR significa que a comparação favorece a implementação, não que manter o estado atual é a opção favorável.
- Ausência de dados ou parecer inconclusivo gera pendência; parecer desfavorável gera restrição. Somente os oito pareceres favoráveis deixam o item pronto para revisão humana. Nenhuma evidência é declarada verificada automaticamente, nenhuma nota é inventada e nenhuma proposta é aprovada.
- Rejeita duplicidades, referências a propostas inexistentes, critérios ou pareceres inválidos e campos obrigatórios ausentes. Falhas de validação preservam o relatório já existente; o comando impede usar o mesmo caminho de entrada como saída.
- Testes focados `FullyQualifiedName~Master`: 19 aprovados, 0 falhas, 0 ignorados, exit 0, em 080001325ADPLAN. Inclui seis casos de avaliação (ausência de dados, pareceres, entradas inválidas, relatório desatualizado e proteção das fontes).
- CI configurado para `avaliar --check`; execução remota e regressão integral ainda não realizadas.

## Uso local
```powershell
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- avaliar
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- avaliar --check
```
Estrutura de exemplo (não representa parecer real):
```json
{
  "schemaVersion": 1,
  "avaliacoes": [
    {
      "id": "MEL-000001",
      "criterios": [
        {
          "criterio": "BENEFICIO",
          "parecer": "INCONCLUSIVO",
          "justificativa": "Medicao ainda pendente.",
          "referencia": "Plano de avaliacao a revisar"
        }
      ]
    }
  ]
}
```
O arquivo de evidências começa vazio; preencher somente com observações e referências reais. A avaliação de benefício, custo, risco e capacidade efetivos, validação independente e decisão humana continuam pendentes. O fluxo não solicita investimentos nem altera a política financeira.

# Etapa 44 — Gestão permanente de melhorias futuras
Planejada em 2026-12-09. Processo transversal contínuo, não uma fila de funcionalidades duplicadas. Reutilizar 16, 19, 21, 22, 42 e 43. Aplicar desde já ao planejamento, sem interromper homologação.

- [x] 44.01 Registro permanente de ideias, solicitações do proprietário, incidentes, feedback e oportunidades, com origem e ID. Implementação local: `tools/RAC.MasterCli/ImprovementRegistry.cs`, `docs/RAC-MELHORIAS-REGISTRO.json`, testes xUnit de gravação, DryRun e concorrência; script legado preservado para rollback. CI remoto e interface Web ainda não homologados.
- [ ] 44.02 Triagem de lacunas e duplicidades contra etapas 01–43 e código existente; vincular melhorias a requisitos canônicos. Parcial: implementação C# `RAC.MasterCli/ImprovementTriage.cs`, verificação local heurística do inventário 08.16.13+, 10.21+ e 11–44, com vínculos explícitos, títulos repetidos, candidatos textuais e relatório em `RAC-MELHORIAS-TRIAGEM.json`; ainda falta cruzamento com código e requisitos antigos completos, além de revisão humana.
- [ ] 44.03 Avaliação de benefício, custo total, risco, viabilidade, licenciamento, segurança e capacidade; comparar alternativa de não implementar.
- [ ] 44.04 Priorização P0–P6, dependências, responsáveis, estimativas, critérios de aceite e evidências; aprovação do proprietário quando necessária.
- [ ] 44.05 Radar de tecnologias e modelos locais, mudanças de mercado e requisitos regulatórios; propostas fundamentadas, sem instalação automática.
- [ ] 44.06 Revisão de desempenho, incidentes, dívida técnica, feedback e valor realizado; propor correção, simplificação ou aposentadoria.
- [ ] 44.07 Experimentos isolados, testes reproduzíveis, revisão independente e homologação PAPER antes de ativação autorizada.
- [x] 44.08 Atualização do Master Plan, inventário e histórico no mesmo commit/MR; validar IDs únicos e consistência em CI. Evidência técnica parcial: atualização documental ainda por `Atualizar-RacMasterCompleto.ps1`, validador `RAC.MasterCli/MasterEvidenceValidator.cs` em C#, workflow Windows, checagem local de 534 IDs; execução remota do CI ainda a confirmar.
- [ ] 44.09 Painel Web de melhorias: proposta, triagem, aprovada, planejada, em execução, homologada, rejeitada, adiada e aposentada; histórico auditável.
- [ ] 44.10 Revisão periódica proposta mensal e após incidentes relevantes; reavaliar prioridades, capacidade e benefícios, sem calendário de implantação fictício.

## Política permanente
Toda melhoria futura aprovada deve ser registrada no cronograma, com rastreabilidade, antes de implementação. Ideias não aprovadas ficam em backlog de avaliação, sem serem tratadas como entregas autorizadas. Não duplicar requisitos; criar novos IDs somente para lacunas reais. Preservar autoridade do proprietário, risco independente, orçamento externo de tokens R$ 0, IA local, segregação, revisão humana e autorização separada para produção ou operações financeiras. Nenhuma contratação paga, ordem REAL/TESTNET, transferência, saque, alavancagem, alteração unilateral de políticas ou autoelevação de privilégios. O processo não garante lucro nem autoriza execução autônoma de mudanças.

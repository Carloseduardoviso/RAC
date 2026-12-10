# RAC — Etapa 43.02: catálogo de estratégias, modelos e ferramentas (parcial)

Data: 2026-12-10. Implementação local em C# .NET 10: tools/RAC.MasterCli/MasterCapabilityCatalog.cs.

O catálogo reúne nove referências técnicas já existentes no repositório: quatro componentes de estratégias, dois de modelos e três de ferramentas. São referências a arquivos-fonte, não nove estratégias operacionalmente homologadas. A origem de cada item é rastreável pelo caminho do arquivo. Todos os itens têm estado REVISAO_HUMANA_PENDENTE, homologado=false e tradingAutorizado=false.

O comando catalogo exporta docs/RAC-MASTER-CATALOGO.json de maneira determinística; catalogo --check recusa saída desatualizada. Os testes xUnit verificam categorias, unicidade dos IDs, ausência de autorização financeira, ausência de homologação automática e rejeição de referências a arquivos inexistentes. A CI verifica a saída após build Release.

Comandos:
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- catalogo
dotnet run --project tools/RAC.MasterCli/RAC.MasterCli.csproj -- catalogo --check

Pendências: validar proveniência detalhada, versões e proprietários; expandir descoberta para outros modelos e ferramentas sem duplicar serviços existentes; vincular testes específicos de cada item, critérios mensuráveis de aceite, revisão independente e homologação isolada. Esta entrega não executa modelos, não instancia plugins, não concede permissões, não habilita negociações em PAPER/TESTNET/REAL nem altera políticas financeiras.

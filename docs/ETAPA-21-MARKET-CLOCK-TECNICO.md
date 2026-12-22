# Etapa 21.10-11 - Preparacao de Market Clock (incremento offline)

Base 46a7863. O inventario da Etapa 21 registra calendario de noticias e plano de agendamento de especialistas, mas nao um calendario de negociacao por mercado. O novo componente sera uma consulta de sessao prevista, independente de agentes, risco, correlacao e ordens.

Contrato proposto:
- snapshot de calendario por mercado e versao, com identificador de fonte e SHA-256 declarados pelo caller; metadados nao atestam autenticidade nem importacao oficial;
- periodo coberto em datas locais de fuso explicito, 1 a 366 dias, cada data presente exatamente uma vez, fechamentos declarados; sessoes e interrupcoes em instantes UTC explicitos, intervalos semiabertos;
- janela especial explicita e DST por TimeZoneInfo, sem presumir dias uteis ou horario oficial; sessoes que cruzem a meia-noite devem ser declaradas em janelas consecutivas por data local;
- janelas validas, ordenadas internamente, sem sobreposicoes; interrupcao contida em sessao; snapshot copia colecoes para impedir mutacao; fora da cobertura retorna desconhecido;
- estado de sessao prevista nunca significa disponibilidade real, atestacoes de fonte ou autorizacao de negociacao;
- sem alimentacao externa, sem worker, sem substituir scheduler, sem modificar controles de risco ou autorizar quaisquer ordens.

Testes escritos antes da implementacao: casos exclusivamente sinteticos (inclui DST de America/New_York, sem reproduzir calendario de corretora). Nenhuma homologacao ou calendario oficial comprovado.

## Evidencia de implementacao e testes

- RED: CS0246 por tipos ainda inexistentes, DOTNET_EXIT=1.
- GREEN Release, -m:2: 15/15 aprovados, zero falhas/skips, DOTNET_EXIT=0, 6 testes novos e 9 regressoes de scheduler, noticias e protocolo cientifico. Build dos projetos dependentes sem warnings.
- RacMarketClock valida identidade, SHA-256 canonico, fuso, cobertura completa, limite de 128 janelas por tipo/dia, UTC, intervalos nao vazios e sem sobreposicao, contencao de interrupcoes e copia de colecoes. Estado desconhecido fora do snapshot. Saida conserva metadados declarados e nao autoriza negociar.
- Fuso considera as regras presentes no SO, nao versiona a base TZDB/Windows; digest da fonte e versao declarados nao comprovam dados oficiais, assinatura, integridade da importacao nem persistencia. Nao presume calendario real, sessao ativa no provedor, atualizacao de interrupcoes ou conectividade. Catalogos oficiais, ingestao validada, persistencia, regras incomuns multi-fuso, reconciliacao, integracao 21.12 e homologacao continuam pendentes.
- Nenhuma mudanca operacional, IO externo, ordem ou politica de risco. Suite ampla depende de verificacao integrada separada.

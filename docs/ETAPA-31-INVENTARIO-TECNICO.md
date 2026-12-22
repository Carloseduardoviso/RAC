# Etapa 31 - Economia global: inventario tecnico e vintages macroeconomicos

Base 9e2dce8; 2026-12-22. Referencias: ETAPA-24-43-PLANO-DIRETOR.md, etapas 13/14/17/23. Nenhum dos seis IDs declarado homologado.

| ID | Cobertura localizada e lacuna |
|---|---|
| 31.01 | RebecaNewsCalendar/NewsEvidence, ResearchMarketRegime, RacEarlyWarningAssessment como insumos. Novo incremento: identidade e vintage de serie macro mensal/trimestral (juros/inflacao/atividade) no instante de disponibilidade, preservando revisoes sem look-ahead. Falta fonte oficial autenticada, formatos/metadata reais, cobertura Brasil/mundo. |
| 31.02 | RebecaNewsCalendar captura eventos, nao valores revisados. Novo contrato serve emprego/atividade de periodos fechados; falta sincronizar calendario oficial/release/fuso e custodia de anuncios, dados diarios/nowcasts. |
| 31.03 | RacFxCashExposurePlanning/ResearchMarketRegime e componentes de mercado. Falta serie historica reconciliada de commodities, moedas e liquidez por metodologia e fonte. |
| 31.04 | RebecaMarketEvidenceReader/ResearchSourceReliability. Falta cobertura politica/regulatoria verificavel, fontes independentes, licencas e revisao humana. |
| 31.05 | RacEarlyWarningAssessment, componentes 14/17/23. Falta ligar exposicoes empresariais declaradas e validacao de alertas sem inferencia causal ou acao. |
| 31.06 | Inventarios tecnicos existentes. Falta decomposicao formal, responsaveis, estimativas revisados, dependencia/custodia, teste integrado e aceite separado. |

## Incremento 31.01/02

Contrato offline para selecionar primeiro vintage e revisoes de valores macroeconomicos **declarados e sinteticos**. A identidade inclui serie/regiao/indicador/unidade/frequencia/ajuste/fonte; requer inicio e quantidade de periodos alinhados mensal ou trimestralmente. Nao faz conversao, mistura frequencias, estima tendencia, infere causa ou produz previsao. Apenas observacoes de periodos fechados (sem nowcast); data de publicacao nao basta, disponibilidade para o sistema deve ser posterior ou igual e nao pode ser futura no asOf. Revisao indisponivel e excluida antes da validacao, selecao e digest; nao pode invalidar snapshot historico. Metadados de outras series fora do pedido nao sao usados.

Para cada periodo exigido, deduplicar repeticao integral, exigir revisoes desde 1 sem lacuna e publicacao/disponibilidade monotonicamente crescentes, recusar conflito de revisao e metadados diferentes; escolher o maior vintage conhecido. Caso falte periodo ou linhagem, nenhum conjunto numerico parcial e emitido. Digest canonico liga premissas, recorte conhecido e achados; nao confirma origem, autenticidade, integridade real de artefato ou ausencia de vazamento na fonte. Dados atuais/externos, bancos, credenciais, ordens, alertas ativos, recomendacoes, aprovacao e mudanca de risco fora do escopo.

## Testes
- RED Release: CS0234/CS0246 (classe/contratos ausentes), DOTNET_EXIT=1, RAC-Stage31-RED.log; restauracao local concluida.
- GREEN Release: 27/27 aprovados (4 novos +23 regressoes), zero falhas/ignorados, 5,8820s, DOTNET_EXIT=0, RAC-Stage31-GREEN.log. Guard aguardou pico 80% e iniciou apos 57%/55%, RAM livre 9,06/8,75 GiB, sem testhost.
- Dados 100% sinteticos (vintage mensal 1,2/1,4 e trimestral 100), sem associacao a indicador oficial. Cobertura: publicacao anterior mas disponibilidade posterior ao recorte nao altera valores, achados ou digest passado; duplicatas e offsets equivalentes; revisoes faltantes/conflitantes, unidade/fonte divergente, periodo incorreto, origem de digest malformado; recusa conjunto parcial quando evidencias incompletas.
- Suite integral nao iniciada por coordenacao; nao houve coleta externa, analise de valores atuais, bancos, ordens, alertas ou alteracao operacional. Checklist mestre permanece inalterado.

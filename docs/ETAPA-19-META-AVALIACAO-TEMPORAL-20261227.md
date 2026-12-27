# Etapa 19.01–03/21 — Comparação temporal de meta-avaliações declaradas

Componente isolado anteriormente preparado em Stage19-MetaWindowComparison,
base inicial 8db53dcac0cd6d80942d4f168463adcbb73d245c. Revalidado sem
sobreposição na base 25c6b04f496d9444b13c3142cafb7af891e81fc8.
Continua ETAPA-19-INVENTARIO-TECNICO.md, sem declarar aceite integral.

## Escopo técnico

- Compara duas janelas declaradas e encerradas do mesmo tipo, candidato,
  baseline e conjunto canônico de casos. IDs de planos distintos e janelas
  não sobrepostas, manifesto/evidência válidos, até 10.000 casos por janela.
  Snapshot com contagem estável e sem reuso de evidências entre janelas.
- Reutiliza RacMetaEvaluation para cada janela. Lacunas de cobertura,
  evidência inválida, conflito temporal, reuso, violação de segurança,
  contradição, qualidade ou cobertura inferior ao baseline resultam
  em ABSTAIN, razões específicas por janela e ausência de métricas relativas.
  Preserva a regra de abstenção existente; não altera limiares ou elegibilidade.
- Somente quando ambas as avaliações declaradas são comparáveis, calcula
  candidato menos baseline (sucesso por caso, cobertura por caso, custo
  declarado por caso e latência média) nas duas janelas, e diferença das
  diferenças. Não agrega por utilidade implícita ou seleciona candidato.
- SHA256 canônico vincula manifestos, evidências e instante de avaliação,
  independente da ordem/offset dos registros equivalentes. Repetição da
  mesma suíte não é holdout independente, fonte custodiada ou medição real.
  IndependentEvidenceVerified, SelectionAuthorized e TradingAuthorized
  permanecem false.

## Evidência executável

Quatro testes específicos de comparação temporal e quatro regressões
do avaliador, oito de correlação, seis de calibração de previsões e quatro
de abstenção: **26/26 aprovados**, zero falhas/ignorados, VSTest 5,0379s,
exit0. Filtro RacMetaEvaluationTests, RacCorrelationIntelligenceTests,
ResearchForecastCalibrationTests, ResearchDecisionAbstentionTests.
Release compilado, zero erros, cinco avisos preexistentes em outros testes.
Restore apenas cache local de oito projetos, m:1, no-restore e
node reuse/shared compilation desabilitados na execução de testes.
Guard CPU59/4/10%, RAM livre10455620/10494844/10515684 KiB, ACTION0 e
seis candidatos ociosos estáveis. Testes exclusivamente puros/sintéticos,
sem SQL, rede, modelo, credencial, fonte externa, executor ou ordem.

Asserções confirmam evolução das diferenças relativas declaradas,
determinismo do digest após reordenação e offset equivalente, alteração do
digest/custo quando muda a evidência, abstensão sem diferenças diante de
janelas sobrepostas, IDs repetidos, sujeito/casos divergentes, reutilização,
caso ausente, janela aberta ou violação de segurança e três flags false.
O registro histórico de RED/GREEN de 22/12 refere-se ao meta-avaliador
original; não foi recuperado resultado RED específico dos quatro novos
testes temporais. A implementação preservada foi revalidada diretamente
pelo GREEN acima, sem afirmar nova reprodução RED. Suíte global não
executada neste incremento.

Evidência técnica consultiva local, não homologação de etapa 19.
Fonte autêntica, custódia, custos realmente medidos, identificação e
revisão independente, calibração de fontes reais, integração University/Brain,
modelos/arena operacionais, aprovação de ativação e homologação continuam
pendentes. Nenhuma mudança de risco, autorização financeira, configuração,
implantação ou operação real.

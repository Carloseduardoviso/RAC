# Etapa 23.22–23.23 — protocolo de coorte de calibracao consultiva

Base f0fac2e. Desenvolvimento isolado; nenhum gate operacional alterado.

## Motivacao e desenho

ResearchForecastCalibration fornece Brier, baseline e ECE, mas recebe rows sem identidade de evento, permite repeticao de uma mesma observacao e nao vincula baseline aos casos predefinidos. ResearchAbstentionAudit e a cadeia de custodia ja existentes permanecem intocados. Em vez de duplicar as metricas ou modificar a politica de risco, uma camada pura ResearchCalibrationCohort vincula uma tarefa binaria e versao do modelo, baseline e janela temporal a casos predeclarados e um digest canonico. A unidade e um evento-alvo por instante em tarefa; IDs e alvos unicos, entradas limitadas. Freeze deve anteceder janela. Cada caso exige exatamente uma row correspondente, previsao publicada apos inicio e antes do alvo, resultado publicado nao antes do alvo nem apos avaliacao, digests validos e flags declarados de origem/out-of-sample. O protocolo rejeita eventos extras, ausentes, repetidos ou conflitantes, versoes/tarefas divergentes, coorte ainda nao madura ou manifesto alterado. Nenhuma metrica parcial mascara perda das observacoes adversas.

Uma coorte estruturalmente completa reutiliza as metricas existentes, preservando negativas de baseline/calibracao. O digest e reproduzivel; nao prova quando o manifesto foi registrado, origem autenticada, independencia estatistica, ausencia de vazamento ou fonte documental verificada. Eventos temporalmente distintos podem ser correlacionados. IndependentEvidenceVerified e TradingAuthorized permanecem falsos. Nao libera revisao de estrategia, promocao, PAPER, TESTNET ou REAL. Nenhuma consulta externa, ordens, alteracao operacional ou persistencia.

## Plano de verificacao

RED dos novos testes; GREEN e regressao focal em ResearchForecastCalibration, ResearchDecisionAbstention, ResearchAbstentionAudit. Casos positivos e negativos, janela/publicacao, manifesto, duplicacao, perda seletiva, prova de origem declarada e estabilidade de digest. Aguardar janela de CPU autorizada antes de qualquer build.

Pendencias: preregistro autenticado e timestamp confiavel, fonte externa independente, validacao prospectiva e correlacao entre eventos, intervalos calibrados, integracao Confidence Engine/Brain/custodia e homologacao independente. 23.22–23.23 permanecem parciais.

## Evidencia em 22/12/2026

- RED Release: CPU 40/73, restore cache local exit 0; CS0246 classe ausente, dotnet exit 1.
- GREEN Release: CPU 28/4, 44/44 aprovados, exit 0; um aviso CS8602 corrigido sem alterar comportamento.
- GREEN final Release: CPU 31/54, 44/44 aprovados (10 novos e 34 regressoes focadas), zero falhas/ignorados, sem aviso/erro de compilacao C#, exit 0, 2,1094 s de testes.
- Regressao: ResearchForecastCalibration, ResearchDecisionAbstention, ResearchAbstentionAudit, RacCollectiveIntelligence e RacEarlyWarningAssessment.
- Revisao de seguranca: politica/estado existentes intocados; limites de colecao e caracteres de identidade, digest canonico SHA-256, falhas estruturais suprimem metricas, nenhuma IO, permissao, execucao ou conclusao financeira.
- Logs de auditoria local: stage23-cohort-red-20261222.log e stage23-cohort-green-final-20261222.log.
- Suite integral e integracao na main ficam a cargo da coordenacao.

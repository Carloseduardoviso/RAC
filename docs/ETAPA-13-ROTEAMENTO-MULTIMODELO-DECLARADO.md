# Etapa 13.01-03 - registro e roteamento multimodelo declarados

Base edf488f. Trabalho isolado. Lacuna: RacLocalOllamaGateway suporta pins
multiplos, mas o Runtime API materializa exatamente um modelo. Abordagem:
preservar o modo legado de um pin e oferecer registry imutavel opcional,
validado antes de qualquer chamada; somente tarefa ANA_CHECKLIST. Alternativa
de failover automatico ou mutacao de endpoint foi rejeitada: enfraquece
preflight explicito, capacidade single-flight e rastreabilidade.

## Contrato implementado

Config opt-in existente Specialists:AnaAdvisory:LocalChecklist:Enabled continua
desabilitada por padrao. Endpoint canonico numerico loopback permanece sob
validacao do gateway. Registro opcional Models com 1..16 indices canonicos
contiguos 0..N-1; cada entrada exige exatamente Name, Digest, Task,
QualityBasisPoints, LatencyMilliseconds, ContextTokens e CapacitySlots, sem
filhos ou campos extras. Nome e digest usam o mesmo contrato local pinado.
Aliases de modelo sem distinguir caixa sao rejeitados; misturar Model/ModelDigest
legados com Models e erro. Dados de qualidade, latencia e capacidade sao
declaracoes do operador, nao benchmark ou telemetria autenticada.

Task ANA_CHECKLIST somente; qualidade declarada 0..10000, latencia 1..120000 ms,
contexto 256..8192, slots 0..1. Elegivel somente qualidade positiva, latencia
declarada <=10000 ms, contexto >=1024 e slot 1. Ordenar maior qualidade,
menor latencia, nome ordinal. Nenhum elegivel: indisponivel sem socket.
Sem fallback para candidato inferior quando o escolhido estiver indisponivel,
ocupado, nao verificado ou retornar resposta invalida. Readiness e POST
consultivo compartilham o mesmo gateway single-flight, mesmo pin e limites
10 s, 1024/128; nao mudam DTO ou flags operacionais.

Runtime captura snapshot e revalida configuracao no ingresso/final; qualquer
mudanca do cadastro bloqueia uso de snapshot antigo. Owner-only e CSRF
inalterados; nenhum modelo/endpoint/prompt arbitrario pelo cliente. Readiness
mostra apenas tag selecionada, nao inventario bruto, digest ou qualidade como
verificada. Painel de administracao integral, persistencia de benchmark,
origem/licencas, outros tipos de tarefa, fila e cache continuam pendentes.
Sem download, instalacao de modelo, inferencia real, deploy ou operacao.

## Verificacao planejada

TDD HTTP com fake Ollama loopback: dois pins, melhor segundo selecionado e usado
unicamente; ausencia desse pin nao faz fallback; latencia/contexto/capacidade
declarados insuficientes escolhem somente outro candidato elegivel a priori;
desempate ordinal; mistura, cloud, digest invalido, alias, campo inesperado,
indice ausente, quantidade, tarefa desconhecida, registro inelegivel e filhos
rejeitados antes de socket; alteracao durante GET nao publica resultado.
Regressao API/gateway/advisory e guard de arquitetura. Nenhum banco real.

## Evidencia de verificacao isolada

- RED: PID 31132, 17 testes; 7 falhas esperadas e 10 controles aprovados.
- GREEN inicial: PID 25800, 116 aprovados, zero falhas ou ignorados.
- GREEN final: PID 34308, Release .NET 10, 117 aprovados, zero falhas ou
  ignorados, exit 0; filtro RacAnaLocalChecklistHttpTests,
  RacLocalAdvisoryServiceTests, RacLocalOllamaGatewayTests e
  MasterArchitectureGuardTests; restore anterior somente em cache.
- Gateway recebe exclusivamente o pin selecionado, nao os demais pins do
  cadastro; nenhum fallback automatico. Revogacao da configuracao durante
  ensaio bloqueia publicacao do recibo, sem alegar cancelar inferencia ja
  enviada nem revalidar sessao persistida em voo. A identidade e validada
  no ingresso conforme politica existente.

Os testes usam fixtures sinteticas locais: nao comprovam licenca, medicao
real de qualidade/latencia/capacidade, disponibilidade dos modelos ou
homologacao operacional multimodelo. A etapa 13.01-03 continua parcial.
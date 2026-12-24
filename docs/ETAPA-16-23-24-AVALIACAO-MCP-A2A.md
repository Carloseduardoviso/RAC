# Etapa 16.23-24 - Avaliacao de interoperabilidade local (23/12/2026)

Base: 7fbacd3. Escopo: avaliar necessidade de MCP e A2A sem instalar, chamar
servicos, abrir sockets, emitir credenciais, executar agente ou ampliar acesso.
Esta e uma decisao arquitetural preliminar, nao um resultado de homologacao,
comparacao de protocolos externos ou afirmacao de licenca/compatibilidade.

## Evidencia existente

| Artefato | O que efetivamente oferece | Limite |
|---|---|---|
| RacAgentCommunication | Rotas por hierarquia, tipo, correlacao e limite de conteudo (4096 caracteres); avisos de custodia restritos | Declaracao de remetente nao e autenticacao |
| RacVersionedAgentEvent V1 | ID deterministico, digest de payload, sequencia e lote por destinatario (maximo de 100; 1000 entradas) | Digest nao autentica identidade nem concede execucao; sem transporte |
| RacAgentEventOutbox / RacSqlAgentEventOutboxStore | Checkpoint serializavel, limite 1000, tentativas 3, lease/retry e CAS de revisao | Identidade/entrega/runtime nao homologados; dbo fora da role runtime |
| RacAtomicAgentEventProducer | Report declarado, mensagem e checkpoint na mesma transacao, replay exato com historico | Sem caller operacional e sem identidade autenticada |
| RacAgentAuthenticationHandler | Identidade via credencial vigente e competencias em politicas de autorizacao | Nao equivale a autorizacao de uma ferramenta MCP ou delegacao A2A |

## Decisao 16.23 - MCP

Nao adotar ainda. Nao existe necessidade documentada de ferramenta externa
que a API local, gateway ou contrato existente nao atenda de forma segura.
Antes de um piloto, definir um unico caso de uso, beneficio mensuravel vs
API atual e versao/licenca/distribuicao verificadas. A fronteira proposta
e read-only por padrao, ferramentas literais em allowlist, schemas estritos
e limitados, identidade e competencia verificadas na chamada e no resultado,
saida minima, prazos/limites de tamanho e chamadas. Documento, texto de modelo,
metadado de ferramenta e resposta de servidor sao dados nao confiaveis, nunca
instrucoes que ampliam acesso. Negar execucao de comandos soltos, SQL arbitrario,
credenciais, arquivos fora do escopo, egress nao autorizado, alteracao financeira
ou de risco. Efeitos externos requerem autorizacao distinta e trilha auditavel.
Validar isolamento e falhas antes de conectar servidor real.

## Decisao 16.24 - A2A

Nao duplicar a mensageria local. Um piloto de interoperabilidade so se justifica
com uma contraparte externa identificada e um contrato que nao caiba no V1 atual.
Reusar rota por papel, CorrelationId, sequencia, digest, CAS e idempotencia.
A adaptacao deve vincular interlocutor autenticado a identidade e capacidade,
nao conceder delegacao transitiva. Limitar profundidade/hops, tentativas,
prazo, chamadas, concorrencia e tamanho; rejeitar ciclos, mensagens repetidas
com conteudo divergente, destinatario diferente e versao desconhecida. Nenhum
retry/encaminhamento cria nova autoridade. Provar revogacao, reconciliacao
e custodia independente de entrega; preservar a separacao do outbox e runtime.

## Gates para reavaliar

- 16.22: habilitar produtor/consumidor somente apos desenho de identidade e menor privilegio, ACL objeto-especifica e teste isolado autorizado.
- Escolher um caso MCP/A2A que demonstre diferenca concreta contra API/outbox V1; medir latencia, recursos, falhas, operacao e esforco de manutencao.
- Validar versao, licenca, integridade, suporte, egress e compatibilidade de qualquer implementacao escolhida, mediante escopo autorizado.
- Executar testes de contrato/isolamento/ataque de dados nao confiaveis e prova real controlada, sem ordem financeira, antes de aceite independente.

O codigo e os testes existentes sustentam a avaliacao documental; nenhuma
nova dependencia, protocolo de transporte, permissao ou configuracao foi
introduzida. Nenhum checkbox foi marcado. Homologacao e beneficio real pendentes.

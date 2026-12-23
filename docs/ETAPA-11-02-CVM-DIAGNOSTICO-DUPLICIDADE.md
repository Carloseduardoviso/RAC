# Etapa 11.02/11.07 - subtipo fechado de duplicidade CVM

Base 88c4b67. Consulta diagnostica publica unica autorizada anterior, log stage11-cvm-diagnostic-live-once.log: REJECTED / Duplicate, 858ms, dotnet exit1, nenhum hash/contagem/timestamp parcial, flags falsas. Consentimento consumido. A categoria prova CNPJ normalizado ou CD_CVM repetido, nao identifica registro, qual chave, ou se os seis campos semanticos coincidem. Nenhuma nova leitura autorizada neste incremento. Nao relaxar unicidade nem inferir ticker/ISIN, mercado, preco ou negociabilidade.

## Desenho sem novos dados

Parser atual ja tem seenCnpj e seenCode, lista bounded rows dos seis campos empresariais permitidos (CNPJ normalizado, codigo CVM inteiro, status, tres datas opcionais) e current row com os mesmos campos materializados. Outros campos de contato/PII continuam descartados sem strings. Apos validar identidade, consultar ambos sets antes de Add:

- apenas CNPJ ja visto: DuplicateIdentity; apenas codigo ja visto: DuplicateCode;
- ambos vistos, sem par anterior: DuplicateCrossKey (duas chaves de registros diferentes);
- ambos vistos com par anterior: localizar registro na lista ja existente uma unica varredura bounded <=10 mil; validar somente status/datas current com mesmas regras existentes; igualdade do record semantico normalizado => DuplicateExact, diferenca valida => DuplicatePairConflict;
- par repetido com metadados current invalidos, ou classe nao determinavel com seguranca: Duplicate generico, preserva precedencia original de duplicidade. Nao se afirma que todos os bytes ou contatos sejam iguais. Mesmo par que difere apenas em campo descartado pode ser DuplicateExact quanto aos seis campos e permanece recusado.

Nenhuma lista adicional, persistencia, log de registros/linha/valores, raw, dados pessoais ou retorno parcial. Enum novos valores anexados sem renumerar antigos; smoke mesmo wire FailureReason seguro, REJECTED e campos agregados nulos. Validacao de identidade antes de duplicidade, sintaxe antes de identidade, limite/idade/deadline/cancelamento e todos casos de aceite originais iguais. Todos os subtipos continuam falhando integralmente; nao deduplicar, selecionar versao, ignorar registro ou habilitar ingestao.

## TDD offline preparado

Fixture real do reader com handler falso, dez casos: semantic exact e normalizado, identidade e codigo, cross-key, pair status/date conflict, pair metadata invalida mantendo Duplicate, identidade invalida antes da duplicidade. Assert uma chamada, result REJECTED, enum esperado e sem hash/timestamps/contagem/flags/dados privados. Regressao reader/smoke/default skip, catalogo, Binance/Broker. Aguardar slot para RED/GREEN; nenhuma GET real adicional. Homologacao da fonte permanece pendente.

## Evidencia offline executada

- RED: segunda amostra CPU97 resetou guard; duas consecutivas autorizadas CPU43/48 RAM10866668/10814344 KiB. Restore cache0, Release -m:2 serial, 7/10 falharam exatamente subtipo esperado versus Duplicate anterior, 3/10 passaram (metadados repetidos invalidos e identidade invalida confirmaram guard original), dotnet exit1, suite8.1174s. Log stage11-cvm-duplicate-red.log.
- GREEN: CPU42/37 RAM10541760/10715248 KiB, Release -m:2 serial, 81/82 aprovados (10 novos e 71 regressoes), 1 skip live real por opt-in ausente, zero falhas, exit0, suite3.7718s. Avisos anteriores CS8620 University e xUnit2031 Archive. Log stage11-cvm-duplicate-green.log.
- Revisao diff: enum append, helper de metadata reutiliza exatamente validacoes status/datas originais, mesma identidade/sintaxe/limits/freshness/source/deadline, varredura uma vez do vetor existente bounded, nenhuma copia/retencao adicional de registros; nova instancia current apenas temporaria para comparar record semantico. Todos caminhos duplicados lancam FormatException tipada de mensagem fixa, sem dados/inner. Categoria generica para metadata invalida conserva precedencia. Cancelamento caller continua propagado. Smoke wire inclui somente reason fixo, null para hash/count/time; nenhuma permissao nova.
- Nenhuma GET real executada neste incremento. Persistencia, API/DI, DB, dados de contato, operacao financeira, deploy e branch main intactos. Ultimo resultado real ainda Duplicate; subtipo especifico nao comprovado ate outra leitura unica explicitamente autorizada. Mesmo DuplicateExact nunca e aceito ou deduplicado neste incremento.

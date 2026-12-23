# Etapa 11.02/11.07 - diagnostico real de aspas e contrato CVM

## Evidencia autorizada

Unica leitura publica do teste opt-in do commit ec2584adf88a1a50f1a5486757e4b3241d59afb2 (RAC.Tests.dll B3530F988ABC43BCE0028CB3268EC463DFBAD8E7B933BA4AE1D43435AFF260CD; RAC.Infrastructure.dll 7F80061323C30762037E786792A31D0BC92B38CAFE830A070AAFAD640AE189EE). Guard CPU 4%/10%, RAM 9041300/9013496 KiB, PID 23704. Resultado REJECTED, FailureReason CsvSyntax, CsvSyntaxDetail UnexpectedQuote. Teste 782 ms, suite 2.5987 s, DOTNET_EXIT=1. Todos timestamps, contagens, hashes de dados nulos; ListingVerified=false, TradingAuthorized=false. PROCESS_CONSENT_REMOVED e ausencia do opt-in confirmados. Log stage11-cvm-syntax-diagnosis-live-once.log SHA256 366D1F3E49B3A8D5F8423F88AA86ACF62714D4E52E7F92A29E06119EAC2D83E5. Nenhuma nova consulta ao CSV, nenhuma linha/identificador/contato ou artefato fonte persistido.

UnexpectedQuote significa exclusivamente aspa dupla encontrada dentro de campo cujo primeiro byte nao era aspa, segundo a gramatica do parser. Nao identifica campo, linha, valor, codificacao, causa a montante nem a validade de outros registros. Nao prova que o publicador admite aspas literais nesse contexto.

## Revisao de especificacao publica (sem CSV)

- [Cias Abertas: Informacao Cadastral](https://dados.cvm.gov.br/dataset/cia_aberta-cad): publicacao diaria de dados cadastrais do ultimo dia util; ODbL. Lista dicionario de dados e recurso CSV, nao especifica escapamento/aspas/dialeto.
- [Metadados do recurso CSV](https://dados.cvm.gov.br/dataset/cia_aberta-cad/resource/2391143f-1423-48a5-9f6a-423245aca362): formato CSV e MIME text/csv, ativo. Nao documenta delimitador, charset ou escapamento; nenhum link de download do arquivo acionado.
- [Metadados do dicionario TXT](https://dados.cvm.gov.br/dataset/cia_aberta-cad/resource/f51d2be3-f521-4b79-ac76-d8319c86c86c): dicionario de colunas, metadados 15/09/2022. O TXT direto nao estava acessivel pela pesquisa web; o dicionario antes revisado via RDC foi documentado em ETAPA-11-02-CVM-METADADOS-CADASTRAIS.md e descreve os campos/tipos, nao estabelece a gramatica de aspas.
- [Termos de Uso e Politica de Privacidade do Portal CVM](https://dados.cvm.gov.br/about), publicados 05/08/2024: dados fornecidos sem garantia de compatibilidade, disponibilidade continua ou tempestividade. Nao ha especificacao de sintaxe CSV na pagina. Manter atribuicao a CVM e licenca aplicavel.
- [RFC 4180, secao 2, itens 5-7](https://www.rfc-editor.org/rfc/rfc4180.html#section-2): referencia informativa geral, nao contrato proprio da CVM. Campos nao delimitados nao admitem aspas internas; quando delimitados, aspas internas sao escapadas por duplicacao. Essa regra e coerente com o ramo estrito do RAC, mas a RFC usa virgula e nao prova que o fornecedor CVM adota essa ou outra variante.

Pesquisa de documentos oficiais nao encontrou especificacao CVM que autorize uma aspa interna literal em campo nao delimitado nesse recurso. Isso nao equivale a provar inexistencia absoluta de tal documento.

## Decisao técnica

Nao alterar parser, ignorar aspas, sanitizar entrada, reconstituir linhas, ativar fallback ou aceitar resultados parciais. A leitura rejeitada demonstrou protecao correta, nao homologacao da fonte. Antes de considerar uma variante de gramatica, obter especificacao do fornecedor para delimitador, codificacao, quoting/escaping, multiline e nulidade ou fixture sinteticamente sanitizada verificavel; revisar ambiguidade de fronteiras sem enfraquecer schema, identidade, datas, status, unicidade/conflicts, bytes/linhas, privacidade, deadlines ou proveniencia e testar offline. Nenhuma nova sondagem automatica. Sem contato externo enviado, build adicional, DB, ordens, risco, deploy ou push. Etapas 11.02/11.07 continuam parciais.
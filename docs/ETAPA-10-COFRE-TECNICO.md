# Etapa 10.04 - Primitiva de cofre multiconta (incremento parcial)

Foi implementado BrokerReadOnlyCredentialVault, exclusivamente como componente local de infraestrutura. Reutiliza a dependencia Windows DPAPI CurrentUser ja empregada nos cofres legados Binance; nenhum servidor, endpoint, conta real ou credencial operacional foi configurado.

- Arquivo cifrado e entropia DPAPI vinculados a provedor canonico, GUID da conta, ambiente e finalidade read-only.
- PAPER rejeita credenciais privadas. Chaves privadas jamais sao necessarias para a leitura publica PAPER.
- Limites de tamanho; gravacao da cifra em arquivo temporario exclusivo, flush e substituicao atomica no mesmo diretorio; buffers internos limpos apos uso.
- A leitura falha se o arquivo estiver ausente, invalido, acima do limite ou se a cifra for copiada para outro escopo; a memoria retornada requer descarte explicito via BrokerCredentialLease.Dispose. ToString nao exibe a credencial.
- RevokeLocal exclui apenas o envelope local, nao revoga uma chave na corretora.
- Windows apenas; rejeita ponto de reanalise no diretorio/arquivo verificado. O caminho precisa vir de configuracao confiavel do servidor, nunca da interface.

## Limitacoes bloqueantes para homologacao 10.04

Faltam cadastro persistente e identidade de conta real; autorizacao e auditoria da administracao; validacao de campos e permissoes especficas por corretora; estrategia de ACL e seguranca do diretorio e ancestrais; recuperacao/backup de DPAPI e identidade do servico; reconciliacao de rotacao/revogacao com a corretora; integracao com API protegida e tela sem devolucao de segredo; homologacao individual. O cofre novo nao esta registrado em DI nem acessivel via API, e nao substitui os cofres Binance legados. Nao habilita envio de ordens TESTNET/REAL nem qualquer conectividade. A primitiva read-only nao prova que permissao de chave externa seja read-only; isso depende da futura validacao do provedor.

Os testes locais utilizam bytes aleatorios descartaveis exclusivamente em diretorio temporario, com limpeza no encerramento. Nenhum valor de credencial real foi lido, salvo, transmitido ou empregado.

## Evidencia

RED inicial: compilacao falhou por inexistencia de BrokerReadOnlyCredentialVault. GREEN final Release em Windows: 24 testes selecionados aprovados, zero falhas, zero skips, exit 0 (3 casos novos de cofre e 21 do incremento anterior). Build dos projetos dependentes concluido sem warnings novos. Os casos exercitam rejeicao PAPER, cifra sem trecho de payload, leitura, rejeicao de copia do blob entre contas, isolamento de provedor/ambiente, substituicao, revogacao local e descarte de memoria.

## Hardening de caminhos (revisao posterior)

A verificacao passou a percorrer cada componente existente da raiz ao arquivo, usando atributos sem chamar File.Exists em descendentes antes de validar seus pais. Reparse points em qualquer componente bloqueiam a operacao; IsConfigured retorna falso em caminho bloqueado ou inacessivel. Antes de criar diretorios, abrir envelope, substituir arquivo e limpar temporario, o caminho e examinado novamente. Caminhos UNC e de dispositivo nao sao aceitos; a configuracao deve indicar unidade local confiavel.

Teste RED em Windows: 2 falhas observadas com junctions reais em diretorio temporario (raiz do cofre e ancestral intermediario), pois IsConfigured era verdadeiro em caminho redirecionado. GREEN final Release, -m:2: 26 testes selecionados aprovados, zero falhas, zero skips, exit 0. Os testes exercitam bloqueio de IsConfigured, Load, Save e RevokeLocal, preservacao do envelope de destino e ausencia de criacao atraves de ancestral redirecionado. Junctions temporarias sao removidas. Nenhuma ACL operacional foi alterada.

As verificacoes de atributos reduzem o risco de redirecionamento persistente, mas nao sao uma garantia atomica contra corrida entre verificacao e abertura/rename. ACLs restritas e revisao da identidade do servico e diretorio continuam bloqueantes para uso operacional.

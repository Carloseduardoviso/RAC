# Etapa 02.17 - prova de readiness numerico SQL2022 sem dados

Teste independente apos timeout de sqlcmd localhost no SQL isolado. Mesmo image pinada SQL2022 Linux sha256:4525e3efac9f3e241cb003bb2ff2a82818b502f37e12049d788b1a9fa7e13b7f, local e Config.Volumes=null. Script default PLAN_ONLY; Execute exclusivamente container GUID sintetico network none, --pull never, CPU2/mem3g, nenhum mount/volume/bind/porta, password SA sintetico efemero. Sem caminho de backup, decrypt, restore, dados reais, migrations, API/Worker ou alteracao de infraestrutura existente. Guard host pre8GiB, CPU<80, disco10GB, zero acoes e delta workers duas amostras. Mesmo transporte shell/policy do runner proposto: sqlcmd -S tcp:127.0.0.1,1433, somente SELECT 1 literal, deadline monotonic180s e timeout max8s por tentativa, categorias fechadas.

## Evidencia

14/14 guards offline: parser, plan only, ausencia fonte/decrypt/restore/mount, numeric literal, categorias, recurso/isolamento/mount/port/label negativos e cleanup identidade. Runner SHA D4EB8F3F88A8CADD6634FB9F217DB51C3B9E4CA5521931854E6C92BBE777809D; guards SHA67DE5CE8B6FAB4385D70A6551656C727D4F2CBECD2CDE26B7BEEBFD85572FDAA.

PID21152, GUID3cf97e3f0c8a487cbf317a10d9711c16: preflight CPU14/7/10, RAM~8.53GiB, disco156GB, zero acoes/8 workers ociosos. TIMEOUT tentativa1, READY tentativa2, SQL2022_NUMERIC_SELECT1_OK, 8188ms fase readiness, exit0. Cleanup container removido, sem volumes/mounts, nove IDs/images/start/health e flags financeiras originais inalteradas. Nenhuma leitura/copia/decriptacao de backup ou consulta a dados reais.

Prova corrige transporte readiness com endpoint numerico no engine/isolamento especificados; nao estabelece a causa precisa do timeout localhost, nem comprova restore/upgrade de copia real. A tentativa LocalDB anterior copiou backup e falhou no RESTORE do destino, consentimento de copia consumido. Proxima tentativa de copia SQL2022 exige nova autorizacao explicita. Nao habilitar ordens ou executar migrations operacionais.

Regressao main d43d329: restore apenas cache local NuGet; build Release sem avisos/erros, 52 guardas C# aprovadas (30 privadas +22 historicas), PID14764 exit0. Nenhuma instancia ou copia criada nesta regressao.

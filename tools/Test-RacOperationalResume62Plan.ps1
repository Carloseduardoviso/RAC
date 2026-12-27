#Requires -Version 7.0
$ErrorActionPreference='Stop';Set-StrictMode -Version Latest
$p=Join-Path $PSScriptRoot 'Invoke-RacOperationalResume62.ps1'
$h=(Get-FileHash -LiteralPath $p).Hash
$id='d1170ef0217e3ee5ebd3cb6c36db345205ca2d3d4f1e21486a054618eae30a07'
function Check([bool]$ok,[string]$name){if(!$ok){throw "FAILED $name"};"PASS $name"}
$r=& $p;Check ($r.Mode -ceq 'PLAN_ONLY' -and $r.NoRealOrders -and $r.NoTestnet) 'inert resume plan'
foreach($c in @(
 @{Mode='PlanOnly';ConfirmResume=$true},
 @{Mode='RecoverOriginal49';RunId=('a'*32);TargetSqlContainerId=$id;ExpectedScriptSha=$h},
 @{Mode='StartCandidate62';RunId=('a'*32);TargetSqlContainerId=('a'*64);ExpectedScriptSha=$h;ConfirmResume=$true},
 @{Mode='StartCandidate62';RunId=('a'*32);TargetSqlContainerId=$id;ExpectedScriptSha=('A'*64);ConfirmResume=$true}
)){
 $bad=$false;try{& $p @c|Out-Null}catch{$bad=$true};Check $bad 'reject invalid resume scope before transport'
}
$s=[IO.File]::ReadAllText($p)
Check ($s -match 'Check-Db 49 ''500E9A580F4EA2A6E574F5AD905418D566120ED3A80EE2FB4263421B66E329BB'' 65' -and $s -match 'Check-Db 62 ''8D804A457C6F76CF063231A3471BE572B0ACC006BF36767280436FA85F3608F0'' 82' -and $s -match 'Get-HistoryCheck \$n \$h') 'exact 49/62 history and count via pinned module'
Check ($s -match 'DBCC CHECKDB' -and $s -match "user_access_desc='MULTI_USER'" -and $s -match 'Resume writer competition') 'DBCC multi-user and no competing sessions'
Check ($s -match 'Partial recovery after transaction intent refused' -and $s -match 'Check-Db 49.+-PartialOriginal' -and $s -match 'if\(!\$states.web\)\{Invoke-CopyDocker @\(''start'',\$web\)' -and $s -match 'Graceful stop request still pending') 'partial recovery only preintent and Web if stopped'
Check ($s -match 'Commit markers refused' -and $s -match 'Candidate protected digest mismatch' -and $s -match 'ORDER_STATE_SHA' -and $s -match 'EXTERNAL_ACL_SHA') 'candidate committed evidence and protected digests'
Check ($s -match "'up','-d','--no-deps','--no-build','--pull','never'" -and $s -match 'Start-Candidate ''api'' \$api;Start-Candidate ''web'' \$web' -and $s -notmatch '(?i)WITH REPLACE|compose\s+down|system\s+prune') 'candidate only API then Web no global operation'
Check ($s -match 'realOrdersEnabled' -and $s -match 'testnetOrderEnabled' -and $s -match 'Anonymous denial proof missing' -and $s -match 'OTHER_SEVEN_UNCHANGED') 'health flags anonymous denial and unchanged seven'
Check ($s.Contains('$overlayArgs=$a+@(''-f'',$script:files[5][0],''-f'',$script:overlays.web[0])') -and $s.Contains('Protected DP overlay changed Web or volume identity.') -and $s.Contains('rac-isolated_api-dpkeys-encrypted-37640362ecf8') -and $s.Contains('$candidateJson=ConvertTo-Json $c -Depth 100 -Compress') -and $s.Contains('-cne $candidateJson') -and $s.Contains('-cne $hash') -and $s.Contains('$b=$overlayArgs')) 'protected existing DP overlay with unchanged Web JSON/hash'
'OPERATIONAL_RESUME_PLAN_PURE_TESTS_OK'

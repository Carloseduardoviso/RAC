#Requires -Version 5.1
Set-StrictMode -Version Latest
function Split-RacSqlBatches([Parameter(Mandatory)][string]$Sql) {
 if([string]::IsNullOrWhiteSpace($Sql)){throw 'Empty SQL.'}
 $state='code';$depth=0;$lineNumber=0;$start=1;$ordinal=0
 $builder=New-Object Text.StringBuilder
 foreach($line in [regex]::Split($Sql,'(?<=\n)')){
  $lineNumber++
  if($state -eq 'code'){
   if($line -match '^\s*(?i:GO)\s*(?:--[^\r\n]*)?\r?\n?$'){
    $text=$builder.ToString()
    if([string]::IsNullOrWhiteSpace($text)){throw 'Empty GO batch.'}
    $ordinal++
    [pscustomobject]@{Ordinal=$ordinal;StartLine=$start;Text=$text}
    [void]$builder.Clear();$start=$lineNumber+1;continue
   }
   if($line -match '^\s*(?i:GO)\b'){throw 'Unsupported GO marker.'}
   if($line -match '^\s*(:|!!)'){throw 'SQLCMD directive denied.'}
  }
  [void]$builder.Append($line)
  for($i=0;$i -lt $line.Length;$i++){
   $ch=$line[$i]
   $next=if($i+1 -lt $line.Length){$line[$i+1]}else{[char]0}
   switch($state){
    'code' {
     if($ch -eq "'"){$state='string'}
     elseif($ch -eq '-' -and $next -eq '-'){$state='line';$i++}
     elseif($ch -eq '/' -and $next -eq '*'){$state='block';$depth=1;$i++}
     elseif($ch -eq '['){$state='bracket'}
     elseif($ch -eq '"'){$state='quoted'}
    }
    'string' {if($ch -eq "'" -and $next -eq "'"){$i++}elseif($ch -eq "'"){$state='code'}}
    'line' {if($ch -eq [char]10){$state='code'}}
    'block' {
     if($ch -eq '/' -and $next -eq '*'){$depth++;$i++}
     elseif($ch -eq '*' -and $next -eq '/'){$depth--;$i++;if($depth -eq 0){$state='code'}}
    }
    'bracket' {if($ch -eq ']' -and $next -eq ']'){$i++}elseif($ch -eq ']'){$state='code'}}
    'quoted' {if($ch -eq '"' -and $next -eq '"'){$i++}elseif($ch -eq '"'){$state='code'}}
   }
  }
  if($state -eq 'line'){$state='code'}
 }
 if($state -ne 'code'){throw 'Unterminated SQL lexical state.'}
 if(![string]::IsNullOrWhiteSpace($builder.ToString())){throw 'Unterminated final GO batch.'}
}
function Get-RacPinnedMigrationBatches([Parameter(Mandatory)][string]$Sql){
 $batches=@(Split-RacSqlBatches $Sql)
 if($batches.Count -ne 39){throw 'Expected history setup plus 38 migration batches.'}
 $ids=New-Object 'System.Collections.Generic.List[string]'
 $rows=New-Object 'System.Collections.Generic.List[object]'
 $pattern="(?is)INSERT\s+INTO\s+\[__EFMigrationsHistory\]\s*\(\[MigrationId\],\s*\[ProductVersion\]\)\s*VALUES\s*\(N'(?<id>\d{14}_[A-Za-z0-9_]+)',\s*N'10\.0\.5'\)"
 foreach($batch in $batches){
  $found=[regex]::Matches($batch.Text,$pattern)
  if($batch.Ordinal -eq 1){
   if($found.Count -ne 0 -or $batch.Text -notmatch '(?i)CREATE TABLE \[__EFMigrationsHistory\]'){throw 'Unexpected history setup batch.'}
   $id='HISTORY_SETUP'
  }else{
   if($found.Count -ne 1 -or $batch.Text -notmatch '(?im)^\s*BEGIN TRANSACTION;' -or $batch.Text -notmatch '(?im)^\s*COMMIT;'){throw 'Migration batch marker or transaction mismatch.'}
   $id=$found[0].Groups['id'].Value
   $ids.Add($id)
  }
  $rows.Add([pscustomobject]@{Ordinal=$batch.Ordinal;StartLine=$batch.StartLine;MigrationId=$id;Text=$batch.Text})
 }
 $sha=[Security.Cryptography.SHA256]::Create()
 try{$hash=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($ids -join [char]10)))).Replace('-','')}finally{$sha.Dispose()}
 if($ids.Count -ne 38 -or $hash -ne 'C95E2AD89DEDE90F85F71C847B18C311A4A903EF901C7BECD7AE2FFF421C0358'){throw 'Pinned migration inventory mismatch.'}
 return $rows.ToArray()
}
Export-ModuleMember -Function Split-RacSqlBatches,Get-RacPinnedMigrationBatches

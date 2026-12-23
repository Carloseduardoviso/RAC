#Requires -Version 5.1
function Assert-RacSchemaTriggerBatches([string]$Sql) {
 # SQL Server requires a direct CREATE TRIGGER to be the first statement in its
 # batch. EXEC(N'CREATE TRIGGER ...') is a separate dynamic SQL batch and valid.
 $triggerPattern='(?im)^\s*CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b'
 foreach($batch in [regex]::Split($Sql,'(?im)^\s*GO\s*(?:--[^\r\n]*)?\r?$')){
  if($batch -match $triggerPattern -and $batch.TrimStart() -notmatch '(?i)^CREATE\s+(?:OR\s+ALTER\s+)?TRIGGER\b'){
   throw 'Direct CREATE TRIGGER is not first in SQL batch.'
  }
 }
}

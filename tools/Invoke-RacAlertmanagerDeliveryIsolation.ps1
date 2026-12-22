[CmdletBinding()]
param([switch]$Execute)
$ErrorActionPreference = 'Stop'
if (-not $Execute) { throw 'Explicit -Execute required for isolated container drill.' }

# Fixed local images only. No SMTP, host ports, external destinations or operational mounts.
$amImage = 'prom/alertmanager:v0.28.1'
$receiverImage = 'caddy:2-alpine'
$id = [guid]::NewGuid().ToString('N')
$network = "rac-stage02-alert-$id"
$am = "rac-stage02-am-$id"
$receiver = "rac-stage02-sink-$id"
$labelKey = 'com.rac.stage02.drill'
$label = "$labelKey=$id"

function Invoke-DrillDocker([string[]]$Command) {
    $previous = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $lines = @(& docker @Command 2>&1)
        $exit = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previous }
    if ($exit -ne 0) { throw "Docker drill command failed ($exit): $($Command[0]) $($lines -join [Environment]::NewLine)" }
    @($lines | ForEach-Object { $_.ToString() })
}

$null = Invoke-DrillDocker @('image','inspect',$amImage)
$null = Invoke-DrillDocker @('image','inspect',$receiverImage)
$directory = Join-Path ([IO.Path]::GetTempPath()) "rac-stage02-alert-$id"
$null = New-Item -ItemType Directory -Path $directory
$utf8 = New-Object Text.UTF8Encoding($false)
$yaml = @"
route:
  receiver: discard
  group_by: [alertname, severity]
  group_wait: 1s
  group_interval: 2s
  repeat_interval: 1h
  routes:
    - receiver: synthetic
      matchers:
        - 'alertname="RacServiceUnavailable"'
        - 'severity="critical"'
        - 'drill_id="$id"'
receivers:
  - name: discard
  - name: synthetic
    webhook_configs:
      - url: 'http://${receiver}:8080/synthetic'
        send_resolved: true
"@
$shell = @'
#!/bin/sh
set -eu
IFS= read -r request || exit 1
request=$(printf '%s' "$request" | tr -d '\r')
[ "$request" = "POST /synthetic HTTP/1.1" ] || exit 1
length=""
while IFS= read -r line; do
    line=$(printf '%s' "$line" | tr -d '\r')
    [ -n "$line" ] || break
    case "$line" in
        [Cc]ontent-[Ll]ength:*) length=$(printf '%s' "${line#*:}" | tr -d ' ');;
    esac
done
case "$length" in ''|*[!0-9]*) exit 1;; esac
[ "$length" -gt 0 ] && [ "$length" -le 65536 ] || exit 1
temp=$(mktemp /tmp/capture.XXXXXX)
trap 'rm -f "$temp"' EXIT
dd bs=1 count="$length" of="$temp" 2>/dev/null
[ "$(wc -c < "$temp")" -eq "$length" ] || exit 1
mv "$temp" "$temp.json"
printf 'HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n'
'@
function Get-CapturedWebhooks {
    $lines = Invoke-DrillDocker @('exec',$receiver,'sh','-c','for file in /tmp/capture.*.json; do if [ -f "$file" ]; then cat "$file"; echo; fi; done')
    @($lines | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
}
function Send-DrillAlert([string]$severity, [DateTimeOffset]$start, [DateTimeOffset]$end) {
    $payload = @{
        labels = @{ alertname = 'RacServiceUnavailable'; severity = $severity; drill_id = $id }
        annotations = @{ summary = 'SYNTHETIC DRILL ONLY - no operational service affected' }
        startsAt = $start.ToUniversalTime().ToString('o')
        endsAt = $end.ToUniversalTime().ToString('o')
    }
    $json = ConvertTo-Json -InputObject @($payload) -Depth 6 -Compress
    $file = Join-Path $directory 'payload.json'
    [IO.File]::WriteAllText($file, $json, $utf8)
    $null = Invoke-DrillDocker @('cp',$file,"${receiver}:/tmp/payload.json")
    $null = Invoke-DrillDocker @('exec',$receiver,'wget','-q','-O','/dev/null','-T','5','--header','Content-Type: application/json','--post-file','/tmp/payload.json',"http://${am}:9093/api/v2/alerts")
}
function Wait-Webhook([string]$status) {
    $limit = [DateTimeOffset]::UtcNow.AddSeconds(30)
    do {
        foreach ($webhook in @(Get-CapturedWebhooks)) {
            if ($webhook.receiver -eq 'synthetic' -and $webhook.status -eq $status -and
                @($webhook.alerts | Where-Object {
                    $_.status -eq $status -and $_.labels.drill_id -eq $id -and
                    $_.labels.alertname -eq 'RacServiceUnavailable' -and $_.labels.severity -eq 'critical'
                }).Count -eq 1) { return }
        }
        Start-Sleep -Milliseconds 500
    } until([DateTimeOffset]::UtcNow -gt $limit)
    throw "Expected synthetic $status webhook was not delivered."
}
function Confirm-ContainerIsolation([string]$name) {
    $details = @(Invoke-DrillDocker @('container','inspect',$name) | Out-String | ConvertFrom-Json)[0]
    $names = @($details.NetworkSettings.Networks.PSObject.Properties.Name)
    if ($details.Config.Labels.$labelKey -ne $id -or $names.Count -ne 1 -or $names[0] -ne $network -or
        @($details.Mounts | Where-Object {$_.Type -eq 'volume'}).Count -gt 0 -or
        ($null -ne $details.HostConfig.PortBindings -and @($details.HostConfig.PortBindings.PSObject.Properties).Count -gt 0)) {
        throw "Container isolation assertion failed: $name"
    }
}


try {
    [IO.File]::WriteAllText((Join-Path $directory 'alertmanager.yml'), ($yaml -replace "\r\n",[char]10), $utf8)
    [IO.File]::WriteAllText((Join-Path $directory 'capture.sh'), ($shell -replace "\r\n",[char]10) + [char]10, $utf8)
    $null = Invoke-DrillDocker @('network','create','--internal','--label',$label,$network)
    $net = @(Invoke-DrillDocker @('network','inspect',$network) | Out-String | ConvertFrom-Json)[0]
    if ($net.Internal -ne $true -or $net.Labels.$labelKey -ne $id) { throw 'Synthetic network not internal.' }

    $mount = "type=bind,source=$directory,target=/input,readonly"
    $null = Invoke-DrillDocker @('run','-d','--pull','never','--name',$receiver,'--label',$label,
        '--network',$network,'--cpus','0.25','--memory','64m','--mount',$mount,
        '--entrypoint','/bin/sh',$receiverImage,'-c','cp /input/capture.sh /tmp/capture.sh && chmod +x /tmp/capture.sh && exec nc -lk -p 8080 -e /tmp/capture.sh')
    $null = Invoke-DrillDocker @('run','-d','--pull','never','--name',$am,'--label',$label,
        '--network',$network,'--cpus','0.35','--memory','192m','--mount',$mount,'--tmpfs','/alertmanager:rw,noexec,nosuid,size=16m,mode=1777',$amImage,
        '--config.file=/input/alertmanager.yml','--cluster.listen-address=','--storage.path=/alertmanager')
    Confirm-ContainerIsolation $am
    Confirm-ContainerIsolation $receiver

    $ready = $false
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds(20)
    do {
        try {
            $null = Invoke-DrillDocker @('exec',$receiver,'wget','-q','-O','/dev/null','-T','2',"http://${am}:9093/-/ready")
            $ready = $true
        } catch { Start-Sleep -Milliseconds 500 }
    } until($ready -or [DateTimeOffset]::UtcNow -gt $deadline)
    if (-not $ready) { throw 'Synthetic Alertmanager never became ready.' }

    $start = [DateTimeOffset]::UtcNow.AddMinutes(-1)
    Send-DrillAlert 'critical' $start ([DateTimeOffset]::UtcNow.AddMinutes(5))
    Wait-Webhook 'firing'
    Send-DrillAlert 'warning' $start ([DateTimeOffset]::UtcNow.AddMinutes(5))
    Send-DrillAlert 'critical' $start ([DateTimeOffset]::UtcNow.AddSeconds(-1))
    Wait-Webhook 'resolved'
    Start-Sleep -Seconds 4
    $webhooks = @(Get-CapturedWebhooks)
    if (@($webhooks | ForEach-Object { $_.alerts } | Where-Object { $_.labels.severity -ne 'critical' }).Count -ne 0) {
        throw 'Unmatched alert was incorrectly delivered.'
    }
    if ($webhooks.Count -lt 2) { throw 'Both firing and resolved delivery must be observed.' }
} finally {
    # Never remove resources unless this specific invocation owns their unique label.
    foreach ($name in @($am,$receiver)) {
        $exists = @(Invoke-DrillDocker @('container','ls','-aq','--filter',"name=^/$name$") | Where-Object { $_ })
        if ($exists.Count -gt 0) {
            $owned = @(Invoke-DrillDocker @('container','inspect',$name) | Out-String | ConvertFrom-Json)[0]
            if ($owned.Config.Labels.$labelKey -ne $id) { throw 'Refusing cleanup of unowned container.' }
            $null = Invoke-DrillDocker @('container','rm','-f','-v',$name)
        }
    }
    $exists = @(Invoke-DrillDocker @('network','ls','-q','--filter',"name=^$network$") | Where-Object { $_ })
    if ($exists.Count -gt 0) {
        $owned = @(Invoke-DrillDocker @('network','inspect',$network) | Out-String | ConvertFrom-Json)[0]
        if ($owned.Labels.$labelKey -ne $id) { throw 'Refusing cleanup of unowned network.' }
        $null = Invoke-DrillDocker @('network','rm',$network)
    }
    Remove-Item -LiteralPath $directory -Recurse -Force
    if (Test-Path -LiteralPath $directory) { throw 'Synthetic directory cleanup failed.' }
    foreach ($name in @($am,$receiver)) {
        if (@(Invoke-DrillDocker @('container','ls','-aq','--filter',"name=^/$name$") | Where-Object { $_ }).Count) { throw 'Synthetic container cleanup failed.' }
    }
    if (@(Invoke-DrillDocker @('network','ls','-q','--filter',"name=^$network$") | Where-Object { $_ }).Count) { throw 'Synthetic network cleanup failed.' }
}
[pscustomobject]@{
    Scope = 'SYNTHETIC_INTERNAL_ONLY'
    FiringDelivered = $true
    ResolvedDelivered = $true
    UnrelatedAlertDiscarded = $true
    CleanupVerified = $true
    WebhookCount = $webhooks.Count
    OperationalHomologation = $false
}

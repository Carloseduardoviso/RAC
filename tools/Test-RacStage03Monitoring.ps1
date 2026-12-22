param(
    [ValidateRange(5,120)][int]$WindowMinutes = 30,
    [ValidateRange(1,65535)][int]$PrometheusPort = 19090,
    [ValidateRange(1,65535)][int]$AlertmanagerPort = 19093
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Only loopback monitoring APIs; never calls Binance, executes trades, or reloads services.
$prometheus = "http://127.0.0.1:$PrometheusPort"
$alertmanager = "http://127.0.0.1:$AlertmanagerPort"
$targets = @(
    'https://api.binance.com/api/v3/ping',
    'https://data-api.binance.vision/api/v3/ticker/price?symbol=BTCUSDT'
)
$expectedRules = @('BinancePublicEndpointUnavailable','BinanceProbeCollectionFailed','BinancePublicEndpointSlow')
$now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() / 1000.0
$minimum = [Math]::Floor($WindowMinutes * 60 / 30) - 1
try {
    foreach ($metric in @('probe_success','up','probe_http_status_code','probe_duration_seconds')) {
        $query = [Uri]::EscapeDataString($metric + '{job="binance-public-market"}[' + $WindowMinutes + 'm]')
        $response = Invoke-RestMethod -Uri "$prometheus/api/v1/query?query=$query" -TimeoutSec 10
        if ($response.status -ne 'success') { throw 'Prometheus query failed.' }
        foreach ($target in $targets) {
            $series = @($response.data.result | Where-Object { $_.metric.instance -eq $target })
            if ($series.Count -ne 1) { throw "Missing or duplicate target for $metric." }
            $samples = @($series[0].values)
            if ($samples.Count -lt $minimum) { throw "Insufficient historical samples for $metric." }
            $last = $null
            $first = $null
            $maxGap = 0.0
            $values = @()
            foreach ($sample in $samples) {
                $stamp = [double]$sample[0]
                $value = [double]::Parse([string]$sample[1], [Globalization.CultureInfo]::InvariantCulture)
                if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw "Invalid metric $metric." }
                if ($null -eq $first) { $first = $stamp }
                if ($null -ne $last) {
                    $gap = $stamp - $last
                    if ($gap -le 0 -or $gap -gt 45) { throw "Unexpected scrape gap for $metric." }
                    $maxGap = [Math]::Max($maxGap,$gap)
                }
                $last = $stamp
                $values += $value
            }
            if ($last -gt $now + 5 -or $now - $last -gt 60 -or $first -lt $now - $WindowMinutes * 60 - 10 -or
                $first -gt $now - $WindowMinutes * 60 + 60) {
                throw "Stale or truncated history for $metric."
            }
            if ($metric -in @('probe_success','up') -and @($values | Where-Object {$_ -ne 1}).Count) { throw "Unsuccessful probe or scrape for $metric." }
            if ($metric -eq 'probe_http_status_code' -and @($values | Where-Object {$_ -ne 200}).Count) { throw 'Unexpected HTTP status.' }
            if ($metric -eq 'probe_duration_seconds' -and @($values | Where-Object {$_ -lt 0}).Count) { throw 'Invalid probe duration.' }
            $stats = $values | Measure-Object -Minimum -Maximum -Average
            "$metric target=$target samples=$($samples.Count) min=$($stats.Minimum) max=$($stats.Maximum) maxGap=$([Math]::Round($maxGap,3))"
        }
    }
    $rulesResponse = Invoke-RestMethod -Uri "$prometheus/api/v1/rules?type=alert" -TimeoutSec 10
    if ($rulesResponse.status -ne 'success') { throw 'Alert rule query failed.' }
    $rules = @($rulesResponse.data.groups | ForEach-Object { $_.rules })
    foreach ($rule in $expectedRules) {
        $row = @($rules | Where-Object {$_.name -eq $rule})
        if ($row.Count -ne 1 -or $row[0].health -ne 'ok') { throw "Missing or unhealthy rule $rule." }
        "rule=$rule state=$($row[0].state) health=$($row[0].health)"
    }
    $ready = Invoke-WebRequest -Uri "$alertmanager/-/ready" -UseBasicParsing -TimeoutSec 8
    if ($ready.StatusCode -ne 200) { throw 'Alertmanager not ready.' }
    "RAC_STAGE03_MONITORING_OK windowMinutes=$WindowMinutes"
    exit 0
} catch {
    [Console]::Error.WriteLine("RAC_STAGE03_MONITORING_FAILED: " + $_.Exception.Message)
    exit 2
}
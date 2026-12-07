# Converts the equipment Interface Specification workbook (DQ .xls) into the JSON message catalog.
# Usage: powershell -File scripts\export_catalog.ps1 -Source "C:\path\SUN2 micron DQ.xls" -Out HostSimulator.Infrastructure\Catalog\sun2-micron.catalog.json
param(
    [Parameter(Mandatory = $true)][string]$Source,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$Name = "SUN2_MICRON"
)

$formatMap = @{
    "ASCII" = "Ascii"; "BINARY" = "Binary"; "BOOL" = "Boolean"; "LIST" = "List"
    "INT1" = "I1"; "INT2" = "I2"; "INT4" = "I4"; "INT8" = "I8"
    "UINT1" = "U1"; "UINT2" = "U2"; "UINT4" = "U4"; "UINT8" = "U8"
    "FLOAT4" = "F4"; "FLOAT8" = "F8"
}

function Read-Sheet($wb, $sheetName) {
    $v = $wb.Worksheets.Item($sheetName).UsedRange.Value2
    $rows = @()
    for ($i = 2; $i -le $v.GetLength(0); $i++) {
        $row = @()
        for ($j = 1; $j -le $v.GetLength(1); $j++) {
            $x = $v[$i, $j]
            $row += $(if ($null -ne $x) { "$x".Trim() } else { "" })
        }
        $rows += , $row
    }
    return $rows
}

function Split-Numbers([string]$text) {
    return @($text -split "[,\s]+" | Where-Object { $_ -match "^\d+$" } | ForEach-Object { [uint32]$_ })
}

$xl = New-Object -ComObject Excel.Application
$xl.DisplayAlerts = $false
try {
    $wb = $xl.Workbooks.Open($Source, 0, $true)

    # The workbook may repeat a CEID with the same name. Rows with an identical name are merged
    # (union of RPTIDs) and reported; a repeated CEID with a different name stops the export.
    $eventMap = [ordered]@{}
    foreach ($r in @(Read-Sheet $wb "Collection Event")) {
        if ($r[0] -notmatch "^\d+$") { continue }
        $id = [uint32]$r[0]
        $rpts = @(Split-Numbers $r[4])
        if ($eventMap.Contains($id)) {
            $prev = $eventMap[$id]
            if ($prev.name -ne $r[1]) { throw "CEID $id is defined twice with different names: '$($prev.name)' / '$($r[1])'" }
            $prev.reportIds = @($prev.reportIds + $rpts | Select-Object -Unique)
            Write-Warning "Duplicate CEID $id ($($r[1])) merged."
            continue
        }
        $eventMap[$id] = [ordered]@{ ceid = $id; name = $r[1]; enabled = ($r[3] -eq "1"); reportIds = $rpts; description = $r[5] }
    }
    $events = @($eventMap.Values)
    $reports = @(Read-Sheet $wb "Report" | Where-Object { $_[0] -match "^\d+$" } | ForEach-Object {
        [ordered]@{ reportId = [uint32]$_[0]; variableIds = @(Split-Numbers $_[2]) }
    })

    $variables = @{}
    foreach ($r in @(Read-Sheet $wb "SV DVVAL")) {
        if ($r[0] -notmatch "^\d+$" -or $variables.ContainsKey([uint32]$r[0])) { continue }
        $variables[[uint32]$r[0]] = [ordered]@{ vid = [uint32]$r[0]; name = $r[1]; format = $formatMap[$r[3]]; classification = $r[5] }
    }
    foreach ($r in @(Read-Sheet $wb "ECV")) {
        if ($r[0] -notmatch "^\d+$" -or $variables.ContainsKey([uint32]$r[0])) { continue }
        $variables[[uint32]$r[0]] = [ordered]@{ vid = [uint32]$r[0]; name = $r[1]; format = $formatMap[$r[3]]; classification = "ECV" }
    }

    $alarms = @(Read-Sheet $wb "Alarm" | Where-Object { $_[0] -match "^\d+$" } | ForEach-Object {
        [ordered]@{ alid = [uint32]$_[0]; category = [int]$_[1]; text = $_[2]; enabled = ($_[3] -eq "1") }
    })
    $wb.Close($false)
}
finally {
    $xl.Quit()
}

# RCMD definitions are not part of the DQ workbook; they stay empty until the Interface Specification provides them.
$catalog = [ordered]@{
    name           = $Name
    autoReply      = [ordered]@{ S5F1 = $true; S6F11 = $true }
    events         = $events
    reports        = $reports
    variables      = @($variables.Values | Sort-Object { $_.vid })
    remoteCommands = @()
    alarms         = $alarms
}
$json = $catalog | ConvertTo-Json -Depth 6
New-Item -ItemType Directory -Force (Split-Path -Parent $Out) | Out-Null
[System.IO.File]::WriteAllText((Join-Path (Get-Location) $Out), $json, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("events={0} reports={1} variables={2} alarms={3}" -f $events.Count, $reports.Count, $variables.Count, $alarms.Count)

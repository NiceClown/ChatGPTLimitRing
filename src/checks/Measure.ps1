param([int]$seconds=65)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Join-Path $PSScriptRoot '..\..')
try {
function Get-RingState {
    $p = Start-Process -FilePath (Join-Path $PWD 'ChatGPTLimitRing.exe') -ArgumentList '--status' -WindowStyle Hidden -PassThru
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) {throw "No ring ($($p.ExitCode))"}
    Start-Sleep -Milliseconds 450
    return (Get-Content -LiteralPath .\status.json -Raw | ConvertFrom-Json)
}
function Get-RingTree([int]$rootID){
    $data = Get-CimInstance -Query 'Select ParentProcessId, ProcessId, Name from Win32_Process'
    $ids = @($rootID)
    for ($pos = 0; $pos -lt $ids.Count; $pos++){
        foreach($entry in $data){
            if($entry.ParentProcessId -eq $ids[$pos] -and $entry.ProcessId -notin $ids){ $ids+=$entry.ProcessId }
        }
    }
    return $ids
}
function Get-RingSample([int[]]$ids){
    foreach($ident in $ids){
        $pr=[System.Diagnostics.Process]::GetProcessById($ident)
        try {
            [PSCustomObject]@{ ID=$ident; Name=$pr.ProcessName; Seconds=$pr.TotalProcessorTime.TotalSeconds; Private=$pr.PrivateMemorySize64/1MB; WS=$pr.WorkingSet64/1MB; Handles=$pr.HandleCount }
        } finally { $pr.Dispose() }
    }
}
function Show-RingState($s){
    "utc=$($s.checkedUtc) okReads=$($s.reads) updates=$($s.updates) sample=$($s.sample.receivedUtc) remaining=$($s.sample.remaining) visible=$($s.targets.visible -join ',') checks=$($s.geometryChecks) fullScans=$($s.fullScans) events=$($s.layoutEvents)"
}
$processors=[Environment]::ProcessorCount
$startState=Get-RingState
Show-RingState $startState
$ring = @(Get-Process -Name ChatGPTLimitRing)
if($ring.Count -ne 1){throw "Instances=$($ring.Count)"}
$ids=Get-RingTree $ring[0].Id
if($startState.serverPid -notin $ids){throw 'No CLI child'}
"ids=$($ids -join ',')"
$watch=[Diagnostics.Stopwatch]::StartNew()
$startSample=Get-RingSample $ids
Start-Sleep -Seconds $seconds
$endSample=Get-RingSample $ids
$watch.Stop()
$duration=$watch.Elapsed.TotalSeconds
$endIds=Get-RingTree $ring[0].Id
$endState=Get-RingState
Show-RingState $endState
"sameIds=$(($ids -join ',') -eq ($endIds -join ',')) newSample=$($startState.sample.receivedUtc -ne $endState.sample.receivedUtc) poll=$($endState.pollSeconds)s"
$sum=0.0
$info=foreach($now in $endSample){
    $initial=$startSample | Where-Object ID -eq $now.ID
    $d=$now.Seconds-$initial.Seconds; $sum+=$d
    [PSCustomObject]@{Name=$now.Name; ID=$now.ID; CPUSeconds=$d; CPUpercent=[math]::Round(100*$d/($duration*$processors),5); StartPrivate=[math]::Round($initial.Private,2); Private=[math]::Round($now.Private,2); StartWS=[math]::Round($initial.WS,2); WS=[math]::Round($now.WS,2); Handles=$now.Handles}
}
$info | ConvertTo-Json -Depth 3
"elapsed=$([math]::Round($duration,3)) processors=$processors CPUSeconds=$sum CPUpercent=$([math]::Round(100*$sum/($duration*$processors),5)) privateMiB=$([math]::Round(($endSample.Private | Measure-Object -Sum).Sum,2)) workingSetMiB=$([math]::Round(($endSample.WS | Measure-Object -Sum).Sum,2))"
try {Get-CimInstance -Query 'SELECT IDProcess,WorkingSetPrivate FROM Win32_PerfRawData_PerfProc_Process' | Where-Object IDProcess -in $ids | Select-Object IDProcess,@{Name='PrivateWS';Expression={[math]::Round($_.WorkingSetPrivate/1MB,2)}} | Format-Table -AutoSize} catch { 'private WS counter unavailable' }
} finally { Pop-Location }

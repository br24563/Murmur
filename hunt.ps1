$cdb = "C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe"
Write-Host "cdb here: $(Test-Path $cdb)"
$clock = [Diagnostics.Stopwatch]::StartNew(); $runs = 0; $changes = 0; $hangs = 0
while ($clock.Elapsed.TotalSeconds -lt 75 -and $hangs -lt 2) {
  $runs++; $f = "$PWD\hunt-$runs.txt"; $env:HUNT_FILE = $f
  $p = Start-Process out/Murmur/Murmur.exe -ArgumentList "--check-devices", "out/check" -PassThru
  $t = [Diagnostics.Stopwatch]::StartNew(); $stall = $false
  while (-not $p.WaitForExit(500) -and $t.Elapsed.TotalSeconds -lt 60) { if ((Test-Path $f) -and (Select-String -Quiet "STALL" $f)) { $stall = $true; break } }
  $changes += @(Select-String "after (change|back)" $f).Count
  if ($p.HasExited) { continue }
  $hangs++; Write-Host "##HANG run $runs after $([int]$t.Elapsed.TotalSeconds) s, stall seen $stall"
  Get-Content $f | Select-Object -Last 25
  dotnet-dump collect -p $p.Id -o "$PWD\h$hangs.dmp" --type Full
  Write-Host "##MANAGED"; dotnet-dump analyze "h$hangs.dmp" -c "clrthreads" -c "clrstack -all" -c "exit" | Select-String "UI|Murmur|SystemEvents|Dispatcher|OS Thread|WinForms|Forms" | Select-Object -First 80
  $heap = dotnet-dump analyze "h$hangs.dmp" -c "dumpheap -type System.Windows.Threading.Dispatcher" -c "exit"
  $mt = ($heap | Select-String "^\s*([0-9a-f]+)\s.*System\.Windows\.Threading\.Dispatcher$").Matches
  foreach ($m in $mt) { $t = $m.Groups[1].Value
    $o = (dotnet-dump analyze "h$hangs.dmp" -c "dumpheap -mt $t -short" -c "exit" | Select-String "^\s*([0-9a-f]{8,})\s*$").Matches
    foreach ($x in $o) { Write-Host "##DISPATCHER"; dotnet-dump analyze "h$hangs.dmp" -c "dumpobj $($x.Groups[1].Value)" -c "exit" | Select-String "_posted|_disable|_hasRequest|_frameDepth|_exitAll|_startingShut|_hasShut|_window|_queue|_isTSF|_msg|_timers" } }
  Write-Host "##WINDOWS"; Get-Process | Where-Object { $_.MainWindowHandle -ne 0 } | Format-Table Id, ProcessName, Responding, MainWindowTitle
  Start-Sleep 5; Write-Host "##LATER"; Get-Content $f | Select-Object -Last 6
  $p.Kill($true); Start-Sleep 2
}
Write-Host "##RESULT mode $env:HUNT_MODE processes $runs changes $changes hangs $hangs"
Get-Content "hunt-1.txt" | Select-Object -First 40

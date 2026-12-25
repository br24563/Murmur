$clock = [Diagnostics.Stopwatch]::StartNew(); $runs = 0; $done = 0; $changes = 0; $ui = 0; $tray = 0; $procs = 0; $err = 0
while ($clock.Elapsed.TotalSeconds -lt 150) {
  $runs++; $f = "$PWD\w-$runs.txt"; $env:HUNT_FILE = $f
  $p = Start-Process out/Murmur/Murmur.exe -ArgumentList $env:QUIET -PassThru
  if (-not $p.WaitForExit(240000)) { Write-Host "##KILLED"; $p.Kill($true) }
  if (-not (Test-Path $f)) { $err++; continue }
  $done += @(Select-String "DONE" $f).Count; $changes += @(Select-String "CHANGE 0" $f).Count
  $u = @(Select-String "STALL ui" $f).Count; $ui += $u; if ($u) { $procs++ }
  $tray += @(Select-String "STALL tray" $f).Count; $err += @(Select-String "ERROR|DEAD" $f).Count
}
Get-Content w-*.txt | Select-String "EVENT|DONE|ERROR"
Write-Host "##RESULT mode whole processes $runs finished $done changes $changes uistalls $ui in $procs processes, traystalls $tray, errors $err"

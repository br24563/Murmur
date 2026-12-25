$bad = 0; $max = 0
foreach ($n in 1..15) {
  $f = "$PWD\q-$n.txt"; $env:HUNT_FILE = $f
  # The next one starts as soon as the one before is asked to quit.
  $p = Start-Process out/Murmur/Murmur.exe -ArgumentList $env:QUIET -PassThru; $null = $p.Handle
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not ((Test-Path $f) -and (Select-String -Quiet "^QUIT" $f)) -and $t.Elapsed.TotalSeconds -lt 25) { Start-Sleep -Milliseconds 20 }
  $q = [Diagnostics.Stopwatch]::StartNew()
  $env:HUNT_FILE = "$PWD\next-$n.txt"; $env2 = $env:HUNT_BY; $env:HUNT_BY = "stay"
  $next = Start-Process out/Murmur/Murmur.exe -ArgumentList $env:QUIET -PassThru; $env:HUNT_BY = $env2
  $gone = $p.WaitForExit(10000); $ms = $q.ElapsedMilliseconds; if ($ms -gt $max) { $max = $ms }
  Start-Sleep 4; $runs = -not $next.HasExited -and (Test-Path "$PWD\next-$n.txt")
  if (-not $gone -or -not $runs -or $p.ExitCode -ne 0 -or (Select-String -Quiet "ERROR |answers False|ended False|icon there True|cannot tell|registered: False|thread False" $f)) { $bad++ }
  if ($n -le 2) { Get-Content $f, "$PWD\next-$n.txt"; Write-Host "gone $gone after $ms ms, code $($p.ExitCode), next runs $runs" }
  if (-not $gone) { $p.Kill($true) }; if (-not $next.HasExited) { $next.Kill($true) }; Start-Sleep -Milliseconds 300
}
Write-Host "##RESULT mode whole proc 15 $env:HUNT_BY bad $bad, slowest end $max ms"
Get-Content "$env:LOCALAPPDATA/Murmur/logs/app.log" -Tail 400 | Select-String "\[(tray|crash|ui)|start tray" | Select-Object -First 3

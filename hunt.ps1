$clock = [Diagnostics.Stopwatch]::StartNew(); $runs = 0; $changes = 0; $hangs = 0; $where = @()
while ($clock.Elapsed.TotalSeconds -lt 80) {
  $runs++; $f = "$PWD\hunt-$runs.txt"; $env:HUNT_FILE = $f
  $p = Start-Process out/Murmur/Murmur.exe -ArgumentList "--check-devices", "out/check" -PassThru
  $t = [Diagnostics.Stopwatch]::StartNew(); $stall = $false
  if (-not $p.WaitForExit(120000)) { Write-Host "##KILLED"; $p.Kill($true) }
  $changes += @(Select-String "after (change|back)" $f).Count
  $hangs += @(Select-String "STALL" $f).Count
}
Write-Host "##RESULT mode $env:HUNT_MODE processes $runs changes $changes hangs $hangs"

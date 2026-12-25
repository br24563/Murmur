$clock = [Diagnostics.Stopwatch]::StartNew(); $runs = 0; $changes = 0; $hangs = 0; $where = @()
while ($clock.Elapsed.TotalSeconds -lt 80) {
  $runs++; $f = "$PWD\hunt-$runs.txt"; $env:HUNT_FILE = $f
  $p = Start-Process out/Murmur/Murmur.exe -ArgumentList "--check-devices", "out/check" -PassThru
  $t = [Diagnostics.Stopwatch]::StartNew(); $stall = $false
  while (-not $p.WaitForExit(300) -and $t.Elapsed.TotalSeconds -lt 60) { if ((Test-Path $f) -and (Select-String -Quiet "STALL" $f)) { $stall = $true; break } }
  $changes += @(Select-String "after (change|back)" $f).Count
  if ($p.HasExited) { continue }
  $hangs++; if ($hangs -eq 1) { Get-Content $f | Select-Object -Last 25 }
  $p.Kill($true); Start-Sleep 1
}
Get-Content "hunt-1.txt" | Select-String "listeners"
Write-Host "##RESULT mode $env:HUNT_MODE processes $runs changes $changes hangs $hangs"

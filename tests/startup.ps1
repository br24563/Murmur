# Start with Windows, tried as the owner would: the real app, its real Settings window, the real Run list. Leaves the list as it was.
# pwsh tests/startup.ps1 <unpacked folder>. For GitHub's machine: it moves the folder and ends every Murmur that runs.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$run = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$switches = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
$script:failed = 0
function Check($what, $ok, $detail) { if (-not $ok) { $script:failed++ }; Write-Host "$(if ($ok) { 'PASS' } else { 'FAIL' })  ${what}: $detail" }
function Entry { (Get-ItemProperty $run -ErrorAction SilentlyContinue).Murmur }
function Lists { $run, $switches | ForEach-Object { if (Test-Path $_) { $k = Get-Item $_; $k.Property | Sort-Object | ForEach-Object { "$($k.Name) $_ = $($k.GetValue($_, '', 'DoNotExpandEnvironmentNames') -join ',')" } } } }
function Quit { Get-Process Murmur -ErrorAction SilentlyContinue | Stop-Process -Force; while (Get-Process Murmur -ErrorAction SilentlyContinue) { Start-Sleep -Milliseconds 200 } }
function Until($do, $seconds = 25) { $c = [Diagnostics.Stopwatch]::StartNew(); while ($c.Elapsed.TotalSeconds -lt $seconds) { if ($got = & $do) { return $got }; Start-Sleep -Milliseconds 300 } }
function Child($of, $property, $value) { $of.FindFirst("Descendants", [Windows.Automation.PropertyCondition]::new($property, $value)) }
# Every window of Murmur that can be seen, except the bar, which only shows during a request.
function Windows($p) { [Windows.Automation.AutomationElement]::RootElement.FindAll("Children", [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id)) }
function Settings($p) { Until { Windows $p | Where-Object { $_.Current.Name -eq "Murmur" } | Select-Object -First 1 } }
function Box($p) { $w = Settings $p; if ($w) { Until { Child $w ([Windows.Automation.AutomationElement]::NameProperty) "Start Murmur when I sign in to Windows" } } }
function Ticked($p) { "$((Box $p).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState)" }
function Press($p) { (Box $p).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep 1 }
function Open($folder) { Quit; Start-Process "$folder/Murmur.exe" -PassThru }

$Folder = (Resolve-Path $Folder).Path
$before = Lists
if (Entry) { throw "Murmur is in the Run list already" }
try {
    $p = Open $Folder
    Check "off by default" ((Ticked $p) -eq "Off" -and -not (Entry)) "box $(Ticked $p), entry '$(Entry)'"
    Press $p
    Check "on" ((Ticked $p) -eq "On" -and (Entry) -eq "`"$Folder\Murmur.exe`" --startup") "box $(Ticked $p), entry '$(Entry)'"

    # Exactly the line in the list, the way Windows starts it. The folder has a space in it.
    Quit
    $id = (Invoke-CimMethod Win32_Process -MethodName Create -Arguments @{ CommandLine = (Entry) }).ProcessId
    Start-Sleep 12
    $p = Get-Process -Id $id -ErrorAction SilentlyContinue
    $seen = if ($p) { @(Windows $p | ForEach-Object { "'$($_.Current.Name)'" }) }
    Check "started by that line it runs and opens no window" ($p -and $p.Path -eq "$Folder\Murmur.exe" -and $seen.Count -eq 0) "$($p.Path), windows: $seen"

    # Windows' own page switches it off with an odd first byte.
    if (-not (Test-Path $switches)) { New-Item $switches -Force | Out-Null }
    Set-ItemProperty $switches Murmur ([byte[]](3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8)) -Type Binary
    $p = Open $Folder
    Check "switched off by Windows it shows off" ((Ticked $p) -eq "Off" -and (Entry)) "box $(Ticked $p), entry '$(Entry)'"
    Press $p
    Check "and can be turned on again" ((Ticked $p) -eq "On" -and -not (Get-ItemProperty $switches).Murmur) "box $(Ticked $p)"

    Quit
    $moved = "$Folder moved here"
    Move-Item $Folder $moved
    $p = Open $moved
    Check "after a move the entry has the new place" (Until { (Entry) -eq "`"$moved\Murmur.exe`" --startup" }) "entry '$(Entry)'"
    Press $p
    Check "off removes the entry" ((Ticked $p) -eq "Off" -and -not (Entry)) "box $(Ticked $p), entry '$(Entry)'"
    Quit
    Move-Item $moved $Folder
    $p = Open $Folder; $null = Settings $p; Start-Sleep 2
    Check "a move while it is off adds nothing" (-not (Entry)) "entry '$(Entry)'"
}
finally {
    Quit
    $run, $switches | ForEach-Object { Remove-ItemProperty $_ Murmur -ErrorAction SilentlyContinue }
    $after = Lists
    Check "the registry is as it was" ("$before" -eq "$after") "$(@($after).Count) entries"
}
Write-Host "$script:failed failed"
exit [Math]::Min($script:failed, 1)

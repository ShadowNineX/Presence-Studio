# Run in a signed-in Windows desktop session with the WinApp CLI.
param([string]$App = "$PSScriptRoot\..\dist\PresenceStudio-win-x64.exe")
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $App).Path
# The app scopes its silent test instance to the unique data folder below.
$null = Get-Command winapp
$oldData = $env:PRESENCE_STUDIO_DATA
$oldSound = $env:PRESENCE_STUDIO_SILENT
$directory = Join-Path $PSScriptRoot "..\artifacts\ui-checks\$([guid]::NewGuid().ToString('N'))"

function Wait-StudioState([scriptblock]$condition, [string]$description) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $instance.Refresh()
        if (& $condition) { return }
        if ($instance.HasExited) { throw "Presence Studio exited before $description" }
        Start-Sleep -Milliseconds 150
    } while ($clock.Elapsed.TotalSeconds -lt 12)
    throw "Timeout waiting for $description"
}
function Invoke-StudioAction([string]$control) {
    winapp ui wait-for $control -a $instance.Id --timeout 4000 | Out-Null
    if ($LASTEXITCODE) { throw "Cannot find $control." }
    if ($control -in 'UI sounds', 'Start in tray', 'Minimize to tray') {
        winapp ui scroll-into-view $control -a $instance.Id | Out-Null
        Start-Sleep -Milliseconds 250
    }
    winapp ui invoke $control -a $instance.Id
    if ($LASTEXITCODE) { throw "Cannot use $control." }
    Start-Sleep -Milliseconds 400
}
function Close-StudioWindow {
    Invoke-StudioAction 'Settings'
    Invoke-StudioAction 'Quit app'
    if (!$instance.WaitForExit(8000)) { throw 'Quit did not exit.' }
}
function Restore-StudioWindow {
    $second = Start-Process -FilePath $exe -PassThru
    if (!$second.WaitForExit(8000)) { throw 'Second instance did not exit.' }
    Wait-StudioState { $instance.MainWindowHandle -ne 0 } 'the original window to reappear'
}

try {
    $env:PRESENCE_STUDIO_DATA = [IO.Path]::GetFullPath($directory)
    $env:PRESENCE_STUDIO_SILENT = '1'
    $null = [IO.Directory]::CreateDirectory($directory)
    '{"Profiles":[{"Profile":"Smoke test","Large":"https://example.invalid/fixture.gif"}],"WebPreviews":false,"AutomaticUpdates":false,"InstallChoiceMade":true}' |
        Set-Content -LiteralPath (Join-Path $directory 'profiles.json')
    $instance = Start-Process -FilePath $exe -PassThru
    Wait-StudioState { $instance.MainWindowHandle -ne 0 } 'first launch'
    Start-Sleep -Milliseconds 750
    winapp ui set-value EditDetails 'Local smoke check' -a $instance.Id
    if ($LASTEXITCODE) { throw 'Could not edit the draft.' }
    Invoke-StudioAction 'Images'
    foreach ($image in 'badge','https://example.invalid/fixture.gif') {
        winapp ui set-value EditLarge $image -a $instance.Id
        if ($LASTEXITCODE) { throw 'Could not edit image.' }
        Start-Sleep -Milliseconds 300
    }
    Invoke-StudioAction 'Activity'
    Invoke-StudioAction 'Settings'
    Invoke-StudioAction 'UI sounds'
    Invoke-StudioAction 'Start in tray'
    Invoke-StudioAction 'Minimize to tray'
    Invoke-StudioAction 'Done'
    $data = Get-Content -LiteralPath (Join-Path $directory 'profiles.json') -Raw | ConvertFrom-Json
    if (!$data.StartInTray -or !$data.MinimizeToTray -or $data.Sounds) { throw 'Settings did not persist.' }
    if ($data.BlockedPreviews -notcontains $data.Profiles[0].ProfileId) { throw 'Editing a link granted web access.' }
    Invoke-StudioAction 'Minimize'
    Wait-StudioState { $instance.MainWindowHandle -eq 0 } 'minimize to tray'
    Restore-StudioWindow
    if (!$instance.CloseMainWindow()) { throw 'Could not close the editor.' }
    Wait-StudioState { $instance.MainWindowHandle -eq 0 } 'close to tray'
    Restore-StudioWindow
    Close-StudioWindow

    $instance = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Seconds 2
    $instance.Refresh()
    if ($instance.HasExited -or $instance.MainWindowHandle -ne 0) { throw 'Expected a running hidden instance.' }
    Restore-StudioWindow
    $result = winapp ui get-value EditDetails -a $instance.Id
    $restored = !$LASTEXITCODE -and (($result -join " ") -match 'Local smoke check')
    Close-StudioWindow
    if (!$restored) { throw 'Draft did not survive restart.' }
    Remove-Item -LiteralPath (Join-Path $directory 'profiles.json')
    [IO.Directory]::Delete([IO.Path]::GetFullPath($directory))
    Write-Output 'PASS published launch, mute setting, minimize, close, single instance, hidden start, restore, persistence and quit'
} finally {
    # Leave the desktop usable even if an intermediate assertion fails.
    if ($instance -and !$instance.HasExited) {
        try {
            $instance.Refresh()
            if ($instance.MainWindowHandle -eq 0) { Restore-StudioWindow }
            winapp ui invoke 'Quit app' -a $instance.Id *> $null
            if ($LASTEXITCODE) { Close-StudioWindow }
            else { $null = $instance.WaitForExit(8000) }
        } catch { Write-Warning 'Close the isolated test instance through Settings.' }
    }
    $env:PRESENCE_STUDIO_DATA = $oldData
    $env:PRESENCE_STUDIO_SILENT = $oldSound
}

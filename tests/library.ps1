param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run the integration check on an isolated Windows runner.' }
$checks = Join-Path (Split-Path $Folder) 'ui-checks'
New-Item -ItemType Directory -Force $checks | Out-Null
Copy-Item "tests/data/motion.gif" "$checks/motion.gif"
$core = Start-Process "$Folder/Lunarion.Core.exe" -ArgumentList '--startup' -PassThru
try {
    $editor = Start-Process "$Folder/Lunarion.Editor.exe" -ArgumentList "--smoke `"$checks`"" -PassThru
    if (!$editor.WaitForExit(60000)) {
        $editor.Kill()
        throw 'Editor test timed out'
    }
    if (Test-Path "$checks/editor.txt") { Get-Content "$checks/editor.txt" }
    if (Test-Path "$checks/editor-error.txt") { Get-Content "$checks/editor-error.txt" }
    if ($editor.ExitCode -ne 0) { throw "Editor test failed ($($editor.ExitCode))" }
    if ($core.HasExited) { throw 'Core exited with editor' }
    Write-Output 'Editor closed and Core is still running'
    $native = (Resolve-Path 'build/windows/Release/scene_test.exe').Path
    Copy-Item "$checks/Сцена.lunar" "$checks/editor-check.lunar"
    Push-Location $checks
    try {
        & $native --editor
        if ($LASTEXITCODE) { throw 'Native scene integration failed' }
    } finally { Pop-Location }
    $ui = Start-Process "$Folder/Lunarion.exe" -ArgumentList "--smoke `"$checks`"" -PassThru
    if (!$ui.WaitForExit(135000)) {
        $ui.Kill()
        throw 'Library test timed out'
    }
    if (Test-Path "$checks/checks.txt") { Get-Content "$checks/checks.txt" }
    if (Test-Path "$checks/failure.txt") { Get-Content "$checks/failure.txt" }
    if ($ui.ExitCode -ne 0) { throw "Library test failed ($($ui.ExitCode))" }
    Push-Location $checks
    try {
        & $native --variant
        if ($LASTEXITCODE) { throw 'Native variant integration failed' }
    } finally { Pop-Location }
    if ($core.HasExited) { throw 'Core exited with library' }
    Write-Output 'Library closed and Core is still running'
} finally {
    if (!$core.HasExited) { $core.Kill() }
}

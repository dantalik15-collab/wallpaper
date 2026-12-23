param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$checks = Join-Path (Split-Path $Folder) 'ui-checks'
New-Item -ItemType Directory -Force $checks | Out-Null
$runtime = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft\EdgeWebView\Application\*\msedgewebview2.exe" -ErrorAction SilentlyContinue
if (!$runtime) {
    $setup = Join-Path $env:RUNNER_TEMP 'MicrosoftEdgeWebview2Setup.exe'
    Invoke-WebRequest 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $setup
    $sig = Get-AuthenticodeSignature $setup
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Microsoft Corporation') { throw 'WebView2 signature invalid' }
    $install = Start-Process $setup -ArgumentList '/silent /install' -Wait -PassThru
    if ($install.ExitCode) { throw "WebView2 Runtime installation failed ($($install.ExitCode))" }
}
foreach ($page in (Get-ChildItem "$Folder/Samples/Web/*.html")) {
    $proc = Start-Process "$Folder/Lunarion.Web.exe" -ArgumentList "--smoke `"$checks`" `"$($page.FullName)`"" -PassThru
    if (!$proc.WaitForExit(65000)) { $proc.Kill(); throw "WebView2 timed out on $page" }
    if (Test-Path "$checks/web-error.txt") { Get-Content "$checks/web-error.txt" }
    if ($proc.ExitCode) { throw "WebView2 test failed on $page ($($proc.ExitCode))" }
}
foreach ($scene in @('--design', "$checks/Studio/Фото.html")) {
    $proc = Start-Process "$Folder/Lunarion.Web.exe" -ArgumentList "--smoke `"$checks`" `"$scene`"" -PassThru
    if (!$proc.WaitForExit(55000)) { $proc.Kill(); throw "Studio test timed out on $scene" }
    if (Test-Path "$checks/web-error.txt") { Get-Content "$checks/web-error.txt" }
    if ($proc.ExitCode) { throw "Studio test failed on $scene" }
}
Get-Content "$checks/web.txt"
Copy-Item 'build/windows/Release/scene_test.exe' "$Folder/webcheck.exe"
Push-Location $Folder
try {
    & ./webcheck.exe --web
    if ($LASTEXITCODE) { throw 'WebView2 desktop integration failed' }
} finally { Pop-Location }

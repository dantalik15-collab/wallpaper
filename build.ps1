$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    cmake -S . -B build/windows -A x64
    if ($LASTEXITCODE) { throw 'CMake configuration failed' }
    cmake --build build/windows --config Release --parallel
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    ctest --test-dir build/windows -C Release --verbose --no-tests=error
    if ($LASTEXITCODE) { throw 'Tests failed' }
    cmake --install build/windows --config Release --prefix artifacts/Lunarion
    if ($LASTEXITCODE) { throw 'Installation failed' }
    dotnet build ui/Lunarion.csproj -c Release -o artifacts/Lunarion
    if ($LASTEXITCODE) { throw 'Library compilation failed' }
    dotnet build editor/Lunarion.Editor.csproj -c Release -o artifacts/Lunarion
    if ($LASTEXITCODE) { throw 'Editor compilation failed' }
    dotnet build web/Lunarion.Web.csproj -c Release -o artifacts/Lunarion
    if ($LASTEXITCODE) { throw 'Web host compilation failed' }
    $folder = (Resolve-Path 'artifacts/Lunarion').Path
    New-Item -ItemType Directory -Force "$folder/Samples" | Out-Null
    Copy-Item 'Samples/*.lunar' "$folder/Samples/"
    Copy-Item 'Samples/Web' "$folder/Samples/" -Recurse -Force
    Copy-Item 'Samples/*.mp4'  "$folder/Samples/"
    if ($env:GITHUB_ACTIONS -eq 'true') {
        & ./tests/web.ps1 -Folder $folder
        & ./tests/library.ps1 -Folder $folder
    }
    $files = @('Lunarion.Core.exe','Lunarion.exe','Lunarion.exe.config','Lunarion.Media.dll',
               'Lunarion.Editor.exe','Lunarion.Editor.exe.config',
               'Lunarion.Web.exe','Lunarion.Web.exe.config','Microsoft.Web.WebView2.Core.dll',
               'Microsoft.Web.WebView2.Wpf.dll','Microsoft.Web.WebView2.WinForms.dll','runtimes','WebView2-LICENSE.txt','WebView2-NOTICE.txt',
               'quickstart.md','Lunarion-Test.mp4','Samples') | ForEach-Object { Join-Path $folder $_ }
    Compress-Archive -Path $files -DestinationPath artifacts/Lunarion-win-x64.zip -Force
    Get-FileHash artifacts/Lunarion/Lunarion.Core.exe -Algorithm SHA256
} finally {
    Pop-Location
}

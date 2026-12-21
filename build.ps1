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
    $files = @('artifacts/Lunarion/Lunarion.Core.exe', 'artifacts/Lunarion/quickstart.md', 'artifacts/Lunarion/Lunarion-Test.mp4')
    Compress-Archive -Path $files -DestinationPath artifacts/Lunarion-win-x64.zip -Force
    Get-FileHash artifacts/Lunarion/Lunarion.Core.exe -Algorithm SHA256
} finally {
    Pop-Location
}

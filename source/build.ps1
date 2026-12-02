$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet run --project TailForWindows.Checks -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Headless checks failed.' }
    dotnet publish TailForWindows/TailForWindows.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o artifacts/app
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    Write-Host 'Ready: artifacts/app/TailForWindows.exe'
} finally { Pop-Location }

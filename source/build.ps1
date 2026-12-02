$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet restore TailForWindows.Checks --configfile NuGet.Config
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
    dotnet run --project TailForWindows.Checks -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Headless checks failed.' }
    dotnet restore TailForWindows/TailForWindows.csproj --configfile NuGet.Config -r win-x64 -p:PublishSingleFile=true -p:SelfContained=true
    if ($LASTEXITCODE -ne 0) { throw 'Runtime restore failed.' }
    dotnet publish TailForWindows/TailForWindows.csproj -c Release -r win-x64 --self-contained true --no-restore -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o artifacts/app
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    Write-Host 'Ready: artifacts/app/TailForWindows.exe'
} finally { Pop-Location }

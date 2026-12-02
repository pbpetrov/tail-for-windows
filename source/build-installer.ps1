param([string] $Wix = 'wix')

$ErrorActionPreference = 'Stop'
$wixCommand = Get-Command $Wix -CommandType Application -ErrorAction Stop
Push-Location $PSScriptRoot
try {
    [xml] $project = Get-Content TailForWindows/TailForWindows.csproj -Raw
    $version = $project.Project.PropertyGroup.Version
    $framework = $project.Project.PropertyGroup.TargetFramework
    $app = Get-Item -LiteralPath 'artifacts/app/TailForWindows.exe'
    # The SDK embeds the app icon in this small host before bundling the runtime.
    $shortcutIcon = Get-Item -LiteralPath "TailForWindows/obj/Release/$framework/win-x64/apphost.exe"
    if ($app.VersionInfo.ProductVersion.Split('+')[0] -ne $version) {
        throw "The published executable does not match project version $version. Run build.ps1 first."
    }

    & $wixCommand.Source build -arch x64 -d "Version=$version" -d "AppFile=$($app.FullName)" `
        -d "ShortcutIconFile=$($shortcutIcon.FullName)" `
        -o "artifacts/TailForWindows-$version-win-x64.msi" installer/TailForWindows.wxs
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
} finally { Pop-Location }

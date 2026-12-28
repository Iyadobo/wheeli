# Installs Wheeli for this user and starts it with Windows. Run it again to update.
# From the source it builds first, which needs the .NET 9 SDK. From a release download it is ready to go.
$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Wheeli'
$exe = Join-Path $target 'Wheeli.exe'
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'Wheeli.lnk'
$files = Join-Path $PSScriptRoot 'dist'
$project = Join-Path $PSScriptRoot 'Wheeli.csproj'

if (Test-Path $project) {
    $sdks = if (Get-Command dotnet -ErrorAction SilentlyContinue) { @(dotnet --list-sdks) } else { @() }
    if (-not ($sdks | Where-Object { [int]($_ -split '\.')[0] -ge 9 })) {
        Write-Host 'Building needs the .NET 9 SDK. Install it with:  winget install Microsoft.DotNet.SDK.9'
        exit 1
    }
    Write-Host 'Building...'
    dotnet publish $project -c Release -o $files -v q --nologo
    if ($LASTEXITCODE -ne 0) { exit 1 }
}
elseif (-not (Test-Path (Join-Path $env:ProgramFiles 'dotnet\shared\Microsoft.WindowsDesktop.App\9.*'))) {
    Write-Host 'Wheeli needs the .NET 9 Desktop Runtime. Install it with:  winget install Microsoft.DotNet.DesktopRuntime.9'
    exit 1
}

Get-Process Wheeli -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -PassThru | Wait-Process -Timeout 5
New-Item -ItemType Directory -Force $target | Out-Null
# Windows can hold on to the old files for a moment after the wheel closes.
for ($try = 1; ; $try++) {
    try { Copy-Item (Join-Path $files 'Wheeli.*'), (Join-Path $PSScriptRoot 'uninstall.ps1') $target -Force; break }
    catch { if ($try -ge 20) { throw }; Start-Sleep -Milliseconds 250 }
}
# Files from a download are marked as unsafe, which would make Windows ask at every start.
Get-ChildItem $target -File | Unblock-File

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $target
$shortcut.Description = 'Hold \ to open the wheel'
$shortcut.Save()

# Started the way Windows will at sign-in, so it does not depend on this window.
explorer.exe $link
Start-Sleep 3
if (Get-Process Wheeli -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
    Write-Host 'Wheeli is installed and running, and starts with Windows. Hold \ to open it.'
} else {
    Write-Host 'Wheeli is installed but did not start.'
    exit 1
}

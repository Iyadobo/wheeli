# Removes Wheeli and its saved slots from this user's account.
$target = Join-Path $env:LOCALAPPDATA 'Programs\Wheeli'
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'Wheeli.lnk'

Get-Process Wheeli -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $target 'Wheeli.exe') } | Stop-Process -PassThru | Wait-Process -Timeout 5
Start-Sleep -Milliseconds 500
Remove-Item $link, $target -Recurse -Force -ErrorAction SilentlyContinue
if ((Test-Path $target) -or (Test-Path $link)) { Write-Host 'Some files are still in use. Run this again in a moment.'; exit 1 }
Write-Host 'Wheeli is removed.'

param(
    [string]$ServiceName = "WebSystem",
    [string]$DisplayName = "WebSystem 研发协同台",
    [string]$AppPath = (Join-Path $PSScriptRoot "..\publish"),
    [string]$Url = "http://0.0.0.0:5099"
)

$exe = Join-Path $AppPath "WebSystem.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Cannot find WebSystem.exe at $exe"
}

if (Get-Service -Name $ServiceName -ErrorAction SilentlyContinue) {
    throw "Service $ServiceName already exists. Run Uninstall-WindowsService.ps1 first if you need to reinstall."
}

$binaryPath = "`"$exe`" --urls $Url"
New-Service -Name $ServiceName -DisplayName $DisplayName -BinaryPathName $binaryPath -StartupType Automatic
Write-Host "Service $ServiceName created. Run: Start-Service $ServiceName"

param(
    [string]$AppPath = (Join-Path $PSScriptRoot "..\publish"),
    [string]$Url = "http://0.0.0.0:5099"
)

$exe = Join-Path $AppPath "WebSystem.exe"
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Cannot find WebSystem.exe at $exe"
}

Set-Location -LiteralPath $AppPath
& $exe --urls $Url

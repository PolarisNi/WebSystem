param(
    [string]$SiteName = "WebSystem",
    [string]$AppPoolName = "WebSystemAppPool",
    [string]$PhysicalPath = "C:\inetpub\WebSystem",
    [int]$Port = 5099
)

Import-Module WebAdministration

if (-not (Test-Path $PhysicalPath)) {
    New-Item -ItemType Directory -Path $PhysicalPath -Force | Out-Null
}

if (-not (Test-Path "IIS:\AppPools\$AppPoolName")) {
    New-WebAppPool -Name $AppPoolName | Out-Null
}

Set-ItemProperty "IIS:\AppPools\$AppPoolName" -Name managedRuntimeVersion -Value ""
Set-ItemProperty "IIS:\AppPools\$AppPoolName" -Name processModel.identityType -Value ApplicationPoolIdentity

if (Test-Path "IIS:\Sites\$SiteName") {
    Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $PhysicalPath
}
else {
    New-Website -Name $SiteName -PhysicalPath $PhysicalPath -Port $Port -ApplicationPool $AppPoolName | Out-Null
}

Write-Host "IIS site ready: http://localhost:$Port"
Write-Host "Please ensure ASP.NET Core Hosting Bundle and IIS WebSocket Protocol are installed."

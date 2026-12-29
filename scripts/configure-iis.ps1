# Run on the IIS server, as Administrator, after copying the package and filling site-root\appsettings.Production.json.
# Adapted from the salon's configure-iis.ps1. Creates the HTTPS site (API at the root), the /<FrontendFolder> child application,
# two application pools and the folder grants. If the site already exists it only checks it and changes nothing.
# Preview: .\configure-iis.ps1 -SiteRoot C:\Sites\CristoreServices\site-root -CertificateThumbprint ... -WhatIf
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory = $true)][string]$SiteRoot,
    [Parameter(Mandatory = $true)][string]$CertificateThumbprint,
    [string]$SiteName = 'CristoreServices',
    [string]$ApiPool = 'CristoreServices-Api',
    [string]$FrontendPool = 'CristoreServices-Frontend',
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$FrontendFolder = 'fo',
    [string]$HostName = 'services.cristoreapps.com'
)
$ErrorActionPreference = 'Stop'
if ($FrontendFolder.ToLowerInvariant() -in @('api', 'health', 'swagger', 'database', 'wwwroot', 'logs', 'bin', 'obj', 'app_data')) { throw 'FrontendFolder conflicts with a reserved API path.' }
if (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run Windows PowerShell as Administrator.' }
Import-Module WebAdministration -ErrorAction Stop
$root = (Resolve-Path -LiteralPath $SiteRoot).ProviderPath.TrimEnd('\')
$frontend = Join-Path $root $FrontendFolder
foreach ($relative in @('CristoreServicesManagement.Api.dll', 'CristoreServicesManagement.Api.runtimeconfig.json', 'web.config', 'appsettings.Production.json', "$FrontendFolder/index.html", "$FrontendFolder/web.config")) {
    if (!(Test-Path -LiteralPath (Join-Path $root $relative) -PathType Leaf)) { throw "File missing: $relative (copy appsettings.Production.template.json to site-root\appsettings.Production.json and fill it on a first install)." }
}
[xml]$apiWeb = Get-Content -LiteralPath (Join-Path $root 'web.config') -Raw
[xml]$frontendWeb = Get-Content -LiteralPath (Join-Path $frontend 'web.config') -Raw
if ($apiWeb.configuration.location.inheritInChildApplications -ne 'false') { throw 'API web.config must disable inheritance into child applications.' }
$rootRedirect = $apiWeb.SelectSingleNode('/configuration/location/system.webServer/rewrite/rules/rule[@name="Root to frontend"]')
if (!$rootRedirect -or $rootRedirect.action.url -ne "/$FrontendFolder/") { throw "API web.config must redirect the site root to /$FrontendFolder/." }
foreach ($environmentName in @('ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT')) {
    $productionEnvironment = $apiWeb.SelectSingleNode("/configuration/location/system.webServer/aspNetCore/environmentVariables/environmentVariable[@name='$environmentName']")
    if (!$productionEnvironment -or $productionEnvironment.value -ne 'Production') { throw "API web.config must set $environmentName to Production." }
}
if (!$frontendWeb.SelectSingleNode("/configuration/system.webServer/handlers/remove[@name='aspNetCore']") -or !$frontendWeb.configuration.'system.webServer'.rewrite) { throw 'Frontend web.config must remove the API handler and provide the Angular rewrite rule.' }
$modules = @(Get-WebGlobalModule | Select-Object -ExpandProperty Name)
foreach ($module in @('AspNetCoreModuleV2', 'RewriteModule')) { if ($modules -notcontains $module) { throw "Install prerequisite IIS module: $module" } }
$runtimes = & dotnet --list-runtimes
if ($LASTEXITCODE -ne 0 -or !($runtimes -match '^Microsoft.AspNetCore.App 10\.')) { throw 'Install the .NET 10 Hosting Bundle (x64).' }
$settings = Get-Content -LiteralPath (Join-Path $root 'appsettings.Production.json') -Raw | ConvertFrom-Json
foreach ($value in @($settings.ConnectionStrings.Master, $settings.ConnectionStrings.TenantTemplate)) {
    if ([string]::IsNullOrWhiteSpace($value) -or $value -match 'YOUR_') { throw 'Fill ConnectionStrings Master and TenantTemplate in appsettings.Production.json first.' }
}
$thumb = $CertificateThumbprint.Replace(' ', '')
$certificate = Get-Item -LiteralPath "Cert:\LocalMachine\My\$thumb" -ErrorAction Stop
if (!$certificate.HasPrivateKey -or $certificate.NotAfter -le (Get-Date) -or $certificate.NotBefore -gt (Get-Date)) { throw 'TLS certificate needs a private key and a current validity period.' }
$dnsNames = @($certificate.DnsNameList | ForEach-Object { $_.Unicode })
$matchesHost = $dnsNames | Where-Object { $HostName -ieq $_ -or ($_.StartsWith('*.') -and $HostName.Substring($HostName.IndexOf('.') + 1) -ieq $_.Substring(2)) }
if (!$matchesHost) { throw "TLS certificate does not cover $HostName." }
if ($ApiPool -eq $FrontendPool) { throw 'API and frontend need separate application pools.' }
foreach ($poolName in @($ApiPool, $FrontendPool)) {
    if (Test-Path "IIS:\AppPools\$poolName") {
        $pool = Get-Item "IIS:\AppPools\$poolName"
        if ($pool.managedRuntimeVersion -ne '' -or $pool.enable32BitAppOnWin64 -or $pool.processModel.identityType -ne 'ApplicationPoolIdentity') { throw "Existing pool $poolName has a different configuration; no changes made." }
        $users = @(Get-Website | Where-Object { $_.applicationPool -eq $poolName -and $_.name -ne $SiteName })
        $appUsers = @(Get-WebApplication | Where-Object { $_.applicationPool -eq $poolName -and !(($_.ItemXPath -like "*name='$SiteName'*") -and $_.path -eq "/$FrontendFolder") })
        if ($users.Count -or $appUsers.Count) { throw "Existing pool $poolName is used by another application (the salon has its own pools); no changes made." }
    }
}
$bindingInfo = "*:443:$HostName"
$site = Get-Website | Where-Object { $_.name -eq $SiteName }
if ($site) {
    $existingRoot = [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.physicalPath)).TrimEnd('\')
    if ($existingRoot -ine $root -or $site.applicationPool -ne $ApiPool) { throw 'Existing site has a different path or pool; no changes made.' }
    $app = Get-WebApplication -Site $SiteName | Where-Object { $_.path -eq "/$FrontendFolder" }
    if (!$app -or [IO.Path]::GetFullPath($app.physicalPath).TrimEnd('\') -ine $frontend -or $app.applicationPool -ne $FrontendPool) { throw 'Existing frontend application differs; no changes made.' }
    Write-Output 'Existing site matches this package; no IIS configuration changed.'
    return
}
foreach ($other in Get-Website) {
    if (@(Get-WebBinding -Name $other.name | Where-Object { $_.bindingInformation -eq $bindingInfo }).Count) { throw "HTTPS binding $bindingInfo already belongs to site $($other.name)." }
}
if (!$PSCmdlet.ShouldProcess("$SiteName at $root", 'Create HTTPS IIS site, /' + $FrontendFolder + ' application, pools and folder grants')) { return }
foreach ($poolName in @($ApiPool, $FrontendPool)) {
    if (!(Test-Path "IIS:\AppPools\$poolName")) {
        New-WebAppPool -Name $poolName | Out-Null
        Set-ItemProperty "IIS:\AppPools\$poolName" -Name managedRuntimeVersion -Value ''
        Set-ItemProperty "IIS:\AppPools\$poolName" -Name enable32BitAppOnWin64 -Value $false
        Set-ItemProperty "IIS:\AppPools\$poolName" -Name processModel.identityType -Value ApplicationPoolIdentity
    }
}
# The API runs background jobs (M-Pesa matching, SMS, receipts): keep its pool running instead of idling out.
Set-ItemProperty "IIS:\AppPools\$ApiPool" -Name startMode -Value AlwaysRunning
Set-ItemProperty "IIS:\AppPools\$ApiPool" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
foreach ($poolName in @($ApiPool, $FrontendPool)) {
    & icacls.exe $root /grant "IIS AppPool\${poolName}:(OI)(CI)(RX)" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Read/execute grant failed.' }
}
foreach ($relative in @('App_Data/keys', 'logs')) {
    $directory = Join-Path $root $relative
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
    & icacls.exe $directory /grant "IIS AppPool\${ApiPool}:(OI)(CI)(M)" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Modify grant failed.' }
}
New-Website -Name $SiteName -PhysicalPath $root -ApplicationPool $ApiPool -Port 443 -HostHeader $HostName -Ssl -SslFlags 1 | Out-Null
$binding = Get-WebBinding -Name $SiteName -Protocol https
$binding.AddSslCertificate($thumb, 'My')
Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationDefaults.preloadEnabled -Value $true
New-WebApplication -Site $SiteName -Name $FrontendFolder -PhysicalPath $frontend -ApplicationPool $FrontendPool | Out-Null
Write-Output "Created https://$HostName/$FrontendFolder/ . Check https://$HostName/api/version and sign in before announcing it."

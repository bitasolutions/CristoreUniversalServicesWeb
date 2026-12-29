# Builds a fresh IIS deployment package for services.cristoreapps.com. It never touches a live IIS site, database or service.
# Layout (same as the salon): the API at the IIS site root, the Angular app as a child IIS application in /<FrontendFolder>/ (default fo),
# one HTTPS host, so the app calls /api on its own origin and the sign-in cookie needs no cross-site handling.
#   -Part All (default)  API + frontend + configure-iis.ps1
#   -Part Api            only the API into site-root (copy over the site root; the /fo/ folder on the server is left alone)
#   -Part Frontend       only Angular into site-root\<FrontendFolder> (copy over the server's /fo/ folder)
# The server's appsettings.Production.json is never in site-root, so copying a package over the site cannot overwrite it;
# the package carries appsettings.Production.template.json beside site-root for a first install.
[CmdletBinding()]
param(
    [ValidateSet('All', 'Api', 'Frontend')][string]$Part = 'All',
    [string]$OutputDirectory = (Join-Path $env:TEMP ('cristore-services-iis-' + (Get-Date -Format 'yyyyMMddHHmmss'))),
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$FrontendFolder = 'fo',
    [switch]$Restore
)
$ErrorActionPreference = 'Stop'
$buildApi = $Part -in @('All', 'Api')
$buildFrontend = $Part -in @('All', 'Frontend')
if ($FrontendFolder.ToLowerInvariant() -in @('api', 'health', 'swagger', 'database', 'wwwroot', 'logs', 'bin', 'obj', 'app_data')) { throw 'FrontendFolder conflicts with a reserved API path.' }
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ($output.Equals($repo, [StringComparison]::OrdinalIgnoreCase) -or $output.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'OutputDirectory must be outside the repository.' }
if (Test-Path -LiteralPath $output) { throw 'OutputDirectory must be a new directory. Existing folders are never overwritten.' }
if ($buildFrontend -and !(Test-Path (Join-Path $repo 'frontend/node_modules/@angular/build'))) { throw 'Run npm ci in frontend before packaging.' }
if ($buildFrontend -and !(Test-Path (Join-Path $repo 'frontend/syncfusion-license.txt'))) { throw 'frontend/syncfusion-license.txt is missing (git-ignored; the build activates the Syncfusion licence from it).' }

$site = Join-Path $output 'site-root'
New-Item -ItemType Directory -Path $site -Force | Out-Null
if ($buildApi) {
    $project = Join-Path $repo 'src/CristoreServicesManagement.Api/CristoreServicesManagement.Api.csproj'
    $artifacts = Join-Path $env:TEMP 'cristore-services-publish-artifacts'
    if ($Restore) {
        & dotnet restore $project --artifacts-path $artifacts
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
    }
    $restoreArgs = if ($Restore) { @('--no-restore') } else { @() }
    & dotnet publish $project -c Release --self-contained false -p:UseAppHost=false --artifacts-path $artifacts @restoreArgs -o $site
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
    foreach ($settings in @('appsettings.Development.json', 'appsettings.Production.json')) {
        $path = Join-Path $site $settings
        if (Test-Path $path) { Remove-Item -LiteralPath $path }
    }
    $webPath = Join-Path $site 'web.config'
    [xml]$web = Get-Content -LiteralPath $webPath
    $location = $web.configuration.location
    if (!$location) { throw 'Expected the generated ASP.NET Core location section in web.config.' }
    $location.SetAttribute('inheritInChildApplications', 'false')
    $asp = $location.'system.webServer'.aspNetCore
    if (!$asp) { throw 'Generated aspNetCore configuration missing.' }
    $variables = $asp.environmentVariables
    if (!$variables) { $variables = $web.CreateElement('environmentVariables'); $asp.AppendChild($variables) | Out-Null }
    foreach ($environmentName in @('ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT')) {
        $existing = $variables.SelectSingleNode("environmentVariable[@name='$environmentName']")
        if (!$existing) { $existing = $web.CreateElement('environmentVariable'); $existing.SetAttribute('name', $environmentName); $variables.AppendChild($existing) | Out-Null }
        $existing.SetAttribute('value', 'Production')
    }
    $web.Save($webPath)
    & (Join-Path $PSScriptRoot 'set-iis-root-redirect.ps1') -WebConfigPath $webPath -FrontendFolder $FrontendFolder
    New-Item -ItemType Directory -Path (Join-Path $site 'App_Data/keys') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repo 'deployment/iis/appsettings.Production.template.json') -Destination $output
}
if ($buildFrontend) {
    $build = Join-Path $output 'frontend-build'
    Push-Location (Join-Path $repo 'frontend')
    try {
        & npm run build -- --configuration production --base-href "/$FrontendFolder/" --output-path $build
        if ($LASTEXITCODE -ne 0) { throw 'Angular production build failed.' }
    } finally { Pop-Location }
    $browser = Join-Path $build 'browser'
    foreach ($required in @('index.html', 'ngsw.json', 'ngsw-worker.js', 'manifest.webmanifest')) {
        if (!(Test-Path (Join-Path $browser $required))) { throw "Angular build output is missing $required." }
    }
    if ((Get-Content -LiteralPath (Join-Path $browser 'index.html') -Raw) -notmatch "<base href=`"/$FrontendFolder/`">") { throw "index.html does not use base href /$FrontendFolder/." }
    $frontend = Join-Path $site $FrontendFolder
    New-Item -ItemType Directory -Path $frontend | Out-Null
    Copy-Item -Path (Join-Path $browser '*') -Destination $frontend -Recurse
    Copy-Item -LiteralPath (Join-Path $repo 'deployment/iis/frontend.web.config') -Destination (Join-Path $frontend 'web.config')
    Remove-Item -LiteralPath $build -Recurse
}
if ($Part -eq 'All') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'configure-iis.ps1') -Destination $output
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'set-iis-root-redirect.ps1') -Destination $output
}
$guide = Join-Path $repo 'docs/IIS_DEPLOYMENT.md'
if (Test-Path $guide) { Copy-Item -LiteralPath $guide -Destination (Join-Path $output 'README.md') }
Write-Output "Package ($Part) ready: $output"
switch ($Part) {
    'All' { Write-Output "IIS site root: $site ; frontend application: /$FrontendFolder/" }
    'Api' { Write-Output "API only: copy the contents of $site over the IIS site root. The /$FrontendFolder/ folder on the server is not touched." }
    'Frontend' { Write-Output "Frontend only: copy the contents of $(Join-Path $site $FrontendFolder) over the server's /$FrontendFolder/ folder." }
}

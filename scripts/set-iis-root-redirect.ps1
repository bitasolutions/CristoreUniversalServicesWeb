# Adds (or replaces) only the "Root to frontend" rule in the API's web.config: a browser opening https://<host>/ goes to /<FrontendFolder>/.
# Adapted from the salon (CristoreSalonSpa scripts/set-iis-root-redirect.ps1). API, health and frontend paths are not matched.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WebConfigPath,
    [ValidatePattern('^[a-zA-Z0-9_-]+$')][string]$FrontendFolder = 'fo'
)
$ErrorActionPreference = 'Stop'
if ($FrontendFolder.ToLowerInvariant() -in @('api', 'health', 'swagger', 'database', 'wwwroot', 'logs', 'bin', 'obj', 'app_data')) { throw 'FrontendFolder conflicts with a reserved API path.' }
[xml]$web = Get-Content -LiteralPath $WebConfigPath -Raw
$server = $web.SelectSingleNode('/configuration/location[@path="." and @inheritInChildApplications="false"]/system.webServer')
if (!$server) { throw 'Expected an API publish location with child-application inheritance disabled.' }
$rewrite = $server.SelectSingleNode('rewrite')
if (!$rewrite) { $rewrite = $web.CreateElement('rewrite'); $server.AppendChild($rewrite) | Out-Null }
$rules = $rewrite.SelectSingleNode('rules')
if (!$rules) { $rules = $web.CreateElement('rules'); $rewrite.AppendChild($rules) | Out-Null }
foreach ($existing in @($rules.SelectNodes('rule[@name="Root to frontend"]'))) { $rules.RemoveChild($existing) | Out-Null }
$rule = $web.CreateElement('rule')
$rule.SetAttribute('name', 'Root to frontend')
$rule.SetAttribute('stopProcessing', 'true')
$match = $web.CreateElement('match'); $match.SetAttribute('url', '^$'); $rule.AppendChild($match) | Out-Null
$conditions = $web.CreateElement('conditions')
$method = $web.CreateElement('add'); $method.SetAttribute('input', '{REQUEST_METHOD}'); $method.SetAttribute('pattern', '^(GET|HEAD)$')
$conditions.AppendChild($method) | Out-Null
$rule.AppendChild($conditions) | Out-Null
$action = $web.CreateElement('action')
$action.SetAttribute('type', 'Redirect')
$action.SetAttribute('url', "/$FrontendFolder/")
$action.SetAttribute('redirectType', 'Found')
$action.SetAttribute('appendQueryString', 'true')
$rule.AppendChild($action) | Out-Null
$rules.PrependChild($rule) | Out-Null
$web.Save([IO.Path]::GetFullPath($WebConfigPath))

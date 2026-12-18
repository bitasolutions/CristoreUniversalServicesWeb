$ErrorActionPreference = 'Stop'

# Reuse the current developer's trusted ASP.NET localhost certificate. This script
# exports it only into the ignored workspace secrets directory; it changes no trust store.
$workspacePath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$certificateDirectory = Join-Path $workspacePath 'secrets\https'
$certificatePath = Join-Path $certificateDirectory 'localhost.pem'
$privateKeyPath = Join-Path $certificateDirectory 'localhost.key'

& dotnet dev-certs https --check --trust | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw 'A trusted localhost development certificate is required. Run dotnet dev-certs https --trust in your Windows developer account, then run npm start again.'
}

New-Item -ItemType Directory -Path $certificateDirectory -Force | Out-Null
# The exported development key is unencrypted for Node. Limit local access before
# exporting it, and keep it outside frontend/public and Vite's allowed source roots.
$developerSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
# Modify only directory access rules (not ownership/audit rules), without requiring
# Windows PowerShell's Set-Acl/SeSecurityPrivilege behavior or administrator elevation.
& (Join-Path $env:SystemRoot 'System32\icacls.exe') $certificateDirectory '/inheritance:r' '/grant:r' ("*${developerSid}:(OI)(CI)F") '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw 'Could not restrict access to the exported localhost key directory. No key was exported.'
}
& dotnet dev-certs https --export-path $certificatePath --format Pem --no-password | Out-Null
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $certificatePath) -or -not (Test-Path -LiteralPath $privateKeyPath)) {
    throw 'Could not export the localhost development certificate. No server was started.'
}

Write-Host 'Frontend HTTPS uses the trusted localhost development certificate.'

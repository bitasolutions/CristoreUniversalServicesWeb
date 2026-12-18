param([string]$Server='localhost',[string]$Database='universal',[string]$OutputDirectory)
$ErrorActionPreference='Stop'
if(-not $OutputDirectory) { throw 'Specify an evidence output directory outside source control.' }
$assemblyRoot='C:\Program Files (x86)\Microsoft SQL Server\120\SDK\Assemblies'
foreach($assembly in @('Microsoft.SqlServer.ConnectionInfo','Microsoft.SqlServer.Management.Sdk.Sfc','Microsoft.SqlServer.Smo','Microsoft.SqlServer.SqlEnum','Microsoft.SqlServer.SmoExtended')) { Add-Type -Path (Join-Path $assemblyRoot ($assembly+'.dll')) }
$serverObject=New-Object Microsoft.SqlServer.Management.Smo.Server($Server)
$db=$serverObject.Databases[$Database]
if(-not $db) { throw 'Database not found.' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$options=New-Object Microsoft.SqlServer.Management.Smo.ScriptingOptions
$options.ScriptSchema=$true; $options.ScriptData=$false; $options.DriAll=$true; $options.Indexes=$true
$options.Triggers=$true; $options.Permissions=$true; $options.ExtendedProperties=$true
$options.ScriptBatchTerminator=$true; $options.TargetServerVersion=[Microsoft.SqlServer.Management.Smo.SqlServerVersion]::Version120
$options.SchemaQualify=$true
$scripter=New-Object Microsoft.SqlServer.Management.Smo.Scripter($serverObject)
$scripter.Options=$options
$output=Join-Path $OutputDirectory 'schema.sql'
$writer=New-Object IO.StreamWriter($output,$false,(New-Object Text.UTF8Encoding($false)))
try {
  $writer.WriteLine('-- SQL Server 2014 schema evidence. Do not execute against the source database.')
  $writer.WriteLine('-- Source: '+$Database+'; captured UTC: '+[DateTime]::UtcNow.ToString('o'))
  foreach($collection in @('UserDefinedDataTypes','UserDefinedTableTypes','Sequences','Tables','UserDefinedFunctions','Views','StoredProcedures','Synonyms')) {
    foreach($item in $db.$collection) {
      if($item.IsSystemObject) { continue }
      foreach($batch in $scripter.Script(@($item.Urn))) { $writer.WriteLine($batch); $writer.WriteLine('GO') }
    }
  }
} finally { $writer.Dispose() }
$jobOutput=Join-Path $OutputDirectory 'sql-agent-jobs.sql'
$jobWriter=New-Object IO.StreamWriter($jobOutput,$false,(New-Object Text.UTF8Encoding($false)))
try { foreach($job in $serverObject.JobServer.Jobs) { foreach($batch in $job.Script()) { $jobWriter.WriteLine($batch); $jobWriter.WriteLine('GO') } } } finally { $jobWriter.Dispose() }
$metadata=@{ SourceDatabase=$Database; CapturedUtc=[DateTime]::UtcNow.ToString('o'); ServerVersion=$serverObject.VersionString; BackupDirectory=$serverObject.BackupDirectory; Tables=@($db.Tables | Where-Object { -not $_.IsSystemObject }).Count; Procedures=@($db.StoredProcedures | Where-Object { -not $_.IsSystemObject }).Count; Views=@($db.Views | Where-Object { -not $_.IsSystemObject }).Count; Jobs=@($serverObject.JobServer.Jobs).Count }
$metadata | ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'environment.json') -Encoding UTF8
Get-ChildItem -LiteralPath $OutputDirectory -File | Get-FileHash -Algorithm SHA256 | Select-Object @{n='File';e={Split-Path $_.Path -Leaf}},Hash | ConvertTo-Json | Set-Content (Join-Path $OutputDirectory 'manifest.json') -Encoding UTF8
Write-Output ('Exported '+$metadata.Tables+' tables, '+$metadata.Procedures+' procedures, '+$metadata.Views+' views and '+$metadata.Jobs+' SQL Agent jobs. Raw output requires secret review.')

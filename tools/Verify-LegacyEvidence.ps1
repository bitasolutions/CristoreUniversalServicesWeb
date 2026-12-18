param([string]$Report,[string]$Output)
$ErrorActionPreference='Stop'
$connectionText=$env:CRISTORE_VERIFY_CONNECTION
$builder=New-Object System.Data.SqlClient.SqlConnectionStringBuilder($connectionText)
if($builder.InitialCatalog -ne 'CristoreServicesManagement_LegacyVerify_20261218') { throw 'Only the isolated restored evidence verification database is permitted.' }
$db=New-Object System.Data.SqlClient.SqlConnection($connectionText)
$db.Open()
$verified=@()
try {
  $command=$db.CreateCommand(); $command.CommandText="SELECT CONVERT(nvarchar(20),DATABASEPROPERTYEX(DB_NAME(),'Updateability'))"
  if($command.ExecuteScalar() -ne 'READ_ONLY') { throw 'Verification database must be read-only.' }
  $manifest=Get-Content -LiteralPath $Report -Raw | ConvertFrom-Json
  foreach($table in $manifest.Tables) {
    $qualified='['+$table.Schema.Replace(']',']]')+'].['+$table.Table.Replace(']',']]')+']'
    $command.CommandText='SELECT COUNT_BIG(*) FROM '+$qualified
    if([long]$command.ExecuteScalar() -ne [long]$table.Rows) { throw ('Row count mismatch: '+$qualified) }
    $totalCount=0
    foreach($property in $table.FinancialTotals.PSObject.Properties) {
      $column='['+$property.Name.Replace(']',']]')+']'
      $command.CommandText="SELECT COALESCE(CONVERT(varchar(100),SUM(CONVERT(decimal(38,6),"+$column+"))),'<null>') FROM "+$qualified
      if([string]$command.ExecuteScalar() -ne [string]$property.Value) { throw ('Financial total mismatch: '+$qualified+'.'+$property.Name) }
      $totalCount++
    }
    $verified+=@{Table=$qualified;Rows=[long]$table.Rows;FinancialColumnsVerified=$totalCount}
  }
  @{VerifiedUtc=[DateTime]::UtcNow.ToString('o');Database=$builder.InitialCatalog;Tables=$verified;Result='All row counts and financial aggregates match the sanitized snapshot report'} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Output -Encoding UTF8
  Write-Output ('Verified all '+$verified.Count+' table counts and financial aggregates in the restored backup.')
} finally { $db.Dispose() }

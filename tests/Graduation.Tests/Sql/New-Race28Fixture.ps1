param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TransactionRaceFixture.sql'))
$replacements = [ordered]@{
    '2223' = '8533'
    '2323' = '8534'
    '2423' = '8535'
    'fixture23-' = 'A28-race-'
    'R23-' = 'R28-'
    'Race23Snapshot' = 'Race28Snapshot'
    '竞态验收专业' = '竞态28验收专业'
    'SUBSTRING(a.Login,11,10)' = 'SUBSTRING(a.Login,10,10)'
    '@@ROWCOUNT <> 512' = '@@ROWCOUNT <> 513'
    'BETWEEN 0 AND 511' = 'BETWEEN 0 AND 512'
    'Expected 512' = 'Expected 513'
    'N<2' = 'N IN (0,1,512)'
    'WHERE N>=2' = 'WHERE N BETWEEN 2 AND 511'
    "IIF(t.R=0 AND t.Label='I',2,1)" = '1'
    "('I',9),('L',10)" = "('I',9),('I',6),('L',10)"
    't.State,t.Quota,t.LeadId,' = 't.State,t.Quota,t.LeadId,t.Title,'
    'a.ReviewedBy,a.ApprovedAt' = 'a.ReviewedBy,a.ReviewedAt,a.ExitReason,a.ApprovedAt'
    'CONVERT(varchar(16),t.RV,2)' = 'CONVERT(varchar(16),CONVERT(binary(8),t.RV),2)'
    'CONVERT(varchar(16),a.RV,2)' = 'CONVERT(varchar(16),CONVERT(binary(8),a.RV),2)'
    'CONVERT(varchar(16),i.RV,2)' = 'CONVERT(varchar(16),CONVERT(binary(8),i.RV),2)'
    'WHERE x.UserId IS NULL OR c.Approved' = "WHERE t.BatchId IN (SELECT Id FROM dbo.Batch WHERE SchoolYear IN (8533,8534,8535)) AND t.Title LIKE N'R28-%' AND (x.UserId IS NULL OR c.Approved"
    "AND i.InviteeId=t.LeadId AND i.State='Accepted'))" = "AND i.InviteeId=t.LeadId AND i.State='Accepted')))"
}
foreach ($entry in $replacements.GetEnumerator()) {
    if (!$source.Contains($entry.Key)) { throw "Fixture baseline changed: $($entry.Key)" }
    $source = $source.Replace($entry.Key, $entry.Value)
}
$target = [IO.Path]::GetFullPath($Output)
$stream = [IO.File]::Open($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
try {
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes($source.Replace("`r`n", "`n"))
    $stream.Write($bytes)
} finally { $stream.Dispose() }

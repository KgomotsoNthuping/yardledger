param([string]$BaseUrl = 'http://127.0.0.1:5180')
$ErrorActionPreference = 'Stop'
$setup = & "$PSScriptRoot/Test-RentalFlow.ps1" -BaseUrl $BaseUrl
$token = docker compose run --rm --no-deps api --issue-demo-token $setup.LandlordId
if ($LASTEXITCODE -ne 0) { throw 'Could not issue the local demonstration token.' }
$headers = @{ Authorization = "Bearer $($token.Trim())" }
$sourceId = [Guid]::NewGuid()
$body = @{
    tenantId = $setup.TenantId
    sourceId = $sourceId
    postingDate = '2026-07-01'
    lines = @(
        @{ account = 1100; debitCents = 250000; creditCents = 0 }
        @{ account = 4000; debitCents = 0; creditCents = 250000 }
    )
}
$json = $body | ConvertTo-Json -Depth 5
$first = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$BaseUrl/api/v1/journals" -Headers $headers -ContentType 'application/json' -Body $json
if ([int]$first.StatusCode -ne 201) { throw 'The first journal was not created.' }
$journal = $first.Content | ConvertFrom-Json
$retry = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$BaseUrl/api/v1/journals" -Headers $headers -ContentType 'application/json' -Body $json
if ([int]$retry.StatusCode -ne 200 -or ($retry.Content | ConvertFrom-Json).id -ne $journal.id) { throw 'Replay did not return the original journal.' }
$body.lines[0].debitCents = 250001
$body.lines[1].creditCents = 250001
$conflictStatus = 0
try {
    $unexpected = Invoke-WebRequest -UseBasicParsing -Method Post -Uri "$BaseUrl/api/v1/journals" -Headers $headers -ContentType 'application/json' -Body ($body | ConvertTo-Json -Depth 5)
    $conflictStatus = [int]$unexpected.StatusCode
} catch {
    if ($null -eq $_.Exception.Response) { throw }
    $conflictStatus = [int]$_.Exception.Response.StatusCode
}
if ($conflictStatus -ne 409) { throw 'A changed source did not return a conflict.' }
$balance = Invoke-RestMethod -Uri "$BaseUrl/api/v1/tenants/$($setup.TenantId)/receivable-balance" -Headers $headers
if ([long]$balance.balanceCents -ne 250000) { throw 'The receivable balance was changed by a replay.' }
$saved = Invoke-RestMethod -Uri "$BaseUrl/api/v1/journals/$($journal.id)" -Headers $headers
if ($saved.entries.Count -ne 2) { throw 'The journal does not contain its two complete entries.' }
$reversalBody = @{ postingDate = '2026-07-02' } | ConvertTo-Json
$reversalUrl = "$BaseUrl/api/v1/journals/$($journal.id)/reversal"
$reversalResponse = Invoke-WebRequest -UseBasicParsing -Method Post -Uri $reversalUrl -Headers $headers -ContentType 'application/json' -Body $reversalBody
if ([int]$reversalResponse.StatusCode -ne 201) { throw 'The reversal was not created.' }
$reversal = $reversalResponse.Content | ConvertFrom-Json
if ($reversal.reversesJournalId -ne $journal.id) { throw 'The reversal was not linked to the original.' }
$replayedReversal = Invoke-WebRequest -UseBasicParsing -Method Post -Uri $reversalUrl -Headers $headers -ContentType 'application/json' -Body $reversalBody
if ([int]$replayedReversal.StatusCode -ne 200 -or ($replayedReversal.Content | ConvertFrom-Json).id -ne $reversal.id) { throw 'Reversal replay changed the journal.' }
$finalBalance = Invoke-RestMethod -Uri "$BaseUrl/api/v1/tenants/$($setup.TenantId)/receivable-balance" -Headers $headers
if ([long]$finalBalance.balanceCents -ne 0) { throw 'The reversal did not cancel the receivable.' }
Remove-Variable token,headers
[PSCustomObject]@{ Status = 'Ledger posting, replay, reversal and balance flow passed.'; LandlordId = $setup.LandlordId; TenantId = $setup.TenantId; JournalId = $journal.id; ReversalId = $reversal.id; SourceId = $sourceId }

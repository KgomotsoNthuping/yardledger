param([string]$BaseUrl = 'http://127.0.0.1:5180')
$ErrorActionPreference = 'Stop'
$landlordId = [Guid]::NewGuid()
$token = docker compose run --rm --no-deps api --issue-demo-token $landlordId
if ($LASTEXITCODE -ne 0) { throw 'Could not issue the local demonstration token.' }
$headers = @{ Authorization = "Bearer $($token.Trim())" }
$property = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/v1/properties" -Headers $headers -ContentType 'application/json' -Body (@{ name = 'Demonstration Yard'; address = 'Synthetic address' } | ConvertTo-Json)
$unit = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/v1/properties/$($property.id)/units" -Headers $headers -ContentType 'application/json' -Body (@{ number = 'Room 1' } | ConvertTo-Json)
$tenant = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/v1/tenants" -Headers $headers -ContentType 'application/json' -Body (@{ firstName = 'Synthetic'; lastName = 'Tenant'; paymentReference = 'YL-001' } | ConvertTo-Json)
$lease = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/v1/leases" -Headers $headers -ContentType 'application/json' -Body (@{ unitId = $unit.id; tenantId = $tenant.id; startDate = '2026-07-01'; endDate = '2026-07-31'; monthlyRentCents = 250000; depositCents = 0 } | ConvertTo-Json)
$saved = Invoke-RestMethod -Uri "$BaseUrl/api/v1/leases/$($lease.id)" -Headers $headers
if ($saved.id -ne $lease.id -or [long]$saved.monthlyRentCents -ne 250000) { throw 'The stored lease did not match the request.' }
Remove-Variable token,headers
[PSCustomObject]@{ Status = 'Rental create/read flow passed.'; LandlordId = $landlordId; PropertyId = $property.id; UnitId = $unit.id; TenantId = $tenant.id; LeaseId = $lease.id }

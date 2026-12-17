$ErrorActionPreference = 'Stop'
$settingsPath = Join-Path (Split-Path $PSScriptRoot -Parent) '.env'
$lines = [Collections.Generic.List[string]]::new()
if (Test-Path $settingsPath) {
    foreach ($line in [IO.File]::ReadAllLines($settingsPath)) { $lines.Add($line) }
}
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
try {
    $defaults = [ordered]@{ POSTGRES_DB = 'yardledger'; POSTGRES_USER = 'yardledger'; POSTGRES_PASSWORD = ''; AUTH_SIGNING_KEY = '' }
    foreach ($name in $defaults.Keys) {
        $position = -1
        for ($index = 0; $index -lt $lines.Count; $index++) {
            if ($lines[$index].StartsWith("$name=")) { $position = $index; break }
        }
        if ($position -ge 0 -and -not [string]::IsNullOrWhiteSpace($lines[$position].Split('=', 2)[1])) { continue }
        $value = $defaults[$name]
        if ([string]::IsNullOrEmpty($value)) {
            $bytes = [byte[]]::new(32)
            $random.GetBytes($bytes)
            $value = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
        }
        if ($position -ge 0) { $lines[$position] = "$name=$value" } else { $lines.Add("$name=$value") }
    }
    [IO.File]::WriteAllLines($settingsPath, $lines, [Text.UTF8Encoding]::new($false))
} finally { $random.Dispose() }
Write-Output 'Local settings are ready.'

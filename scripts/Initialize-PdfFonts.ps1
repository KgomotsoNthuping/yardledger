$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([System.IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $archive = Join-Path $work 'fonts.tar.gz'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/liberationfonts/liberation-fonts/files/7261482/liberation-fonts-ttf-2.1.5.tar.gz' -OutFile $archive
    if ((Get-FileHash -Algorithm SHA256 -Path $archive).Hash -ne '7191c669bf38899f73a2094ed00f7b800553364f90e2637010a69c0e268f25d0') {
        throw 'Statement font archive checksum mismatch.'
    }
    tar -xzf $archive -C $work
    if ($LASTEXITCODE -ne 0) { throw 'Statement font extraction failed.' }
    $source = Join-Path $work 'liberation-fonts-ttf-2.1.5'
    $target = Join-Path $root 'src/YardLedger.Api/StatementFonts'
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    foreach ($name in @('LiberationSans-Regular.ttf', 'LiberationSans-Bold.ttf', 'LICENSE')) {
        Copy-Item -LiteralPath (Join-Path $source $name) -Destination (Join-Path $target $name) -Force
    }
}
finally { Remove-Item -LiteralPath $work -Recurse -Force }

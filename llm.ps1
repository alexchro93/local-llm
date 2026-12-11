$ErrorActionPreference = 'Stop'
if (-not (Get-Command dotnet.exe -ErrorAction SilentlyContinue)) {
    throw 'The latest .NET SDK (11 or newer) must already be installed and on PATH.'
}

# A running server or agent holds its launcher binaries open on Windows.
$artifacts = Join-Path ([IO.Path]::GetTempPath()) "local-llm-build-$([Guid]::NewGuid().ToString('N'))"
try {
    & dotnet.exe run --file (Join-Path $PSScriptRoot 'scripts/llm.cs') --artifacts-path $artifacts -- @args
    exit $LASTEXITCODE
} finally {
    if (Test-Path -LiteralPath $artifacts) {
        Remove-Item -LiteralPath $artifacts -Recurse -Force
    }
}

$ErrorActionPreference = 'Stop'
if (-not (Get-Command dotnet.exe -ErrorAction SilentlyContinue)) {
    throw 'The latest .NET SDK (11 or newer) must already be installed and on PATH.'
}

# Run the script
  & dotnet.exe run --file (Join-Path $PSScriptRoot 'scripts/llm.cs') --tl:off --verbosity quiet -- @args
  exit $LASTEXITCODE


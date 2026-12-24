$publishPath = "C:\Dump\tapori.ec.release"
$projectPath = Join-Path $PSScriptRoot 'code\Tapori\Tapori.csproj'

if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "Project not found: $projectPath"
}

if (Test-Path -LiteralPath $publishPath) {
    Get-ChildItem -LiteralPath $publishPath -Force | Remove-Item -Recurse -Force
}

dotnet publish $projectPath `
  -c Release `
  --self-contained false `
  '-p:EnvironmentName=Production' `
  -o $publishPath

if ($LASTEXITCODE -eq 0) {
    Invoke-Item -LiteralPath $publishPath
}

param([Parameter(Mandatory=$true)][string]$UnityEditor)
$ErrorActionPreference = 'Stop'
$data = Join-Path (Split-Path -Parent $UnityEditor) 'Data'
$editor = Join-Path (Split-Path -Parent $PSScriptRoot) 'Editor'
$output = Join-Path ([IO.Path]::GetTempPath()) ("pavx-tests-" + [guid]::NewGuid().ToString('N') + '.exe')
$refs = Get-ChildItem "$data\NetStandard\compat\2.1.0\shims\*\*.dll","$data\NetStandard\ref\2.1.0\*.dll" | ForEach-Object { "/r:$($_.FullName)" }
try {
    dotnet exec --roll-forward Major "$data\DotNetSdkRoslyn\csc.dll" /nologo /nostdlib /langversion:9 /define:UNITY_EDITOR @refs "/out:$output" "$PSScriptRoot\ProjectSync.cs" "$editor\PavXProjectChannel.cs" "$editor\PavXProjectTransfer.cs" "$editor\PavXProjectPaths.cs" "$editor\PavXLz4.cs"
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    & "$data\MonoBleedingEdge\bin\mono.exe" $output
    if ($LASTEXITCODE) {throw 'Tests failed'}
}
finally {
    if (Test-Path -LiteralPath $output) {Remove-Item -LiteralPath $output}
}

param([Parameter(Mandatory=$true)][string]$UnityEditor)
$ErrorActionPreference = 'Stop'
$data = Join-Path (Split-Path -Parent $UnityEditor) 'Data'
$editor = Join-Path (Split-Path -Parent $PSScriptRoot) 'Editor'
$output = Join-Path ([IO.Path]::GetTempPath()) ("pavx-tests-" + [guid]::NewGuid().ToString('N') + '.exe')
$refs = Get-ChildItem "$data\NetStandard\compat\2.1.0\shims\*\*.dll","$data\NetStandard\ref\2.1.0\*.dll" | ForEach-Object { "/r:$($_.FullName)" }
$originalMonoPath = $env:MONO_PATH
try {
    $compiler = Get-ChildItem "$data\DotNetSdk\sdk\*\Roslyn\bincore\csc.dll" | Select-Object -Last 1
    if (!$compiler) {throw 'Expected Unity 6.7 with Roslyn installed'}
    $runtime = "$data\MonoBleedingEdge\bin\mono.exe"
    $env:MONO_PATH = "$editor\ThirdParty"
    & "$data\DotNetSdk\dotnet.exe" exec $compiler.FullName /nologo /nostdlib /langversion:9 /define:UNITY_EDITOR @refs "/r:$editor\ThirdParty\LiteNetLib.dll" "/out:$output" "$PSScriptRoot\SceneWire.cs" "$editor\Messages\PavXTerrainPacket.cs" "$editor\PavXLz4.cs" "$editor\Messages\SelectionMessage.cs" "$editor\Messages\PavXHealthMessage.cs" "$editor\Messages\ComponentUpdateMessage.cs"
    if ($LASTEXITCODE) {throw 'Scene protocol compilation failed'}
    & $runtime $output
    if ($LASTEXITCODE) {throw 'Scene protocol tests failed'}
    & "$data\DotNetSdk\dotnet.exe" exec $compiler.FullName /nologo /nostdlib /langversion:9 /define:UNITY_EDITOR @refs "/r:$editor\ThirdParty\LiteNetLib.dll" "/out:$output" "$PSScriptRoot\SecondEditor.cs" "$editor\PavXLocalCopy.cs" "$editor\PavXProjectPaths.cs"
    if ($LASTEXITCODE) {throw 'Second editor compilation failed'}
    & $runtime $output
    if ($LASTEXITCODE) {throw 'Second editor tests failed'}
    & "$data\DotNetSdk\dotnet.exe" exec $compiler.FullName /nologo /nostdlib /langversion:9 /define:UNITY_EDITOR @refs "/out:$output" "$PSScriptRoot\ProjectSync.cs" "$editor\PavXCipher.cs" "$editor\PavXProjectChannel.cs" "$editor\PavXProjectTransfer.cs" "$editor\PavXProjectPaths.cs" "$editor\PavXLz4.cs"
    if ($LASTEXITCODE) {throw 'Compilation failed'}
    & "$data\MonoBleedingEdge\bin\mono.exe" $output
    if ($LASTEXITCODE) {throw 'Tests failed'}
}
finally {
    $env:MONO_PATH = $originalMonoPath
    if (Test-Path -LiteralPath $output) {Remove-Item -LiteralPath $output}
}

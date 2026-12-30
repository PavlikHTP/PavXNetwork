param([Parameter(Mandatory=$true)][string]$UnityEditor, [ValidateSet('CrashProbe','NetworkPair','UndoPair','GizmoPair','PreviewPair','LargeScene','WorkspaceFour','MigrationFour','TerrainPair','ContextPair','AssetPair','TerrainBench','SceneBench','TeamPair','ReloadPair','LivePair')][string]$Probe='TerrainPair')
Set-Location (Split-Path -Parent $PSScriptRoot)
$ErrorActionPreference='Stop'
$root=Join-Path ([IO.Path]::GetTempPath()) ('PavX-Terrain-'+[guid]::NewGuid().ToString('N'))
$env:PAVX_TEST_DIR=Join-Path $root ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $env:PAVX_TEST_DIR | Out-Null
$env:PAVX_TEST_DIR
$processes=@()
$roles=if($Probe -eq 'CrashProbe'){'Host'}elseif($Probe -in 'WorkspaceFour','MigrationFour'){'Host','Ivan','Alex','Max'}else{'Host','Guest'}
foreach($role in $roles){
$p="$root\$role"
New-Item -ItemType Directory -Force "$p\Assets","$p\Packages","$p\ProjectSettings" | Out-Null
$version=(Get-Item $UnityEditor).VersionInfo.ProductVersion.Split('_')[0]
"m_EditorVersion: $version" | Set-Content "$p\ProjectSettings\ProjectVersion.txt"
'{"dependencies":{"com.unity.modules.imageconversion":"1.0.0","com.unity.modules.terrain":"1.0.0","com.unity.modules.terrainphysics":"1.0.0","com.unity.modules.uielements":"1.0.0","com.unity.modules.physics":"1.0.0","com.unity.modules.jsonserialize":"1.0.0","com.unity.modules.imgui":"1.0.0","com.unity.modules.animation":"1.0.0","com.unity.modules.audio":"1.0.0","com.unity.modules.particlesystem":"1.0.0"}}' | Set-Content "$p\Packages\manifest.json"
Copy-Item Editor,Runtime "$p\Assets" -Recurse -Force
Copy-Item "Tests~\$Probe.cs" "$p\Assets\Editor" -Force
if($Probe -eq 'LargeScene'){
    'public sealed class ScenePayload : UnityEngine.MonoBehaviour { public string[] chunks; }' | Set-Content "$p\Assets\Runtime\ScenePayload.cs"
    "fileFormatVersion: 2`nguid: 963b322bc428455eb46bd8aa582101d3" | Set-Content "$p\Assets\Runtime\ScenePayload.cs.meta"
}
if($Probe -eq 'ReloadPair' -and $role -eq 'Host'){
    'public sealed class PavXExampleScript : UnityEngine.MonoBehaviour { public int value; }' | Set-Content "$p\Assets\PavXExampleScript.cs"
    New-Item -ItemType Directory "$p\Packages\com.example.pavxprobe" | Out-Null
    '{"name":"com.example.pavxprobe","version":"1.0.0","displayName":"PavX probe"}' | Set-Content "$p\Packages\com.example.pavxprobe\package.json"
}
if($Probe -in 'LivePair','PreviewPair'){
    $manifest=Get-Content "$p\Packages\manifest.json" -Raw | ConvertFrom-Json
    $manifest.dependencies | Add-Member NoteProperty 'com.unity.render-pipelines.universal' '17.7.0'
    $manifest.dependencies | Add-Member NoteProperty 'com.unity.timeline' '6.7.0'
    $manifest.dependencies | Add-Member NoteProperty 'com.unity.inputsystem' '6.7.0'
    $manifest.dependencies | Add-Member NoteProperty 'com.unity.visualeffectgraph' '17.7.0'
    $manifest | ConvertTo-Json | Set-Content "$p\Packages\manifest.json"
    $asm=Get-Content "$p\Assets\Editor\PavX.Editor.asmdef" -Raw | ConvertFrom-Json
    $asm.references+=@('Unity.RenderPipelines.Core.Runtime','Unity.RenderPipelines.Universal.Runtime','Unity.Timeline')
    $asm | ConvertTo-Json | Set-Content "$p\Assets\Editor\PavX.Editor.asmdef"
    if($Probe -eq 'LivePair'){"fileFormatVersion: 2`nguid: d3a4ca512265492a86a13b846a8d1929" | Set-Content "$p\Assets\Editor\LivePair.cs.meta"}
}
$graphics=if($Probe -eq 'PreviewPair' -and $env:PAVX_PREVIEW_GRAPHICS -eq '1'){'-force-d3d11'}else{'-nographics'}
$processes+=Start-Process -PassThru -WindowStyle Hidden -FilePath $UnityEditor -ArgumentList "-batchmode $graphics -projectPath `"$p`" -logFile `"$env:PAVX_TEST_DIR\$role.log`" -executeMethod ${Probe}.Run"
}
if($Probe -eq 'MigrationFour'){
    $deadline=[DateTime]::UtcNow.AddSeconds(200)
    while(!(Test-Path "$env:PAVX_TEST_DIR\killIvan")){
        if((Test-Path "$env:PAVX_TEST_DIR\failed") -or [DateTime]::UtcNow -gt $deadline){throw "Migration probe failed. Check $env:PAVX_TEST_DIR"}
        Start-Sleep -Milliseconds 100
    }
    $victim=$processes[1]
    if($victim.HasExited){throw "Designated host exited before crash test"}
    Stop-Process -InputObject $victim -Force
    $victim.WaitForExit()
    $processes=@($processes[0],$processes[2],$processes[3])
    $roles=@('Host','Alex','Max')
}
if($Probe -eq 'CrashProbe'){
    $testEditor=$processes[0]
    $deadline=[DateTime]::UtcNow.AddSeconds(150)
    while(!(Test-Path "$env:PAVX_TEST_DIR\ready")){
        if($testEditor.HasExited -or [DateTime]::UtcNow -gt $deadline){throw "Crash probe setup failed. Check $env:PAVX_TEST_DIR"}
        Start-Sleep -Milliseconds 150
    }
    Stop-Process -InputObject $testEditor -Force
    $testEditor.WaitForExit()
    Start-Sleep -Seconds 2
    Rename-Item "$env:PAVX_TEST_DIR\Host.log" "BeforeCrash.log"
    $processes=@(Start-Process -PassThru -WindowStyle Hidden -FilePath $UnityEditor -ArgumentList "-batchmode -nographics -projectPath `"$p`" -logFile `"$env:PAVX_TEST_DIR\Host.log`" -executeMethod CrashProbe.Run")
}
foreach($proc in $processes){
    if(!$proc.WaitForExit(360000) -or $proc.ExitCode -ne 0){throw "Unity probe failed. Check $env:PAVX_TEST_DIR"}
}
foreach($role in $roles){
    if(!(Select-String -Quiet -Path "$env:PAVX_TEST_DIR\$role.log" -Pattern "PASS $Probe")){throw "$role failed"}
}
"PASS $Probe in $root"

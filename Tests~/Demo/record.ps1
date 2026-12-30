param([string]$UnityEditor='X:\Unity 6000.7.1f1\Editor\Unity.exe',[string]$Python='python')
$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
if(!(Test-Path -LiteralPath $UnityEditor)){throw 'Specify -UnityEditor'}
& $Python -c "import PIL,imageio_ffmpeg;print(imageio_ffmpeg.get_ffmpeg_exe())"
if($LASTEXITCODE){throw 'Install Pillow and imageio-ffmpeg'}
$root=Join-Path (Get-Location) ('Build~\Demo-'+[guid]::NewGuid().ToString('N'))
$env:PAVX_DEMO=$root
$root
$editors=@()
$names='Pavel','Ivan','Alex','Max'
$version=(Get-Item $UnityEditor).VersionInfo.ProductVersion.Split('_')[0]
try{
foreach($name in $names){
    $p="$root\$name"
    New-Item -ItemType Directory "$p\Assets","$p\Packages","$p\ProjectSettings","$p\frames"|Out-Null
    "m_EditorVersion: $version"|Set-Content "$p\ProjectSettings\ProjectVersion.txt"
    $deps=@{}
    foreach($module in 'imageconversion','terrain','terrainphysics','uielements','physics','jsonserialize','imgui','animation','audio','particlesystem'){$deps["com.unity.modules.$module"]='1.0.0'}
    @{dependencies=$deps}|ConvertTo-Json|Set-Content "$p\Packages\manifest.json"
    Copy-Item Editor,Runtime "$p\Assets" -Recurse
    Copy-Item "$PSScriptRoot\IslandDemo.cs" "$p\Assets\Editor"
    Copy-Item "$PSScriptRoot\Island.shader" "$p\Assets"
    $editors+=Start-Process -FilePath $UnityEditor -PassThru -WindowStyle Hidden -ArgumentList "-batchmode -force-d3d11 -projectPath `"$p`" -logFile `"$root\$name.log`" -executeMethod IslandDemo.Run"
}
$crashed=$false
$deadline=[datetime]::UtcNow.AddMinutes(8)
while($true){
    if(Test-Path "$root\failed"){throw "Demo failed. Check $root"}
    if([datetime]::UtcNow -gt $deadline){throw 'Demo timeout'}
    if(!$crashed -and (Test-Path "$root\cut")){
        if($editors[0].HasExited){throw 'Host exited early'}
        Stop-Process -InputObject $editors[0] -Force
        $crashed=$true
        'Host offline'
    }
    foreach($proc in $editors){
        if($proc -eq $editors[0] -and $crashed){continue}
        if($proc.HasExited -and $proc.ExitCode -ne 0){throw "Editor failed. Check $root"}
    }
    if(!($editors|Where-Object {!$_.HasExited})){break}
    Start-Sleep -Milliseconds 120
}
foreach($name in $names[1..3]){
    if(!(Select-String -Quiet -Path "$root\$name.log" -Pattern '^PASS IslandDemo')){throw "$name did not complete"}
}
& $Python "$PSScriptRoot\compose.py" $root
if($LASTEXITCODE){throw 'Encoding failed'}
}finally{
    foreach($proc in $editors){if(!$proc.HasExited){Stop-Process -InputObject $proc -Force}}
    Remove-Item Env:\PAVX_DEMO -ErrorAction SilentlyContinue
}

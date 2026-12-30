param([string]$UnityEditor='X:\Unity 6000.7.1f1\Editor\Unity.exe',[string]$Python='python')
$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
if(!(Test-Path -LiteralPath $UnityEditor)){throw 'Specify -UnityEditor'}
& $Python -c "import sys;sys.path.insert(0,'Build~/capture');import windows_capture,cv2,PIL,imageio_ffmpeg;print(imageio_ffmpeg.get_ffmpeg_exe())"
if($LASTEXITCODE){throw 'Install Pillow, imageio-ffmpeg, numpy, opencv-python and windows-capture==2.0.1'}
$root=Join-Path (Get-Location) ('Build~\Studio-'+[guid]::NewGuid().ToString('N'))
$env:PAVX_DEMO=$root
$env:PAVX_DEMO_KEY=[guid]::NewGuid().ToString('N')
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
    Copy-Item "$PSScriptRoot\Studio.cs" "$p\Assets\Editor"
    if($name -eq 'Pavel'){
        New-Item -ItemType Directory "$p\Assets\Models"|Out-Null
        Copy-Item "$PSScriptRoot\Island.shader" "$p\Assets\Models"
    }
    $stage="$p\Assets\Editor\PavXContexts.Prefab.cs"
    $code=[IO.File]::ReadAllText($stage).Replace('if(!Application.isBatchMode && !EditorUtility.DisplayDialog("Join shared Prefab Mode?",','if(!Core.LocalOnly && !Application.isBatchMode && !EditorUtility.DisplayDialog("Join shared Prefab Mode?",')
    [IO.File]::WriteAllText($stage,$code)
    $editors+=Start-Process -FilePath $UnityEditor -PassThru -WindowStyle Normal -ArgumentList "-force-d3d11 -projectPath `"$p`" -logFile `"$root\$name.log`" -executeMethod IslandDemo.Studio"
}
& $Python "$PSScriptRoot\windows.py" $root $editors[0].Id $editors[1].Id $editors[2].Id $editors[3].Id
if($LASTEXITCODE){throw "Capture failed. Check $root"}
foreach($marker in 'saved','finish','Ivanverified','Alexverified','Maxverified'){
    if(!(Test-Path -LiteralPath "$root\$marker")){throw "Missing completion marker $marker"}
}
# Normal Unity exit writes shared default window preferences across all projects.
# Once the video frames and prefab are saved, discard only these disposable editors.
foreach($proc in $editors[1..3]){
    if(!$proc.HasExited){Stop-Process -InputObject $proc -Force}
    if(!$proc.WaitForExit(30000)){throw 'Demo process did not stop'}
}
& $Python "$PSScriptRoot\montage.py" $root
if($LASTEXITCODE){throw 'Encoding failed'}
}finally{
    foreach($proc in $editors){if(!$proc.HasExited){Stop-Process -InputObject $proc -Force}}
    Remove-Item Env:\PAVX_DEMO,Env:\PAVX_DEMO_KEY -ErrorAction SilentlyContinue
}

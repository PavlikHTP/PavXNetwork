# PavX • Beacon Island

## Record actual Unity windows

Run `./Tests~/Demo/studio.ps1` in PowerShell from the repository root. This version launches four visible Unity 6.7 editors in isolated local projects. Keep them open and unminimized while recording. Allow several minutes. Windows Graphics Capture targets their window handles only. The windows can overlap. Use a Windows desktop of at least 1120 × 760 pixels at 100% scaling.

Install the following dependencies once if missing.

```powershell
python -m pip install Pillow imageio-ffmpeg numpy opencv-python windows-capture==2.0.1
```

The recorder also checks `Build~/capture` for a local copy of windows-capture. Each editor uses the same mesh and material assets. The demo drives selection, Move, Rotate and Scale in Scene View with PavX selection badges and shared gizmos. Ivan sculpts a Terrain heightmap and paints a trail on a second layer with a scripted circular brush. All four editors check the ridge, paint and lighthouse before the runner terminates only its Pavel process. The three surviving editors reconnect, verify the terrain and edit three children inside a shared prefab. Ivan saves the asset. After checking completion markers the runner terminates its three remaining disposable editors to prevent Unity from writing their layouts into shared preferences. Only the temporary demo copies accept the local shared prefab automatically.

The output is `Build~/Studio-<id>/PavX-Editors-60fps.mp4`, 2560 × 1760 at 60 fps, silent. The 23-second video uses 1,380 steps. Recording takes longer than playback because each step waits for the active Scene Views to repaint and for Windows to deliver a new window capture. If a window delivers the previous image again, the recorder retries for up to two seconds before reporting the affected editor and frame. The video combines separate window captures and crops the Unity status bar. It shows the native Scene View, shared handles and nicknames. No mouse or keyboard input is injected. The edit skips the actual election wait and holds Pavel’s last image while the three surviving cameras continue moving. This is a staged demonstration. Playback speed does not measure network latency. To re-encode use `python ./Tests~/Demo/montage.py <run-folder>`. Append a frame number from 0 to 1379 to generate sample.jpg. Older recordings without fps.txt still use their original 15 fps timeline.

## Camera-only version

Four real Unity Editor processes run in Edit Mode over loopback. The recorder renders a scripted visualization of live networked GameObject transforms. Each camera draws the island meshes locally using that editor's current scene state. There is no desktop capture, UI recording, audio or OBS dependency.

## Record on Windows

Use PowerShell from the PavX repository. Install Python 3 with Pillow and imageio-ffmpeg if missing.

```powershell
python -m pip install Pillow imageio-ffmpeg
.\Tests~\Demo\record.ps1 -UnityEditor 'X:\Unity 6000.7.1f1\Editor\Unity.exe'
```

Allow several GiB for four isolated projects and frames. Use a Direct3D 11 graphics device. The script prints the run directory under `Build~`. Open **PavX-Demo.mp4** there. Each run keeps its logs, frames and disposable projects. After saving the video you can remove its run directory.

## What the recording shows

- Pavel places the trees. Ivan raises the cliffs. Alex builds the cabins. Max places the pier and lighthouse. These are grouped display meshes controlled by transforms, not Terrain brushes or prefab authoring.
- The four editors check the shared state. The runner then force-stops only the Pavel process it launched. The remaining editors elect Ivan using PavX host migration.
- Three editors add boats and check that every model reached its final scale. Pavel's last image stays dimmed.
- The final edit is 19.5 seconds at 24 fps. Frames are synchronized with a file barrier. The migration wait is compressed to 1.5 seconds. This is a staged demo, not a latency measurement. The synchronization barrier does not transmit object transforms.

To re-encode existing frames run `python .\Tests~\Demo\compose.py '<run directory>'`. Add a frame number from 0 to 467 to render just preview.jpg.

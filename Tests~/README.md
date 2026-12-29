# Testing PavX Network

[Quick start](../README.md) · [User guide](../Documentation~/index.md)

Run PowerShell from the repository root. Set `$UnityEditor` to your Unity executable. The paired tests launch two Unity editors in temporary projects. Allow several GiB of free space. Logs stay in the temporary directory printed by the runner.

```powershell
$UnityEditor = 'C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
& .\Tests~\run.ps1 $UnityEditor
& .\Tests~\terrain.ps1 $UnityEditor TeamPair
```

Replace `TeamPair` with the probe you want to run.

| Probe | Coverage |
| --- | --- |
| TeamPair | Project alignment, file coordination, UI and scene environment |
| ReloadPair | Script and package changes across assembly reload |
| ContextPair | Scene and prefab workspaces |
| LivePair | Asset updates, references and conflicting edits in URP 17.7 |
| TerrainPair | Shared terrain editing |
| TerrainBench | Four passes over 1,024 height tiles and the last of four grass layers |
| AssetPair | Collaborative Project transfers of 300 MiB and 260 MiB PNGs, original paths, GUIDs, prefab references, hashes and interruption |
| SceneBench | Full snapshot versus cached scene with unsaved edits |

## Scene join benchmark

In two local Unity 6000.7.1f1 batch editors, a 5,000-object scene with 1,000 colliders and a few unsaved edits took 4.32 s with a full snapshot and 1.71 s with a patch (median of three joins per path after initial project sync). These timings include the join through session readiness on loopback. They exclude the first project download.

# Testing PavX Network

[Quick start](../README.md) · [User guide](../Documentation~/index.md)

Run PowerShell from the repository root. Set `$UnityEditor` to your Unity executable. WorkspaceFour launches four Unity editors. The paired tests launch two Unity editors in temporary projects. Allow several GiB of free space. Logs stay in the temporary directory printed by the runner.

```powershell
$UnityEditor = 'C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
& .\Tests~\run.ps1 $UnityEditor
& .\Tests~\terrain.ps1 $UnityEditor TeamPair
```

Replace `TeamPair` with the probe you want to run.

| Probe | Coverage |
| --- | --- |
| CrashProbe | Force-stop only the isolated test editor after two additive scenes autosave, restart it, reject a size mismatch, open both drafts separately and verify clean shutdown markers |
| NetworkPair | Scene Only through a loopback UDP proxy with 60 ms minimum delay each way, every tenth packet dropped, 2,000 transform updates and a six-second outage. Checks final state and local drafts before and during the outage. Test disconnect timeouts are 2.5 s on host and 3.5 s on guest. |
| UndoPair | Native host and guest Undo/Redo, changed selection, same-field conflicts, independent collider fields, creation and component protection, whole-object snapshots |
| TeamPair | Project alignment, file coordination, UI and scene environment |
| ReloadPair | Script and package changes across assembly reload |
| WorkspaceFour | Four editors, independent scene counts, host closing and rejoining Forest, guest edits and saves, roster, Network Control tabs, UTF-8 chat, object comments, synthetic Opus round-trip and subscriber-only relay |
| ContextPair | Scene and prefab workspaces |
| LivePair | Asset updates, references and conflicting edits in URP 17.7 |
| TerrainPair | Shared terrain editing |
| TerrainBench | Four passes over 1,024 height tiles and the last of four grass layers |
| AssetPair | Collaborative Project transfers of 300 MiB and 260 MiB PNGs, original paths, GUIDs, prefab references, hashes and interruption |
| LargeScene | Switch to a 144 MiB unsaved working scene, check TCP receipt, content hash and unchanged source. Set `PAVX_LARGE_DIRECT=1` to join directly or `PAVX_LARGE_DELTA=1` to cancel and retry with a synchronized base. |
| SceneBench | Full snapshot versus cached scene with unsaved edits |

## Scene join benchmark

In two local Unity 6000.7.1f1 batch editors, a 5,000-object scene with 1,000 colliders and a few unsaved edits took 4.32 s with a full snapshot and 1.71 s with a patch (median of three joins per path after initial project sync). These timings include the join through session readiness on loopback. They exclude the first project download.

LargeScene uses two local Unity 6000.7.1f1 batch editors and a 144 MiB scene with a single component containing synthetic data. The saved source is tiny and the payload and rename are unsaved. The probe records the longest interval between editor updates during the switch from Lobby. This approximates editor stalls without measuring rendered frame times.

| Single isolated run | Host max gap | Guest max gap | Switch time |
| --- | ---: | ---: | ---: |
| Previous TCP implementation | 2.933 s | 2.152 s | 13.32 s |
| Staged import, scene protocol 19 | 2.542 s | 1.748 s | 14.46 s |

The switch includes serialization, transfer and opening. The first transfer still sends about 132.1 MiB. In a separate cancellation and retry test, a synchronized 144 MiB base and a same-length unsaved rename allowed reuse of 149,951,899 bytes. The retry sent 24,063 bytes through the scene channel, excluding initial project synchronization and the cancelled attempt.

# PavX Network user guide

[Quick start](../README.md) · [Test instructions](../Tests~/README.md) · [Changelog](../CHANGELOG.md)

> [!WARNING]
> Use a backed-up project copy on a trusted LAN or VPN. Approving project alignment can replace or delete guest files. Incoming scripts and packages can run in Unity.

## Choose a sync mode

Open **PavX → Network Control → Session**. Select **Host** or **Join**. Use the same port (default `9050`) and unique password (12+ characters) on both computers. Guests enter the host’s IPv4 address. The host chooses the live mode, network interval, guest capacity and whether new guests start as viewers. Guests review settings before Unity loads the scenes. Scene Only uses UDP. Collaborative Project requires both UDP and TCP on the same host port. Install the same build on both machines.

| Mode | What arrives |
| --- | --- |
| Scene Only | Live edits using assets already installed on both machines. |
| Collaborative Project | Live scene edits, installed MonoBehaviour field sync, automatic asset saves, project file exchange and local history. |

For a separate one-time TCP copy, choose **Share Project Copy** on the host and **Download Project** on the guest. This includes saved scripts, plug-ins and settings.

### Editor controls

- **Session** saves profiles automatically and tracks live imports or project transfers. Expand **Activity** to filter logs and copy visible entries. Right-click an entry to copy one line.
- **People** lists other participants. The dot shows latency on each guest’s connection to the host (green below 80 ms, amber below 160 ms, red otherwise). On a guest, the host row shows your own link. Join and leave notices appear in Scene View and Session → Activity.
- **Frame** moves your camera to a participant’s selected object without selecting it. Load the same workspace first. **Follow** tracks a directly connected peer’s camera.
- **Shared gizmos** show the active object of another participant in Scene View. Move shows arrows, Rotate shows rings and Scale shows cubes. Transform combines all three. Rect displays the sender’s resize frame and corner handles. Edit Collider displays green handles for the first 3D Box Collider on the active object. The outline and name badge identify the participant. The pivot and outer ring use Unity’s center color. The selection color highlights axes inferred from transform changes during a drag. These handles are visual only.
- **People → Participants → Hide shared gizmos** hides other participants’ tools only. This preference stays local to this project copy and survives editor restarts.
- **Hide** on a participant card hides that person locally and stops following them. **Show** restores them. The global toggle remembers these individual choices until disconnect or migration. Voice and chat stay active.
- **Hide participants in Scene View** hides avatars, names, pointers and shared gizmos locally. Locks and their outlines remain visible. On Windows, use each voice slider to adjust playback from 0% to 200% of the master volume. Settings reset when leaving the session.
- **People → Participants** contains **Share my Unity previews** and a **Receive previews** checkbox for each preview type.
- **Project** contains history, team rules, personal exclusions and team changes. Expand **Live Assets** for tracked assets, file locks and shared field editing.
- **Chat** includes messages, object comments and voice settings.
- **Tools** contains Second Editor, Health, prefab and session actions, recovery and legacy cleanup. Expand **Health** to check missing scripts, material slots and shader issues. Connected clients can also compare Unity versions, pipelines, packages, layers, sync options and scene structure against the host.

The **PavX** toolbar button opens the window. Enable the **PavX Network** overlay in Scene View for quick access to connected peers. Colored outlines and Hierarchy badges show who holds each lock.

### Host migration

1. Open **People → Participants**. Each guest, including viewers, enables **Allow host migration** for the session. Only enable this in a trusted group. The chosen editor will accept connections and, in Collaborative Project, serve its local project copy.
2. The host chooses **Set as backup host** on an editor's card. Wait for **Backup ready**. The backup reserves a new UDP port and, for Collaborative Project, the matching TCP port. Other guests test the UDP link. The backup must be reachable over LAN or VPN. Check firewall rules for both protocols.
3. For a planned handoff, finish file transfers, close Prefab Mode and pause edits. Choose **Transfer host now**. PavX backs up dirty scenes, promotes the backup and reconnects the original host as an editor. The replacement port appears in Activity. **End session** still ends the session.
4. After an unexpected host loss the backup needs a majority of the original group, including itself. Three survivors are required in a group of four. Two-person sessions support manual transfer only. Without a majority, guests try the old host again. If the backup was lost, check local copies before starting a new session.
5. Choose a new backup after membership or role changes. After migration, enable migration again on the guests. If anyone had viewer access, new guests start as viewers. Returning editors use a one-time ticket.

The backup continues from its synchronized state. Unsynced files, changes still in transit and workspaces only open on the failed machine may be unavailable. Keep work saved in version control. Check **Tools → Recovery → Review scene copies** for local drafts. Undo history, selections, live locks and playback reset when switching hosts. The backup cannot take over while loading a scene, compiling or working in Prefab Mode.

### Test with two editors

Save the scene and leave Play Mode. Choose **PavX → Host + Open Second Editor** or click **Host + Open Second Editor** on the **Session** tab. Confirm the destination to start a local test. For more options, open **PavX → Network Control → Tools → Second Editor**.

- **Host + Open Client** starts a local session on `127.0.0.1` with an automatic port and a temporary password. A second full Unity Editor opens the copy and joins after import. The Second Editor controls and Session tab use the same sync mode. Changes in either window can affect the host scene.
- **Open Only** opens the second project without starting a session.

The first launch copies saved files from `Assets`, `Packages` and `ProjectSettings` to a sibling folder named `<project> - PavX Client`. Unity builds a separate Library. Linked directories, caches and common secret files are skipped. External local packages, including PavX when installed from disk, can still point to the same source. The client keeps its profiles under its own `Library/PavXProfiles`.

Close the client before starting another test. Reopening keeps its files and imports. Use **New copy…** for a fresh snapshot after changes to scripts, packages or settings. Older copies stay on disk. Ending a session leaves both editors open.

### Live sessions

Save your work and exit Prefab Mode. Open the scenes you want to share in Edit Mode. Match package versions, scripts, render pipelines and layers. Select **Start host** and **Join session**. Missing tags used by host objects are added to the client project and persist after disconnect. Use Collaborative Project only with trusted users.

Selection locks objects. **People** shows latency, following and host controls. Use **Session → Activity** to filter warnings or copy the log. Apply prefab changes from **Network Control → Tools → Selected prefab instance** on the host.

### Workspaces and Prefab Mode

Open **People → Workspaces** to see who is working in each scene or prefab. **Set Active** changes your own editing destination. **Isolate active scene locally** uses Unity’s Scene Visibility controls to focus on its objects. Exit isolation before switching scenes.

In 0.6.0-alpha.1 (scene protocol 21), **Collaborative Project** starts editors in their own active scene when its saved path is in the synchronized project. Otherwise they start in the host’s active shared scene. The remaining workspaces appear in the list without loading their hierarchies. Project files still synchronize to disk. Double-click an already synchronized scene or choose **Open & switch scene…**. PavX opens the destination, then closes the previous active scene locally. Other explicitly opened additive scenes stay open.

Network Control shows scene transfer progress. During a guest workspace download, **Cancel** stops the transfer at a batch boundary and keeps the previous scene open. The first connection, uploads and Unity's import and open steps cannot be cancelled with this button. Changes received during a switch are queued until the working copy is ready.

The host routes edits between subscribers even after closing the scene locally. The first editor opens a copy of the saved scene. Later arrivals receive a compressed working copy from the host or a current editor, including unsaved edits and object IDs. PavX streams the working scene and ID table to disk over encrypted TCP in 1 MiB blocks with adaptive LZ4 compression. The receiver hashes local blocks and only downloads mismatches at the same offsets. It verifies both SHA-256 hashes before import. There is no fixed snapshot size limit. Allow disk space for the staged download and imported copy. The sender keeps its most recent clean scene image for reuse, copies clean saved scenes in the background and saves unsaved snapshots under Library. The guest imports, opens and binds IDs over separate editor updates. Unity still serializes and opens scenes on the main thread. When switching, use the same build on all editors and keep the host connected. A host shutdown still ends the session.

Use **Save scene to project** before leaving. Saving the temporary working copy alone does not publish the source file. Coordinate saves with other editors and check Project history for conflicts. A workspace switch backs up dirty scenes locally. When the last participant leaves, the next editor starts from the synchronized file. Avoid simultaneous saves. Live Terrain brush coordination still requires the host to have the scene loaded. Scene Only continues to mirror the host’s loaded scenes.

**Scene Only** retains host approval through **Request Scene or Prefab**. The host can use **Open Scene Additively**. Prefab requests still require host approval in both modes.

Open a saved prefab under Assets on the host or choose **Share Prefab**. Guests click **Join Prefab** to open a separate working copy in Unity Prefab Mode. Match scripts and dependencies first. Prefab snapshots stream to a temporary file in Library. The guest verifies the file before import. Keep enough free space for the copy and Unity's imported data. Prefabs support up to 100,000 objects. Save pending host changes before another guest joins.

The host owns the source file. Save in Prefab Mode before leaving. If guests stay connected to that prefab, use **Save shared prefab** in People to persist their subsequent changes. Guest workspace copies do not update original guest assets. Distribute saved assets separately through version control. Test nested prefabs and variants on a copy before using them in production. There is no automatic override merge.

### Collaborative Project (experimental)

Start from matching copies. Choose **Collaborative Project** in **Session** or **Tools → Second Editor**. Live asset editing and installed script field sync turn on together.

- Before joining, PavX compares saved files in `Assets`, `Packages` and `ProjectSettings` with the host's manifest. Review additions, replacements and removals. **Apply all and join** archives old files, removes guest-only files from the shared paths and installs host versions. Choose **Cancel join** to decline. Keep personal work in `Assets/NotSync` or configure exclusions first. A mismatch after import blocks entry. This covers the shared files, not external package locations, editor versions or caches.
- During the session editors exchange saved changes in `Assets` over TCP, including moves, deletions and Unity metadata. Viewers only receive files. A scan runs about 1.5 seconds after each exchange. Save assets in Unity to publish them. During live editing, PavX waits for Unity to generate a new asset’s `.meta` file so references keep the same GUID. If a new file does not appear on another machine, refresh the source project and check that its metadata exists. Use **Save scene to project** to publish the shared scene. Live scene edits use the existing UDP transport.
- During a session, common media and supported assets can be replaced automatically. C# and package changes prompt for approval. Approving package changes requests resolution through Unity Package Manager. Dependencies need valid registries, access and compatible versions. Keep matching plugin versions installed on both editors. Packages are controlled by the host.
- The editor attempts to resume Collaborative Project after successful assembly reload using the current Unity process's SessionState. Back up your work before accepting code. Compilation errors, an open prefab stage or a host that cannot restart can require manual intervention. This does not restore a session after quitting Unity.
- **PavX → Network Control → Project → History** shows pending conflicts. Compare versions with **Diff**. **Accept incoming** takes the received version, while **Keep local** offers your version back where permissions allow. Save dirty assets and close an open scene or prefab before applying a file. Decisions may take one exchange cycle. Unknown file types and busy assets also go to review. After disconnect, use **Restore** on individual revisions, including their corresponding metadata.
- **Changes** shows shared file revisions with participant nicknames. The host replays up to 100 recent events to new arrivals during the session. Refresh to see new entries. Text comparisons require both local versions and support files up to 512 KiB with a limited preview. Binary and unavailable versions show hashes. Names are display labels. There is no branch or automatic text merge.
- **PavX → Network Control → Project** records local revisions in `PavXBackups/Project`. Keep that folder out of Git. Unique content is stored once per project, without automatic pruning. Reserve space for a full copy plus changed versions. **Checkpoint saved files** captures files on disk. Pause editing until it finishes. **Export checkpoint** creates a separate project folder. Review package references and excluded dependencies before opening.
- Session IDs now live in memory. For older scenes use **Network Control → Tools → Advanced → Remove Legacy Identities from Open Scenes** while disconnected. Review the changes before saving. Prefab sources are left untouched.

#### Exclusions

PavX initializes `Assets/NotSync/` with empty local folders for scenes, materials, prefabs, textures, models, animations, audio, scripts, shaders and UI. The default `/Assets/NotSync/` entry in `.pavxignore` excludes the entire tree and its Unity metadata. Local scripts still compile in Unity.

Use **Add folder** or enter one pattern per line. **Team rules** saves `.pavxignore` at the project root. Host rules are sent to guests during Collaborative Project sessions. **My rules** saves `Library/PavX/ignore` locally. Restart the session after changing rules. Local copies and Full Project Sync use the source's exclusions. Keep required files like `ProjectSettings/ProjectVersion.txt` and `Packages/manifest.json` included.

```text
# Paths with a slash are relative to the project root
Assets/Private/
**/Cache/
*.psd
!Assets/UI/Icon.psd
```

Patterns support `*`, `**`, `?`, folders and `!` within one rule file. Excluded directories are skipped entirely, including metadata. An exception cannot override another file's exclusions or built-in private path filters. Exclusions filter files. Scene object data can still reference excluded assets. Share only trusted copies and review credentials before hosting.

#### Upgrading older projects

Files from the former Scene + Assets importer now follow normal project sync rules. Check any old `Assets/PavXShared/` folder before joining. Back it up or exclude it if it contains local-only work. Move dependencies in the Unity Project window to preserve their GUIDs.

### Undo and Redo in a session

Use Unity's normal Undo and Redo commands. For scene edits recorded through Unity property modifications, PavX uses the original targets even after selection changes. If another editor has since changed the same field, PavX preserves the newer value and logs the skipped field in **Session → Activity**. Locked fields are skipped too.

Remote component additions and removals do not create local Undo steps. If someone edits an object or component you created, PavX can retire the creation record to protect their work. Unity clears history by target, so this may also retire other local steps on that target. The next Undo can reach an earlier action. When no field history is available, a remote change may likewise invalidate whole-object records for that target.

This is session-local protection for scene edits. Asset history, terrain painting and third-party tools that mix full snapshots and field edits are outside the field-level guarantee. Keep a backup before using tools that replace entire hierarchies.

### Chat and voice

Open **Network Control → Chat**. Press Enter to send up to 512 characters. Select a synchronized object and enable **Comment on selection** to attach the message. Click the object name to frame it in a loaded scene. The latest note appears by the selected object. All participants, including late arrivals, can see the last 200 messages and object names across workspaces. History ends with the session. Comments use session object IDs and do not add components.

On Windows, enable **Voice** to listen and hold **F8** with Unity in focus to speak. Voice starts off each session. In **Chat → Settings**, click **Talk key** and press a key, middle mouse button or side button. Escape cancels. **Voice activation** uses the microphone while Unity has focus and Voice is enabled. Set the threshold above the background level. Transmission continues for 300 ms after the level drops below it.

Choose a microphone and speakers or keep the system defaults. Refresh the list after connecting hardware. Adjust mic gain and incoming volume from 0 to 200%. **Test microphone** shows a local level meter for up to 30 seconds, including when disconnected. It does not send audio. Leaving the test resumes the selected voice mode. Preferences are saved locally for this editor user. **Mute speakers** silences incoming speech. The host relays audio only to subscribed peers, even if its own playback is off. Voice uses Concentus 1.1.7 (Opus, mono 16 kHz, 20 ms frames, 20 kbps target) and NAudio Core and WinMM 2.2.1. See Editor/ThirdParty for licenses.

### Joining synchronized scenes

When a Collaborative Project guest joins, PavX reuses each matching saved scene from the project cache. The host sends an object ID table and any unsaved changes as a patch. The guest verifies the base, reconstructs a separate working copy under Assets/PavX-*.unity and checks the hierarchy before binding IDs. Joining leaves the synchronized source file intact.

For shared scenes, PavX switches to a block-based TCP transfer when a cached base is unavailable or the scene or patch exceeds the 32 MiB in-memory patch budget. Scene Only, manual resync and excluded scenes use object messages. A failed integrity or hierarchy check stops the join.

### File locks and shared fields

Select a file under Assets and choose **Assets → PavX → Lock file**. **Unlock file** releases it. The host can release another user's lock. Locks coordinate PavX transfers and normal Unity saves. External tools can still edit local files. Avoid renaming or deleting locked files.

Start with matching, saved copies. The host can select a material, Physics Material, Lighting Settings or a compatible ScriptableObject and choose **Assets → PavX → Toggle shared field editing (host)**. Use the same command to finish. A file lock and shared fields are mutually exclusive.

PavX checks edited assets about every 100 ms. Participants can change different fields independently. If two people write the same field from the same starting value, the host keeps the first accepted value. Material parameters include floats, ranges, integers, colors and vectors. Other supported assets use visible, editable serialized values, including curves, gradients, existing array elements and fields inside matching managed references.

End shared editing before reordering elements, changing references, switching shaders or editing subassets. PavX returns to file sync when it detects a layout change such as a resized array. Same-length reorders can look like value changes. Files with oversized fields, unsupported structures or no editable values should use file locks instead. Resolve diverging saved copies in **Project**.

### UI and environment

RectTransform snapshots include anchors, pivot, size delta and anchored position. Use Collaborative Project with matching UI packages for script components. Unity layout drivers may recompute driven dimensions locally. The active shared scene sends fog, ambient settings, skybox, sun, reflection settings, flare and halo values. Referenced assets must be installed. Light baking remains a separate operation.

### Live Preview

Use Unity's usual Edit Mode controls on an unlocked object in a connected workspace. PavX shares one preview per editor automatically. Other participants can play previews on different objects at the same time. Both editors need matching assets, GUIDs and bindings. Wait for project imports to finish first.

Under **Network Control → People → Participants**, clear **Share my Unity previews** to keep playback local. In **Receive previews**, clear a type to remove its incoming previews immediately. Turn it back on to rejoin on the next update. These settings persist for this local project copy. Muting a type on the host does not stop forwarding it to other guests.

| Type | How to preview |
| --- | --- |
| Animation Clip | Select the animated object, open Unity's Animation window and play or scrub a linked clip. Recording is excluded. The clip Inspector can also use its scene Animator or the last selected compatible rig. |
| Animator | Select the scene Animator, then preview a transition or Blend Tree in the Inspector. PavX samples the preview's current and next motions, up to four contributing clips on the preview layer. Selecting a state alone does not start playback. |
| Timeline | Open Timeline on a scene Playable Director and enable preview. Standard Animation, Activation, Audio, Group and Marker tracks are accepted. Custom clips, scripted tracks and control tracks are excluded. |
| Particle System | Use the particle playback and scrubbing controls on a selected or locked system. Collision, triggers and sub-emitters are disabled on preview copies. |
| Audio Source | Play a clip from its Inspector. Select its scene Audio Source first if several emitters use that clip. PavX also follows a selected playing source. Unlinked clips stay local. Playback uses the source volume and mute setting in 2D. |
| Visual Effect Graph | Select an active Visual Effect or attach it to the graph window. Use Unity's effect controls to restart, pause, step or change speed. Both editors need compatible graphics hardware and render pipelines. |

The author keeps using Unity's original preview. Receivers use temporary preview scenes that PavX removes on stop, disconnect or timeout. PavX sends timing and playback changes and compensates for estimated network delay. Paused seeks keep the requested position. Local simulation can vary across hardware. Gameplay scripts, custom callbacks and arbitrary component animation are outside the preview. Some controls use internal Unity Editor APIs tested on Unity 6000.7.1f1.

### Live Asset Editing

Collaborative Project tracks supported asset changes reported by Unity and checks tracked files about every 200 ms. The same project TCP exchange carries saved revisions. If a custom editor does not report changes, save the asset manually. **Network Control → Project → Live Assets** lists tracked files. Hosts can also select an asset and click **Share selected assets** to track it explicitly on the host and connected editors, including late joiners.

| Asset | How to collaborate |
| --- | --- |
| Materials, Physics Materials, Lighting Settings and compatible ScriptableObjects | Auto-save the file or enable shared fields. The host controls lighting assignment per scene. |
| Animation Clips, Animator Controllers, Animator Override Controllers, Audio Mixers, Timeline, Volume Profiles and Render Pipeline Assets | Lock the file before editing. PavX saves the Unity asset and its subassets together. |
| Input Actions, Shader Graph, shader subgraphs, Visual Effect Graph and its subgraphs | Lock the file and save in its own editor. PavX transfers the saved source. Unity reimports it locally. |
| TerrainData | Paint in the scene using the terrain tile system described below. |

Install matching scripts, shaders and packages first. Use standalone assets under Assets. An animation embedded in an FBX stays part of that model. Graph nodes, tracks and animator states do not merge independently. The normal project review rules still apply. For example, incoming changes to mixers, override controllers, timelines and graph sources can require **Accept incoming** in **Project**. Check the revision before accepting and release the lock after saving.

### Collaborative Terrain

Use matching builds on both editors. Create the Terrain and configure its layers, tree and grass prototypes on the host. Use one TerrainData per Terrain. Start from matching projects or enable **Collaborative Project** for supported dependencies including .terrainlayer files. Install missing or unsupported dependencies separately, then request a fresh snapshot.

Wait for **Terrain ready** on Session. Both editors can select the same Terrain and paint different areas. An orange border marks a remote edit. The host gives the first accepted stroke exclusive access to each changed cell for 1.5 seconds after its last update. A large brush can cross cell boundaries. Contested cells revert to the host's data. The grid adapts to resolution and is shared by height, holes, texture weights, trees and detail layers. Terrain data travels on a dedicated reliable UDP channel after the guest confirms it has loaded the layout. Small changes use versioned spans and batches. Grass near the brush gets an early check, with a time-budgeted scan for other changes. Tree additions use incremental updates where possible. Removing or reordering trees can require a full rebuild. Height LOD refreshes are grouped. Structural changes and prototype edits belong on the host.

The guest receives a separate, persistent `Assets/PavX Terrain*.asset` on each snapshot. Save host project assets as well as the scene. Scene-only backups do not include TerrainData or provide shared Undo history. Keep project backups before testing. The current implementation supports heightmaps up to 4097, alphamaps up to 2048, 32 paint layers, 64 detail prototypes, 512 tree prototypes and 5,461 trees per cell. Large maps need extra RAM for the last accepted tile data. Check **Session → Activity** for skipped layouts or missing references.

### Inspector sync

**Collaborative Project** enables installed MonoBehaviour field sync and guests confirm before joining. Nested fields, arrays and dictionaries travel together. Unity 6.7 requires `[SerializeField]` on dictionaries, including public ones. Resolve empty or duplicate keys before syncing. A group can contain up to 4,096 properties across 32 levels and 96,000 encoded bytes. Larger groups produce a warning in **Session → Activity**.

Managed references require matching concrete types. UnityEvent sync only updates scalar arguments of existing listeners with the same target, method and mode.

On a client, **Tools → Health → Request fresh host snapshot** backs up the current scene and requests the host's version. Install missing scripts, packages and shaders separately.

### Full project transfer

1. Save changes and review the shared folders for private files, credentials and redistribution permissions. Use a trusted LAN or VPN.
2. The host chooses **Share Project Copy**. One authenticated recipient can download per session.
3. The guest chooses **Download Project** outside the open project and confirms. Leave the host files unchanged during transfer.
4. Review the new folder before opening it in Unity Hub. Scripts and plug-ins can run when opened. Incomplete copies retain the `.partial` suffix. No automatic launch or merge occurs.
5. For live editing, open the copy and start a new session in either live mode.

### Resume or update a copy

Restart sharing on the host. On the guest select the **same parent folder**, not the previous project itself. Review the folders listed in the confirmation. PavX reuses matching blocks from the newest PavX copy and the newest `.partial` folder there. Keep those folders until the new copy is verified. For unrelated projects, choose separate parent folders.

The sender indexes saved files in batches. Files up to 1 MiB get one SHA-256 digest. Larger files are checked in 1 MiB blocks. Only missing or changed blocks cross the network. Small files travel together in frames up to 1 MiB. LZ4 is used when it saves at least 2%. The dashboard shows application traffic including metadata, bytes reused locally and compression savings.

Each run builds a fresh copy. You need free space for the whole project, even on a repeat download. Older copies and incomplete downloads stay untouched. There is no automatic merge, deletion or reconnection.

The copy includes embedded packages and the package manifest. Registry and Git packages still need to resolve in Unity. External local dependencies may need new paths. A local PavX dependency is remapped when the receiver has a local PavX installation. Linked directories, project caches, Git metadata and common secret filenames are excluded. Review other files yourself.

## Profiles, limits and recovery

- **Profiles** autosave under `%APPDATA%/PavXEngine/Configs` on Windows. The last profile is remembered per project. **Manage profiles** lets you save a copy or restore the previous save. Passwords stay out of profile files.
- **Collaborative Project** streams saved files in authenticated 1 MiB TCP blocks with adaptive LZ4 compression. The Session counters show uncompressed payload bytes. Unity imports run on the main thread and can pause the editor.
- **Full Project Sync** streams up to 1,000,000 files to disk. The destination must have space for a separate copy plus at least 64 MiB. Budget additional space for Unity imports. A stalled transfer times out after 10 minutes.
- **Live UDP transport** allows 256 KiB per authenticated frame and 64 MiB or 120,000 packets per peer per second. Selection messages support up to 4,096 objects.
- **Reconnecting** restores the host’s scene. PavX backs up dirty local scenes on connection loss and again before replacing them. If a required backup fails, save your work locally before rejoining. Local changes do not merge automatically.
- **Crash recovery** checks dirty session scenes after 30 seconds and then every three minutes while ready. A crash can lose changes since the last successful snapshot. Scene copies do not include external assets or Prefab Mode edits.
- **Network Control → Tools → Recovery → Review scene copies** lists interrupted sessions and disconnect drafts. PavX also offers them on the next editor launch. Disconnect and leave Play Mode and Prefab Mode, then choose **Open copy** to load a separate scene alongside the current one. Save the edits you want under a new project filename. **Dismiss** removes the reminder and leaves the backup in `PavXBackups`, subject to normal autosave rotation.

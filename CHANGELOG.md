# Changelog

## 0.6.0-alpha.1

### Host migration

- Transfer hosting to a prepared backup after all guests opt in. The original host rejoins as an editor.
- Recover from an unexpected host loss when a reachable backup retains a majority of the original group. A four-person session needs three survivors. A two-person session supports planned transfers only.
- Finish transfers and exit Prefab Mode before handing over. Unsynchronized edits can be lost. Locks, selections, previews and Undo history reset on migration.

### Presence and Live Preview

- Show remote Move, Rotate, Scale, Rect, Transform and Box Collider handles. Hide gizmos or individual participants locally.
- See join and leave notifications, latency indicators and selection shortcuts. Adjust voice volume for each participant.
- Share supported Unity previews for Animation, Animator, Timeline, particles, audio and VFX with latency compensation and per-type receive settings.

### Asset editing and testing

- Add asset handlers for animation clips, override controllers, mixers, Timeline and render pipeline assets. Sync saved Shader Graph, VFX Graph and Input Actions sources.
- Share serialization code across components and assets. Support independent field changes on compatible physics materials and lighting settings.
- Add four-editor migration tests, paired gizmo and preview tests and an automated 60 FPS demo.

### Compatibility

- Update hosts and guests together. Scene protocol 21 replaces 20. Project protocol 3 is unchanged.
- Both package variants declare Unity animation, audio, director and particle system dependencies. External requires the project's own LiteNetLib 2.1.2.

## 0.5.0-alpha.1

### Recovery and Undo

- Offer scene copies after an editor crash and keep unsynced local drafts available after reconnecting. Open copies alongside the current scene from **Tools → Recovery → Review scene copies**.
- Synchronize local Unity Undo and Redo by recorded scene fields. Protect newer peer edits and keep remote component changes out of local Undo history.

### Workspaces and transfers

- Group Network Control into five tabs in one row. Expand Activity under Session, Live Assets under Project, and Second Editor or Health under Tools.
- Load scenes on demand in Collaborative Project. Keep editing when the host closes a scene, join another editor’s live copy and publish changes with **Save scene to project**. The host must stay connected.
- Stream full working scenes and object IDs over encrypted TCP in 1 MiB blocks. Verify both files with SHA-256 before import. Remove the 128 MiB workspace snapshot limit.
- Reuse the last scene snapshot and saved scene blocks. Show transfer progress in Network Control, allow guests to cancel a workspace download and spread scene setup across editor updates.

### Communication

- Add session chat, object comments and opt-in Windows push-to-talk via Opus on a separate sequenced channel.
- Configure the talk key, voice activation threshold, audio devices and levels locally. Test the microphone without transmitting.

### Compatibility

- Update the host and all guests together. Scene protocol 20 is incompatible with 0.4.0-alpha.1. Project protocol 3 is unchanged.
- Both variants include Concentus and NAudio. External requires a separate LiteNetLib 2.1.2 installation.
- Voice capture and playback require Windows. Recovery covers scene snapshots. External assets and changes since the last snapshot require separate backups.

## 0.4.0-alpha.1

### Collaborative Project (experimental)

- Choose **Scene Only** to use existing local assets or **Collaborative Project** to share saved files and live scene edits. The host sets the mode, update interval, guest limit and starting role.
- Review differences in `Assets`, `Packages` and `ProjectSettings` before joining. Approve scripts and package changes separately from routine asset updates. PavX asks Unity Package Manager to resolve dependencies and attempts to reconnect after successful script reloads.
- Share saved assets at their original paths over TCP. Live sync waits for Unity metadata so new assets keep their GUIDs and prefab references.
- Use `.pavxignore` for team exclusions and `Library/PavX/ignore` for personal rules. Keep local work in `Assets/NotSync/` by default.
- Review conflicts, compare text revisions, restore files and export checkpoints. Team history shows who changed each file.

### Editing together

- Open **People → Workspaces** to see who is editing each scene or prefab. Switch active scenes independently and request additional scenes or prefabs from the host.
- Edit saved prefabs together in Prefab Mode. Guests work on separate copies and the host saves the shared result.
- Sculpt and paint different areas of the same Terrain with short region locks. Synchronize heights, holes, textures, trees and grass.
- Auto-save supported materials, Volume Profiles, ScriptableObjects, Lighting Settings, Physics Materials and Animator Controllers. Lock files or share individual supported material and ScriptableObject fields.
- Synchronize RectTransform layouts, installed MonoBehaviour fields and scene environment settings. Session object IDs stay in memory.

### Performance

- Reuse matching saved scenes and send unsaved edits plus object IDs. In a local [5,000-object benchmark](Tests~/README.md#scene-join-benchmark), median join time dropped from 4.32 s to 1.71 s after initial project sync.
- Send Terrain changes on a separate reliable UDP channel, batch height updates and prioritize grass near the brush.
- Stream prefab snapshots to disk and verify them before import. Remove fixed byte caps for prefab snapshots, cumulative session transfers and full project copies.

### Upgrade notes

- **Update both editors.** Scene protocol 16 and project protocol 3 are incompatible with the previous alpha. Scene Only uses UDP. Collaborative Project requires TCP and UDP on the same host port (default `9050`).
- **Back up your project before joining.** Applying the host’s version can replace or delete guest files. The old Scene + Assets importer is gone. Existing `Assets/PavXShared/` folders now follow normal project sync and exclusion rules.
- Use **Share Project Copy** and **Download Project** for one-time transfers.
- PavX encrypts and authenticates UDP and TCP application payloads. Connection metadata remains visible and local history is stored in plaintext. Only accept code and packages from trusted teammates.

## 0.3.0-alpha.2

- Fixed NullReferenceException when rendering remote object outlines.
- Reduced local network update interval to 1 ms.
- Removed the Scene View refresh rate limit during local testing.
- Improved visual smoothness when using two Unity Editors.

## 0.3.0-alpha.1

- Add Second Editor for local Edit Mode testing with an independent project copy and optional loopback host and client.
- Require Unity 6.7 (6000.7) and scene protocol 7 on all live peers. Full Project Sync keeps TCP protocol 2.
- Replace legacy instance IDs and the custom outline shader with Unity entity IDs and native outlines. Preserve the actual lock owner on clients.
- Move the session window to UI Toolkit with a virtualized activity list, toolbar access and a Scene View overlay.
- Add local scene checks, client comparisons with the host and a confirmed snapshot refresh.
- Group nested MonoBehaviour fields and verify managed reference types and existing event bindings before applying changes.

## 0.2.0-alpha.1

- Moved Full Project Sync to a dedicated authenticated TCP connection. Update both peers. Live editing still uses LiteNetLib over UDP.
- Added SHA-256 comparison, 1 MiB block resume, small-file batching and adaptive LZ4 compression.
- Added transfer counters for traffic, locally reused data and compression savings.

- Added Scene Only, Scene + Assets and a confirmed Full Project Sync download to a separate project folder.
- Reworked the session dashboard, guest controls and searchable activity log.
- Added profile autosave, previous-save recovery and per-project profile selection.
- Raised live import limits to 128 MiB per asset and 8 GiB per sender with progress-based timeouts.

## 0.1.0-alpha.1

- Added the PavX Network Noncommercial Source-Sharing License 1.0.
- Initial Unity Package Manager distribution for protocol 6.
- Live hierarchy, component and transform updates, host locks and viewer permissions.
- Optional asset transfer, prefab operations, reconnect and scene backup.
- Editor-only network assembly and separate runtime identity.

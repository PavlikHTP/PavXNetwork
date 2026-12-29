<div align="center">

# PavX Network

**Build a Unity scene together in real time, directly in Edit Mode.**

Unity 6.7+ &nbsp; · &nbsp; 0.5.0-alpha.1 &nbsp; · &nbsp; Noncommercial use

[Quick start](#quick-start) &nbsp; / &nbsp; [User guide](Documentation~/index.md) &nbsp; / &nbsp; [Changelog](CHANGELOG.md) &nbsp; / &nbsp; [Report a bug](https://github.com/PavlikHTP/PavXNetwork/issues)

</div>

---

Place props while a teammate sculpts the hillside. Open a prefab together, or work in separate scenes and see where everyone is editing. One Unity Editor hosts the session. Each guest works in their own editor.

| In the editor | What you can do |
| --- | --- |
| **Scene View** | Follow a teammate’s camera and see who has an object selected and locked. |
| **Terrain** | Paint different areas of the same terrain at once. Orange borders mark another editor’s brush region. |
| **Workspaces** | Switch between additive scenes independently or join a shared prefab in Prefab Mode. |
| **Project History** | Review incoming changes, compare text revisions and restore earlier files. |

> [!IMPORTANT]
> Update the host and all guests to **0.5.0-alpha.1**. Scene protocol **20** is incompatible with **0.4.0-alpha.1** (protocol 16). Project protocol **3** is unchanged.

## What's new in 0.5

- **Independent scenes.** In Collaborative Project, use **People → Workspaces → Open & switch scene**. You can keep editing after the host closes your scene as long as the host stays connected. Use **Save scene to project** to publish your working copy.
- **Chat and voice.** Leave a comment on a selected object or send a message in **Chat**. On Windows, enable voice and hold **F8** to talk. Change the key, check your microphone or enable voice activation in **Chat → Settings**.
- **Undo and recovery.** Undo tracks your own edits to supported scene fields and protects newer changes from teammates. After a crash or reconnect, check **Tools → Recovery → Review scene copies** for local drafts. Recovery uses snapshots and cannot merge edits automatically.
- **Large scenes.** Working scenes stream over TCP with progress, cancellation and reuse of matching blocks. The previous 128 MiB snapshot cap is gone.

## Quick start

### Install PavX 0.5.0-alpha.1

Extract the package or use a local checkout. In Unity, open **Window → Package Management → Package Manager → + → Install package from disk** and select PavX’s `package.json`.

<details>
<summary>Install from Git</summary>

Choose **Install package from git URL** and paste one URL. Unity needs Git on your PATH.

**Default** includes LiteNetLib 2.1.2 for the Editor.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.5.0-alpha.1
```

**External** requires an existing LiteNetLib 2.1.2 installation for .NET Standard 2.1.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.5.0-alpha.1-external
```

Both variants bundle Concentus and NAudio. Install only one variant. If moving from an Assets installation, commit your project first and remove the old PavXNetwork scripts.

</details>

### Try it solo

1. Save a test scene and leave Play Mode.
2. Choose **PavX → Host + Open Second Editor** and confirm the project copy.
3. Wait for the second editor to import and connect. Move a cube in one window and watch it move in the other.

Both windows are full Unity editors. The first launch builds a separate Library. Later launches reuse the copy. [Second editor options](Documentation~/index.md#test-with-two-editors)

### Invite a teammate

> [!WARNING]
> Use backed-up copies on a trusted LAN or VPN. **Apply all and join** can replace files and delete guest-only files from shared folders. Review incoming scripts and packages before approving them.

Open **PavX → Network Control → Session** on both machines. The host chooses how much to share.

| Mode | Best for | Connection |
| --- | --- | --- |
| **Scene Only** | Editing a scene when both projects already have the same assets and scripts | UDP |
| **Collaborative Project** · Experimental | Aligning project files, sharing saved assets and tracking revisions alongside scene edits | UDP + TCP |

1. **Host** — Open the scenes to share, choose **Host**, set a unique password of at least 12 characters and click **Start host**.
2. **Guest** — Choose **Join**, enter the host’s IPv4 address, port (default `9050`) and password, then click **Join session**. Review the settings and any file changes.
3. **Both** — Open **People → Workspaces** to see where everyone is editing. In Collaborative Project, use **Save scene to project** to share a saved revision.

## What happens to my files?

- **Keep work private.** Put local files in `Assets/NotSync/` or set [team and personal exclusions](Documentation~/index.md#exclusions) before hosting. Scene objects may still reference excluded files.
- **Reconnect faster.** When a saved scene matches, PavX opens a working copy and transfers unsaved edits plus object IDs. In a [local test with 5,000 objects](Tests~/README.md#scene-join-benchmark), median join time fell from **4.32 s to 1.71 s** after the initial sync.
- **Recover changes.** Local history lives in `PavXBackups/Project`. Keep it out of Git. [Review conflicts and restore files](Documentation~/index.md#collaborative-project-experimental)
- **Send a one-time copy.** Use [Share Project Copy](Documentation~/index.md#full-project-transfer) to transfer a saved project before starting a live session.

PavX encrypts and authenticates scene edits, file transfers, chat and voice in transit. Connection metadata remains visible. Protect project files and local history separately on disk.

## Explore the guide

[Prefab Mode](Documentation~/index.md#workspaces-and-prefab-mode) · [Terrain](Documentation~/index.md#collaborative-terrain) · [Live assets](Documentation~/index.md#live-asset-editing) · [File locks](Documentation~/index.md#file-locks-and-shared-fields) · [Recovery and limits](Documentation~/index.md#profiles-limits-and-recovery) · [Run tests](Tests~/README.md)

## License


**Noncommercial use only.** Commercial use, including monetized games, requires separate written permission.

If you distribute PavX Network or let others use a modified version over a network, publish that version’s complete package source under the same license. Share a free, public link that requires no sign-in. Keep it available throughout distribution or network use and for at least three years afterward.

Private changes you neither distribute nor share over a network may stay private. Your independent game code, scenes, and assets may also stay private.

See [LICENSE.md](LICENSE.md) for full terms. See [Third Party Notices](Third%20Party%20Notices.md) for LiteNetLib, Concentus and NAudio.

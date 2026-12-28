# PavX Network

Edit Unity scenes together in real time. Host a session, lock objects by selecting them, and give teammates view-only access.

**0.3.0-alpha.2** · Unity 6.7 LTS (6000.7+) · Scene protocol 7 · Project protocol 2

> ⚠️ Use a copy of your project on a trusted LAN or VPN. Packets are authenticated but unencrypted. Enable automatic asset imports and MonoBehaviour edits only for trusted teammates.

## 📦 Installation

**From disk** — In **Window → Package Management → Package Manager → + → Install package from disk**, select the package’s root `package.json`.

**From Git** — Once the tags are published, choose **Install package from git URL** and paste one URL below. Unity must be able to run Git.

**Default** · Includes LiteNetLib 2.1.2 for the Editor.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.3.0-alpha.2
```

**External** · Choose this if you already have LiteNetLib 2.1.2 for .NET Standard 2.1 installed, for example via NuGetForUnity.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.3.0-alpha.2-external
```

Install only one variant. If upgrading from an `Assets` installation, commit your project first, then remove the old PavXNetwork scripts. Script GUIDs are preserved.

## 🔄 Choose a sync mode

Open **PavX → Network Control → Session**. Select **Host** or **Join**. Use the same mode, port number (default `9050`) and unique password (12+ characters) on both computers. Guests enter the host’s IPv4 address. Live sessions use UDP. Full Project Sync uses TCP on the same port number. Install the updated package on both machines.

| Mode | What arrives |
| --- | --- |
| Scene Only | Live edits using assets already installed on both machines. |
| Scene + Assets | Live edits plus supported models, textures, materials, audio, animations and prefabs in `Assets/PavXShared`. No source code or DLL imports. |
| Full Project Sync | A separate, one-time copy of saved files under `Assets`, `Packages` and `ProjectSettings`, including scripts, plug-ins and shaders. |

### Editor controls

- **Session** saves profiles automatically and tracks live imports or project transfers.
- **People** lets you follow a peer. Hosts can share their view, change guest roles or disconnect guests. Right-click a name for actions.
- **Health** checks the active scene for missing scripts, empty material slots and shader issues. On a connected client it also compares Unity versions, pipelines, packages, layers, sync options and scene structure against the host. This check does not compare every property or file.
- **Activity** filters logs and copies the visible entries. Right-click an entry to copy one line.

The **PavX** toolbar button opens the window. Enable the **PavX Network** overlay in Scene View for quick access to connected peers. Colored outlines and Hierarchy badges show who holds each lock.

### Test with two editors

Save the scene and leave Play Mode. Choose **PavX → Host + Open Second Editor** or click **Host + Open Second Editor** on the **Session** tab. Confirm the destination to start a local test. For more options, open **PavX → Second Editor** or the **Test** tab in Network Control.

- **Host + Open Client** starts a local session on `127.0.0.1` with an automatic port and a temporary password. A second full Unity Editor opens the copy and joins after import. Use the two checkboxes to test asset imports and installed script fields. Changes in either window can affect the host scene.
- **Open Only** opens the second project without starting a session.

The first launch copies saved files from `Assets`, `Packages` and `ProjectSettings` to a sibling folder named `<project> - PavX Client`. Unity builds a separate Library. Linked directories, caches and common secret files are skipped. External local packages, including PavX when installed from disk, can still point to the same source. The client keeps its profiles under its own `Library/PavXProfiles`.

Close the client before starting another test. Reopening keeps its files and imports. Use **New copy…** for a fresh snapshot after changes to scripts, packages or settings. Older copies stay on disk. Ending a session leaves both editors open.

### Live sessions

Save your work, open one scene in Edit Mode and match package versions, scripts, render pipelines and layers. Select **Start host** and **Join session**. Missing tags used by host objects are added to the client project and persist after disconnect. Enable MonoBehaviour field sync only with trusted users.

Selection locks objects. **People** shows latency, following and host controls. Use **Activity** to filter warnings or copy the log. Apply prefab changes from **PavX → Prefab** on the host.

### Inspector sync

Enable **Sync installed MonoBehaviour fields** on both ends. Nested fields, arrays and dictionaries travel together. Unity 6.7 requires `[SerializeField]` on dictionaries, including public ones. Resolve empty or duplicate keys before syncing. A group can contain up to 2,048 properties across 32 levels and 48,000 encoded bytes. Larger groups produce a warning in **Activity**.

Managed references require matching concrete types. UnityEvent sync only updates scalar arguments of existing listeners with the same target, method and mode.

On a client, **Health → Request fresh host snapshot** backs up the current scene and requests the host's version, including another attempt to import supported dependencies in **Scene + Assets**. Install missing scripts, packages and shaders separately.

### Full project transfer

1. Save changes and review the shared folders for private files, credentials and redistribution permissions. Use a trusted LAN or VPN.
2. Select **Full Project Sync** on both machines. The host chooses **Share project copy**. One authenticated recipient can download per session.
3. The guest chooses **Download / resume** outside the open project and confirms. Leave the host files unchanged during transfer.
4. Review the new folder before opening it in Unity Hub. Scripts and plug-ins can run when opened. Incomplete copies retain the `.partial` suffix. No automatic launch or merge occurs.
5. For live editing, open the copy and start a new session in either live mode.

### Resume or update a copy

Restart sharing on the host. On the guest select the **same parent folder**, not the previous project itself. Review the folders listed in the confirmation. PavX reuses matching blocks from the newest PavX copy and the newest `.partial` folder there. Keep those folders until the new copy is verified. For unrelated projects, choose separate parent folders.

The sender indexes saved files in batches. Files up to 1 MiB get one SHA-256 digest. Larger files are checked in 1 MiB blocks. Only missing or changed blocks cross the network. Small files travel together in frames up to 1 MiB. LZ4 is used when it saves at least 2%. The dashboard shows application traffic including metadata, bytes reused locally and compression savings.

Each run builds a fresh copy. You need free space for the whole project, even on a repeat download. Older copies and incomplete downloads stay untouched. There is no automatic merge, deletion or reconnection.

The copy includes embedded packages and the package manifest. Registry and Git packages still need to resolve in Unity. External local dependencies may need new paths. A local PavX dependency is remapped when the receiver has a local PavX installation. Linked directories, project caches, Git metadata and common secret filenames are excluded. Review other files yourself.

## 🛠️ Profiles, limits and recovery

- **Profiles** autosave under `%APPDATA%/PavXEngine/Configs` on Windows. The last profile is remembered per project. **Manage profiles** lets you save a copy or restore the previous save. Passwords stay out of profile files.
- **Scene + Assets** supports 128 MiB per file including metadata (4 MiB max for metadata), 8 GiB per sender per connection and a 128 MiB scene packet queue. Review local conflicts manually.
- **Full Project Sync** streams up to 128 GiB and 500,000 files to disk. A stalled transfer times out after 10 minutes.
- **Reconnecting** restores the host’s scene. Use **PavX → Recovery** to recover unsynced edits from `PavXBackups`. Changes do not merge automatically.

## 📄 License

**Noncommercial use only.** Commercial use, including monetized games, requires separate written permission.

If you distribute PavX Network or let others use a modified version over a network, publish that version’s complete package source under the same license. Share a free, public link that requires no sign-in. Keep it available throughout distribution or network use and for at least three years afterward.

Private changes you neither distribute nor share over a network may stay private. Your independent game code, scenes, and assets may also stay private.

See [LICENSE.md](LICENSE.md) for full terms. LiteNetLib uses the [MIT license](Third%20Party%20Notices.md).

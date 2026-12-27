# PavX Network

Edit Unity scenes together in real time. Host a session, lock objects by selecting them, and give teammates view-only access.

**0.1.0-alpha.1** · Unity 2021.3 LTS · Protocol 6

> ⚠️ Use a copy of your project on a trusted LAN or VPN. Packets are authenticated but unencrypted. Enable automatic asset imports and MonoBehaviour edits only for trusted teammates.

## 📦 Installation

**From disk** — In **Window → Package Manager → + → Add package from disk**, select the package’s root `package.json`.

**From Git** — Once the tags are published, choose **Add package from git URL** and paste one URL below. Unity must be able to run Git.

**Default** · Includes LiteNetLib 2.1.2 for the Editor.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.1.0-alpha.1
```

**External** · Choose this if you already have LiteNetLib 2.1.2 for .NET Standard 2.1 installed, for example via NuGetForUnity.

```text
https://github.com/PavlikHTP/PavXNetwork.git#v0.1.0-alpha.1-external
```

Install only one variant. If upgrading from an `Assets` installation, commit your project first, then remove the old PavXNetwork scripts. Script GUIDs are preserved.

## 🚀 Start a session

1. Match the package version, scripts, dependencies, layers, and tags on every machine. Save your work and open a single scene in Edit Mode.
2. Open **PavX → Network Control**. Enter a nickname and a shared password unique to this session (at least 12 characters).
3. **Host** — Click **Start Host** and share your IPv4 address and UDP port (default `9050`) with your team.
4. **Peers** — Enter the host’s address and port, then click **Join Peer**. Unity opens the host’s scene when you connect.

Selecting an object locks it for other users. The host can assign viewers and apply shared prefab changes from **PavX → Prefab**.

## 🛠️ Alpha limits and recovery

- **Asset transfers** exclude source code and DLLs. Each file can be up to 32 MiB including metadata. Each sender can transfer up to 256 MiB per connection.
- **Imports** go to `Assets/PavXShared`. Review local conflicts manually.
- **Reconnecting** restores the host’s state. Use **PavX → Recovery** to recover unsynced edits from `PavXBackups`. Changes do not merge automatically.

## 📄 License

**Noncommercial use only.** Commercial use, including monetized games, requires separate written permission.

If you distribute PavX Network or let others use a modified version over a network, publish that version’s complete package source under the same license. Share a free, public link that requires no sign-in. Keep it available throughout distribution or network use and for at least three years afterward.

Private changes you neither distribute nor share over a network may stay private. Your independent game code, scenes, and assets may also stay private.

See [LICENSE.md](LICENSE.md) for full terms. LiteNetLib uses the [MIT license](Third%20Party%20Notices.md).

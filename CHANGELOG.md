# Changelog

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

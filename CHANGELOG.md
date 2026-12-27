# Changelog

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

# Tail for Windows

A Windows WPF desktop viewer for following text files, including logs, TXT, JSON, XML and source code.

## Download

- [Build 2 — version 2.0.0](https://github.com/pbpetrov/tail-for-windows/releases/tag/v2.0.0)
- [Build 1 — version 1.0.0](https://github.com/pbpetrov/tail-for-windows/releases/tag/v1.0.0)

Each release includes a portable Windows x64 app, the matching source archive and SHA-256 checksums. Extract the portable ZIP and open `app/TailForWindows.exe`; the .NET runtime is included.

## Features in build 2

- Multiple live file tabs with pause/resume and auto-scroll.
- Separate, saved colors for case-insensitive words and phrases.
- Literal and regex include/exclude filters and search.
- Page navigation by beginning/end, byte offset or percentage.
- Configurable refresh, font and wrapping; Unicode and legacy encoding selection.
- Drag/drop and command-line opening; view export and file merging.

[Detailed usage and limitations](README.txt) · [Changes per build](CHANGELOG.md) · [Release procedure](RELEASING.md)

## Large-file evidence

The reader uses 64-bit positions and bounded reads rather than loading the whole file. The tested NTFS sparse-file limit was **17,592,185,978,880 bytes** on a 4 KiB-cluster volume. Larger offsets were simulated through 35 PiB and the signed 64-bit boundary. **Actual ReFS maximum support remains unverified.**

Find/filter/export use the currently displayed buffer/page, not a whole-file scan. See [validation](docs/validation-v2.txt) for exact coverage and limits.

## Build

Use Windows and the .NET SDK selected by `source/global.json`:

```powershell
.\source\build.ps1
```

The script runs checks headlessly and publishes the portable app under `source/artifacts/app`. The sparse boundary check requires an NTFS test workspace.

## Version history

Git tags `v1.0.0` and `v2.0.0` identify the matching source for the two published builds. Release notes and `CHANGELOG.md` record features, fixes and validation limits for each build. Published archives are retained unchanged.

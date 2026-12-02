# Changelog

Each published build has a version tag, release notes, matching source, portable Windows x64 archive and SHA-256 checksums. Changes below describe the shipped builds.

## 2.0.3 — 2026-12-02

- Corrected the icon format for the Start menu shortcut that appeared blank in 2.0.2. The installer now uses a Windows executable icon resource for both the shortcut and Installed apps.

## 2.0.2 — 2026-12-02

- Replaced the old terminal badge in the main app header with the approved icon and applied it to the Highlight words dialog.

## 2.0.1 — 2026-12-02 (local build)

- Added the Tail for Windows icon to the Windows executable and main window. The cyan T and downward arrow represent following new text, and the colored lines represent word highlighting.
- Added a Windows x64 MSI that installs under Program Files and registers the Start menu shortcut and uninstall entry. The installed app stores settings per user in Local AppData. The portable ZIP keeps settings beside the executable.

## 2.0.0 — 2026-12-02

### Added

- Saved word colors, open/recent files, refresh interval and display preferences.
- Multiple files in independently followed tabs, including per-tab pause/resume.
- Case-insensitive literal/regex include and exclude filters and regex search.
- Beginning, previous/next page, byte-offset and percentage navigation across the file.
- Adjustable refresh from 100 ms to 30 minutes; wrapping, font family and font size.
- Custom named/hex colors for each word or phrase.
- Explicit legacy encoding/code-page selection, alongside Unicode detection.
- Drag-and-drop and command-line multi-file opening, with encoding, interval and filter options.
- UTF-8 export of displayed filtered rows and exact-byte file merging with cancellation and input protection.

### Changed

- Live read batches increased from 256 KiB to 4 MiB.
- File identity handling supports the 128-bit IDs used by ReFS, with the older API as fallback.
- Navigation uses 64-bit offsets and bounded 256 KiB pages; percentage calculations preserve large-offset precision.
- Export/merge publish completed temporary output atomically; access-denied errors are displayed.

### Validation and limits

- 34 headless checks passed; release build had zero warnings/errors.
- Native UI verified tabs, filters, custom colors, page navigation, wrapping/font changes, export and restored settings.
- Real NTFS sparse-file checks passed through **17,592,185,978,880 bytes** (16 TiB minus 64 KiB), the observed boundary on the tested 4 KiB-cluster volume. Windows rejected one additional byte.
- The actual reader passed simulated 8 PiB, 35 PiB and signed 64-bit boundary checks. Real ReFS maximum and larger-cluster NTFS maximum remain **unverified**.
- Find/filter/export operate on the current buffer/page. Retention remains bounded to 20,000 lines and 2,000,000 UTF-16 characters per tab; initial reads are at most 4 MiB.
- Merge concatenates bytes in dialog order; it does not sort timestamps or convert encodings.

See [build 2 validation](docs/validation-v2.txt) and the [source changes from build 1](https://github.com/pbpetrov/tail-for-windows/compare/v1.0.0...v2.0.0).

## 1.0.0 — 2026-12-02

Initial Windows WPF desktop build.

- Live, read-only tail of text-based files, including TXT, JSON, XML and source code.
- Initial last-line selection, pause/resume, search, auto-scroll and copy.
- Separate case-insensitive literal word/phrase colors, using preset colors.
- UTF-8/UTF-16/UTF-32 BOM detection and incremental decoding.
- File replacement, truncation, temporary missing-file and lock recovery.
- Bounded reading and display retention instead of loading the whole file.

Validation: 23 headless checks passed. Native UI verified opening a sample file and separate red/purple word highlighting. See [build 1 validation](docs/validation-v1.txt).

Limits: one monitored file, session-only rules, fixed 500 ms refresh, 256 KiB append batches, no whole-file navigation or large-storage boundary validation. Initial reads are limited to 4 MiB; retained text to 20,000 lines and 2,000,000 UTF-16 characters.

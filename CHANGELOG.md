# Changelog

Each published build has a version tag, release notes, matching source, portable Windows x64 archive and SHA-256 checksums. Changes below describe the shipped builds.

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

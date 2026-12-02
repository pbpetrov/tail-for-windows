# Recording changes for each build

For each future published build:

1. Assign a new version and update `Version` in `source/TailForWindows/TailForWindows.csproj`.
2. Add a dated section to `CHANGELOG.md` describing the shipped additions, fixes, behavior changes and known limitations relative to the previous build.
3. Run the relevant checks headlessly. Record the exact source commit and results in a version-specific validation file under `docs/`; distinguish real-storage tests from simulated offsets.
4. Build the Windows x64 app and package its matching source. Exclude local settings, credentials, generated intermediates and personal test data.
5. Compute SHA-256 checksums for the exact release archives and executable. Record the source-file manifest.
6. Commit the release record with the configured human Git identity and create an annotated `v<version>` tag pointing to that source commit.
7. Publish a GitHub Release for the tag with the portable app, matching source archive, checksum file, validation record and version-specific release notes. Include a comparison link to the preceding tag.
8. Verify repository visibility, tag/commit, published asset names/sizes/digests and the latest-release designation.

Do not silently replace a previously published build with different bytes. Publish a new version for corrections so users can identify the exact build and its changes.

TAIL FOR WINDOWS 2.0

Start
Extract the portable ZIP into a folder you can write to, then double-click
TailForWindows.exe. The Windows x64 package includes its .NET runtime.
The source package includes the WPF application and headless checks.

Open and follow
Browse accepts multiple files. Each file opens in a tab and continues to follow
while another tab is selected. Drop files onto the log viewing area to open them.
The x on a tab closes that monitor. Recent files can be reopened from the menu.
TXT, LOG, JSON, XML and source-code extensions are treated as text; this is a
viewer, not a syntax-aware editor. Monitored files are opened read-only.

Pause/Resume applies to the selected tab. Resume catches up from its cursor.
End / Follow reloads the latest tail and turns on auto-scroll. Initial lines
controls the next open/reload. Refresh controls polling for every tab, from
100 milliseconds to 30 minutes. Rotation, truncation, changed tail bytes and
temporary missing/locked files are handled by retrying on the next poll.

Word colors
Highlight words > Add word. Double-click the phrase cell to edit it. Choose a
preset color or type a named color / #RRGGBB in the color field, then Apply.
Each phrase has its own color; literal substring matching ignores case.
Up to 32 rules, 200 characters each. At the same starting position the longest
phrase wins. Rules apply to every tab and are saved across restarts.

Find and filter
Find next/Previous (F3/Shift+F3) search the currently displayed rows and wrap.
Filtering includes matching lines, or excludes them when Exclude matches is
checked. Apply filter or Enter applies the expression; Clear removes it.
Regex enables regular expressions for both Find and Filter. Matching ignores
case. The regex engine rejects lookarounds and backreferences and uses a timeout
to bound costly expressions. Invalid expressions leave the accepted filter intact.
Find, filter and Export view operate on the current live buffer or selected page,
not an automatic scan/export of the entire file. Page fragments can split lines.

Browse anywhere in a file
Beginning opens the first page. Next page advances; Previous page follows recent
navigation history (up to 100 pages), then moves back by a page. Go accepts an
exact byte offset, such as 4294967296, or a percentage, such as 50%.
Pages contain up to 256 KiB. Byte positions use 64-bit integers. The page remains
a snapshot while live following continues in the background; End / Follow returns
to the live tail. Displayed row numbers are local to the current buffer/page.

Display and encoding
Wrap, font family and font size apply immediately and are saved. Auto detects
UTF-8/UTF-16/UTF-32 BOMs, otherwise it uses UTF-8. For legacy files select an
encoding name or enter a numeric code page (for example 1252 or 850), then Set.
Set reloads the selected file and establishes the default for future opens.
UTF-8, UTF-16 LE/BE and UTF-32 sequential page boundaries are tested. Arbitrary
byte jumps can start within a character or line. Other legacy multibyte/stateful
encoding page boundaries have not been validated.

Save and merge
Export view writes the displayed filtered rows to UTF-8 text with Windows line
endings, without row numbers or colors. It does not modify the monitored source.
Merge files concatenates exact bytes in the order returned by the file-selection
dialog. It does not sort timestamps, insert separators, or convert encodings/BOMs.
Use compatible input encodings and trailing line breaks when combining text logs.
Each input's length is captured when that input is opened. Ongoing rewrites are
not transactionally frozen. Export/merge use a temporary output and publish it
after completion; cancellation preserves any previous destination. The current
inputs, monitored paths and settings file cannot be selected as the output.

Saved workspace
settings.json beside the executable stores word colors, open/recent paths,
refresh interval, font, wrapping, initial line count, auto-scroll and the default
encoding. The app folder must be writable for persistence. On startup the saved
paths reopen unless command-line paths were supplied. Per-tab filters, search,
pause state, page position and per-tab encoding overrides are session state.
Unreadable/invalid settings are preserved and automatic saving is disabled for
that session, with a message in the status area.

Command line
TailForWindows.exe "C:\Logs\server.log" "C:\Logs\worker.json"
TailForWindows.exe --interval 250 --encoding 1252 --filter "error|warn" --regex "C:\Logs\server.log"
Options: --interval <100..1800000 milliseconds>, --encoding <name or number>,
--filter <text>, --regex. Use -- before paths whose names begin with --.
Ctrl+O opens files, Ctrl+F focuses Find, Ctrl+C copies selected log rows.

Large files and resource limits
There is no application-imposed total-file-size cap below the signed 64-bit
file-offset range. The app reads bounded regions instead of loading a whole file.
Actual limits depend on the filesystem, Windows version, cluster size and access.
This is not a claim that every Windows filesystem maximum has been tested.

Verified on this machine: NTFS, 4,096-byte clusters, maximum successful sparse
file length 17,592,185,978,880 bytes (16 TiB minus 64 KiB). One additional byte was
rejected by Windows. Tail reads, append following and end-page navigation passed.
Only 393,216 bytes were allocated for the largest sparse fixture; it was deleted.

Microsoft documents up to 8 PB for NTFS with appropriate cluster sizes and 35 PB
for ReFS. The actual reader passed virtual-stream tests at 8 PiB, 35 PiB and
9,223,372,036,854,775,807 bytes. These validate offset arithmetic and bounded reads,
not actual 8 PB NTFS / 35 PB ReFS storage. Real ReFS maximum remains UNVERIFIED.
Release validation on the build machine: 34 headless checks passed, zero failed.

Initial tail reads at most 4 MiB and then selects the requested last lines.
Live polls read at most 4 MiB per file; excess appended data is caught up in later
polls. Each tab retains at most 20,000 lines and 2,000,000 UTF-16 characters.
Older buffered text is discarded, but remains accessible through page navigation.
Memory and I/O usage grow with the number of tabs. Very long lines, many colored
matches and wrapping can increase rendering work. No sustained-ingestion-rate,
unlimited-tab-count, network-share or full-file export performance guarantee is made.
Changes outside the cursor's 64-byte anchor can escape rewrite detection when
the same file is rewritten without shrinking; tailing primarily targets appends.

Build from source
Use the .NET SDK selected by source/global.json on Windows. Run source/build.ps1.
It restores dependencies using the supplied NuGet.Config, runs checks headlessly,
then publishes a self-contained win-x64 executable to source/artifacts/app.
The full check suite requires an NTFS workspace for its sparse boundary check;
it creates sparse test fixtures, validates them, and deletes the huge sparse file.
Ordinary tiny fixtures remain in the temporary test directory printed by the run.

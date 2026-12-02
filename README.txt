TAIL FOR WINDOWS 1.0
====================

START
Open app\TailForWindows.exe. Windows x64. The portable executable includes its .NET runtime.
No installer or administrator rights are required.

USE
1. Click Browse and select any local text-based file, regardless of its extension.
2. The view opens at its latest 500 lines and follows new text every 500 ms.
   Change "Start with" before opening a file to use 100, 500, 1,000 or 5,000 lines.
3. Pause freezes reading after any current bounded read finishes. Resume catches up
   with appended text still present in the file.
4. Auto-scroll follows the bottom. Turn it off to inspect older buffered lines.
5. Enter text in the search field; Find next / Previous selects its matching line.
   Search ignores case, wraps within the retained buffer, and disables auto-scroll.
6. Click Highlight words, then Add word. Double-click the word cell, enter a word or phrase and choose its text
   color. Add further rows for other colors, then Apply. Existing and newly received
   text use these rules. Remove selected deletes a rule. Cancel discards edits.

HIGHLIGHT RULES
Rules match literal text, ignoring case, including occurrences inside larger words.
For example, "error" colors ERROR, Error, and errors.
Each of up to 32 rules has one of eight colors. At the same starting position, the
longest matching phrase wins. Matches do not span multiple lines.
Rules are retained for the current app session and across files opened in it.
They are not saved after closing the app.

SHORTCUTS
Ctrl+O          Browse
Ctrl+F          Focus search
Enter / F3      Find next (Enter while typing in search)
Shift+F3        Find previous
Ctrl+C         Copy selected lines
Ctrl/Shift+click selects multiple lines. Right-click also offers Copy selected lines.

FILE BEHAVIOR AND LIMITS
- Source files are opened read-only with read/write/delete sharing.
- UTF-8 is the default. A byte-order mark enables UTF-8, UTF-16 LE/BE or UTF-32 LE/BE.
  Legacy ANSI encodings and Unicode without a BOM other than UTF-8 are not detected.
- Files are treated as plain text. JSON, XML and code need not be syntactically valid.
  This app does not pretty-print, compile or edit them.
- Initial reads examine at most the final 4 MiB. Very long files may therefore
  display fewer than the requested initial lines. Subsequent reads use 256 KiB
  batches. The view retains at most 20,000 lines or 2,000,000 UTF-16 characters.
  Line numbers refer to the retained buffer, not absolute positions in the file.
- Missing or locked files show Waiting and are retried. Replaced files are detected
  using the Windows file identity. Truncation resets the displayed tail.
- A 64-byte cursor check also detects many in-place truncate-and-regrow operations.
  An edit confined to earlier bytes, leaving length and cursor bytes unchanged, may
  not be detected. Reopen the file to reload those edits.
- Content removed or rotated out before a poll cannot be recovered. Pausing is not
  an archival capture. Sustained writes faster than the polling reader can lag.
- Extremely long individual lines can take longer to lay out.
- One file is followed per window. Start another app instance to follow another file.
- Network reconnect, legacy encodings and Windows on ARM are not validated here.

SOURCE AND BUILD
The source folder contains the WPF application and a dependency-free headless check
runner. A .NET 10 SDK with Windows desktop support is needed to build on Windows.
From source:
  dotnet build TailForWindows/TailForWindows.csproj -c Release
  dotnet run --project TailForWindows.Checks -c Release
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File build.ps1

build.ps1 runs the checks then creates a self-contained Windows x64 executable under
source/artifacts/app. The first self-contained build may download Microsoft runtime
packs from NuGet. No third-party application libraries are used.

REFERENCE
The compact file toolbar, wide monospaced view and status area were informed by the
user-supplied Display Tool example:
https://display-tool.com/
https://display-tool.com/displaytool3-help.html
This is an independent implementation, not a redistributed copy of Display Tool.

VALIDATION
See validation.txt and headless-checks.txt for the exact delivered-build evidence.

# Building and identifying AnyHide 0.3.6

Use an x64 Windows build host with PowerShell 7.2 or newer, Visual Studio C++ build tools, the Windows SDK, Python 3 and the SDK pinned by `global.json`. Use a source-only checkout. The installer archives the project folders, including local files under those folders. Keep personal files out of the source tree.

```powershell
dotnet restore AnyHide.slnx --locked-mode
dotnet build AnyHide.slnx -c Release --no-restore
dotnet run -c Release --no-build --project Tests -- --large --capacity
./Installer/build.ps1
```

Check each exit code. The tests generate disposable files and a separate recovery journal under the current temporary folder. Use an internal NTFS test volume with at least 4 GiB free. The capacity test uses an in-memory pipe. Run installer integration tests only on a disposable Windows machine. For offline packaging, `-OfflineToolRoot` selects a prepared NuGet feed, the pinned WiX tool store and extracted WiX extensions. This path skips online NuGet advisory lookups.

## What identifies the build

- `Directory.Build.props` supplies the product version. The packaging script verifies the application and setup file versions. CI rejects a tag differing from the version. The `-UpgradeFixture` switch builds a test package with version 0.0.1 for installer integration tests only.
- A clean Git checkout embeds the full commit ID after the product version. A directory without Git or a modified working tree embeds `snapshot.` plus the source digest. A local commit ID does not imply publication to a remote.
- The source ZIP records the actual bytes read on Windows, including line endings. The manifest lists the relative names and SHA-256 digests of the source files and build outputs. The script rechecks the input set after packaging.
- To recompute `sourceSha256`, sort the source paths in ordinal order using forward slashes. For each file append its lowercase SHA-256 digest, two spaces, its path and one LF. Hash the concatenated UTF-8 bytes with SHA-256.
- Hash the setup EXE with `Get-FileHash -Algorithm SHA256` and compare it with the matching checksum. Compare the unpacked source ZIP with the manifest before rebuilding. Generated package IDs and timestamps can differ between builds. A co-located checksum cannot authenticate the publisher. Local builds are unsigned.

## Operation stages and evidence

| Operation | Before the final name appears | After the final name appears |
|---|---|---|
| Encrypt | Collect inputs, stream to an encrypted partial file, flush, authenticate and compare entries, check the destination, publish without replacement. | Keep the archive. If deletion was requested, verify it again and check the archive and each source immediately before each eligible deletion. |
| Restore | Check the destination, authenticate the header, hold the journal, restore to a private folder, flush and read back, check the tree and destination again, rename. | Keep the completed directory and the original archive. |
| Verify | Read and authenticate through the end of the stream without extracting any files. | No output is published. |

Cancellation and I/O failures before publication trigger cleanup. A failed cleanup may leave a temporary item for a later retry. Each completed archive in a multi-archive batch is independent. A cancellation after publication can leave the archive and some originals. No previously completed deletion can be undone.

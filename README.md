<p align="center">
  <img src="Installer/Artwork/Setup-Header.png" width="88" height="88" alt="AnyHide logo">
</p>

<h1 align="center">AnyHide</h1>

<p align="center"><strong>Offline file and folder encryption for Windows.</strong></p>

<p align="center">
  <a href="https://github.com/SADEGmv/AnyHide/releases/latest">Download for Windows x64</a> ·
  <a href="docs/THREAT-MODEL.md">Security and limitations</a> ·
  <a href="#build-and-test">Build from source</a>
</p>

AnyHide turns local files and folders into password-protected `.Anyxh` archives. Verify an archive before you rely on it, or restore its contents into a new folder. The app works offline and supports English and Persian.

| What you can do | What to expect |
| --- | --- |
| **Encrypt** | Add files or folders and protect them with a password. Folder archives retain relative paths and empty folders. |
| **Verify** | Check the integrity of an entire archive without extracting its contents. |
| **Restore** | Recover files into a new folder. AnyHide stops if the recovery folder already exists. |

Keep a separate backup of important files. A lost archive password cannot be reset. Review [the protection and limits](#protection-and-limits) before enabling optional deletion of originals.

## Install and use

Download the **`Setup-x64.exe`** asset from [Releases](https://github.com/SADEGmv/AnyHide/releases). The installer includes the desktop runtime and requires administrator approval. Release assets include SHA-256 checksums. The installer is unsigned, so Windows may show an unrecognized-publisher warning.

Use **Change** to choose an installation folder and select the desktop shortcut if you want one. Launch AnyHide from Start or the final setup screen. Once the file association is installed, opening a `.Anyxh` archive takes you to the password form in Restore.

1. Choose **Encrypt**, drop your files or folders, and enter a password of at least ten characters with uppercase and lowercase English letters, an ASCII digit and a symbol, then confirm it. Choose a destination outside the selected source folders. Existing output files are preserved.
2. Select **Create a separate archive for each selected file** for independent outputs when selecting multiple regular files. Folder archives retain relative paths and empty directories. Clear the output-name checkbox for a random suggested name.
3. Choose **Verify** to authenticate the entire package without extracting plaintext. Choose **Restore** to write into a fresh `<archive>-restored` folder under the destination. An existing recovery folder causes the operation to stop.
4. **Delete original files after full verification** applies only to the current operation, requires confirmation, and bypasses the Recycle Bin. AnyHide verifies the staged archive against the source names, lengths and file digests before publishing it. When removal is selected, the application verifies the published archive and keeps it open while it checks and removes each eligible source. The result lists deleted and retained files. Directories remain. In separate-output mode each successfully completed archive is independent.

If the process ends during recovery, reconnect the destination drive and use **Clean interrupted restores**. In the event of power loss, the partially recovered workspace may contain readable data. A crash during encryption may leave an encrypted `.part` file beside the requested destination.

Version 0.3.4 writes and reads format v2. Each source file can be up to 20 GB (decimal). The encrypted payload is padded into size ranges. Archives from the earlier test format require their original application.

## Project

* `Core` contains envelope encryption, authenticated streaming, archive parsing, recovery staging and Windows handle-based removal.
* `Desktop` contains the WPF interface and file picker integration.
* `Tests` contains an executable test harness and independent wire-format fixtures. `docs/FORMAT.md` specifies the archive format.
* `Installer` and `.github/workflows/release.yml` contain the installer build scripts and tagged release workflow. The package ID and timestamps can vary between builds.

## Build and test

On x64 Windows install the SDK in `global.json`, Python 3 and PowerShell. From the repository root:

```powershell
dotnet restore Tests/AnyHide.Tests.csproj --locked-mode
dotnet run -c Release --project Tests -- --large
dotnet run --project Desktop
./Installer/build.ps1
```

The EXE, MSI and per-file SHA-256 checksums are in `artifacts/0.3.4/`. The script restores the repository-pinned WiX tool and its UI and Burn extensions. The EXE is the normal installation entry point. The MSI is also available for managed deployment. Building requires internet access to restore dependencies the first time. Running the installed app and testing archives requires no network. The large test needs roughly 3.2 GiB free in the system temporary directory.

For installer integration testing on an isolated Windows machine, run `Installer/smoke.ps1` with the new setup executable and a previous MSI. On an interactive English Windows desktop, `Installer/ui-smoke.ps1 -Setup <setup.exe>` exercises the wizard, including its desktop option and Launch button. Both scripts perform a real installation and uninstall.

## Releases

A `vMAJOR.MINOR.PATCH` tag runs the Windows tests, builds the installer, checks installation, upgrade, startup and uninstall on a disposable Windows runner, then publishes the EXE, MSI, checksums and GitHub build attestation. For assets built by that workflow, verify the attestation with `gh attestation verify <installer> --repo SADEGmv/AnyHide`. See [the changelog](CHANGELOG.md) for user-facing changes.

## Protection and limits

See [the threat model](docs/THREAT-MODEL.md) for the assumptions about local access, deletion and recovery staging.

The archive protects contents, internal names, file lengths and paths with authenticated encryption. Its external name, approximate overall size and the AnyHide file signature remain visible. A weak password can be guessed offline. Lost passwords have no reset or backdoor.

AnyHide writes plaintext to disk when restoring. Temporary restore folders on Windows use a protected per-user ACL. Destination volumes must support that protection. Encryption and verification stream bytes in memory. OS paging, crash dumps, backups and access by processes with privileges on the running computer are outside the application's guarantees. Local settings store only the language. Crash-recovery records store the path of a random staging directory and hold a lock while a restore is active. Results including filenames are shown in the current window.

Regular file data, filenames and directories are preserved. Windows ACLs, timestamps, alternate streams, links and filesystem-specific attributes are outside v2. Reparse-point input is rejected. Windows source removal rejects extra streams, multiple hard links, open conflicting handles, changed content and changed identity. Some filesystems may not support these checks and removal will fail. Ordinary file deletion does not guarantee media sanitization. See the technical verification notes before using source removal on valuable data.

The AnyHide application source is MIT licensed. The adapted WiX installer theme retains its upstream license. Bundled dependency notices are in `licenses/`.

Report bugs through [GitHub Issues](https://github.com/SADEGmv/AnyHide/issues), or follow the [security policy](SECURITY.md) for a potential vulnerability.

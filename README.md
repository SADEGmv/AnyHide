<p align="center">
  <img src="Installer/Artwork/Setup-Header.png" width="88" height="88" alt="AnyHide logo">
</p>

<h1 align="center">AnyHide</h1>

<p align="center"><strong>Offline file and folder encryption for Windows.</strong></p>

<p align="center">
  <a href="https://github.com/SADEGmv/AnyHide/releases/latest">Download for Windows x64</a> ·
  <a href="docs/OPEN-ANYXH-FILE.md">Open an Anyxh file</a> ·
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

See the [usage guide](docs/USAGE.md) and the [English and Persian guide to opening an Anyxh file](docs/OPEN-ANYXH-FILE.md).

Download the **`Setup-x64.exe`** asset from [Releases](https://github.com/SADEGmv/AnyHide/releases). The installer includes the desktop runtime and requires administrator approval. Release assets include SHA-256 checksums. The installer is unsigned, so Windows may show an unrecognized-publisher warning.

Use **Change** to choose an installation folder and select the desktop shortcut if you want one. Launch AnyHide from Start or the final setup screen. Once the file association is installed, opening a `.Anyxh` archive takes you to the password form in Restore.

1. Choose **Encrypt**, drop your files or folders, then enter and confirm a passphrase of at least 15 characters. Several unrelated words in any language work well. AnyHide checks common passwords and predictable patterns locally. Choose a destination outside the selected folders. Existing output files are preserved.
   - Under **More options**, you can increase Argon2id memory from 64 MiB to 256 MiB. The higher setting takes more memory and time on every device that opens the archive. It requires a reader that supports suite 2. Use the default for compatibility with release 0.3.4.
2. Select **Create a separate archive for each selected file** for independent outputs when selecting multiple regular files. Folder archives retain relative paths and empty directories. Clear the output-name checkbox for a random suggested name.
3. Choose **Verify** to check the archive without extracting files. **Restore** creates a fresh `<archive>-restored` folder and stops if that folder already exists. Both modes require private folder permissions. You can read the archive from a regular USB drive.
   - **Standard restore** (default) accepts recognized internal disks without checking BitLocker. Interruptions can leave readable partial files on an unencrypted disk.
   - **Secure restore** requires completed BitLocker encryption, active protection and an unlocked destination, even on an internal disk.
   - Both modes require this protection for USB drives and drives that cannot be confirmed as internal. If Windows denies access to BitLocker status, AnyHide requests administrator permission for a separate process that reads only the selected volume's status. Recovery continues under the original user account. If the check fails or permission is declined, choose another destination or cancel.
4. **Delete original files after full verification** applies only to the current operation, requires confirmation, and bypasses the Recycle Bin. AnyHide verifies the staged archive against the source names, lengths and file digests before publishing it. When removal is selected, the application verifies the published archive and keeps it open while it checks and removes each eligible source. The result lists deleted and retained files. Directories remain. In separate-output mode each successfully completed archive is independent.

Restore reads the saved files back and compares their contents before the new folder appears. This adds a read pass. If you cancel before publication, AnyHide attempts to remove the unfinished output. After publication, cancelling source removal keeps the archive and stops further deletions. It cannot undo completed deletions.

An interruption may leave readable data in the private restore folder or an encrypted `.part` file beside the requested archive. On startup, AnyHide retries cleanup of recorded operations on available local volumes. Reconnect a missing drive and use **Clean interrupted operations**. If the record is damaged or the temporary file has been replaced, AnyHide leaves the item alone.

This build reads and writes format v2. Existing v2 archives open with their original password, including passwords shorter than the current creation minimum. Each source file can be up to 20 GB (decimal). The encrypted payload is padded into size ranges. Archives from the earlier test format require their original application.

## Project

* `Core` contains envelope encryption, authenticated streaming, archive parsing, recovery staging and Windows handle-based removal.
* `Desktop` contains the WPF interface and file picker integration.
* `Tests` contains an executable test harness and independent wire-format fixtures. `docs/FORMAT.md` specifies the archive format.
* `Installer` and `.github/workflows/release.yml` contain the installer build scripts and tagged release workflow. The package ID and timestamps can vary between builds.

## Build and test

On x64 Windows install the SDK in `global.json`, Python 3 and PowerShell 7.2 or newer. Building the installer also requires the Visual Studio C++ build tools and Windows SDK. Run these commands from the repository root.

```powershell
dotnet restore Tests/AnyHide.Tests.csproj --locked-mode
dotnet run -c Release --project Tests -- --large
dotnet run --project Desktop
./Installer/build.ps1
```

The first build writes the EXE, MSI, source ZIP, SHA-256 checksums and `build-manifest.json` to `artifacts/0.3.6/`. Repeat builds use a new directory. Use the EXE for normal installation. The MSI is available for managed deployment. The first dependency restore needs internet access. Running the installed app and testing archives work offline. The large test needs roughly 3.2 GiB free in the temporary directory. Add `--capacity` to test a 100 GB synthetic stream. See [build instructions](docs/BUILD.md) and [verification results](docs/VERIFICATION.md).

For installer integration testing on an isolated Windows machine, run `Installer/smoke.ps1` with the new setup executable and a previous MSI. On an interactive English Windows desktop, `Installer/ui-smoke.ps1 -Setup <setup.exe>` exercises the wizard, including its desktop option and Launch button. Both scripts perform a real installation and uninstall.

## Releases

A `vMAJOR.MINOR.PATCH` tag runs the Windows tests, builds the installer, checks installation, upgrade, startup and uninstall on a disposable Windows runner, then publishes the EXE, MSI, checksums and GitHub build attestation. For assets built by that workflow, verify the attestation with `gh attestation verify <installer> --repo SADEGmv/AnyHide`. See [the changelog](CHANGELOG.md) for user-facing changes.

## Protection and limits

See [the threat model](docs/THREAT-MODEL.md) for the assumptions about local access, deletion and recovery staging.

The archive protects contents, internal names, file lengths and paths with authenticated encryption. Its external name, approximate overall size and the AnyHide file signature remain visible. A weak password can be guessed offline. Lost passwords have no reset or backdoor.

AnyHide writes plaintext to disk when restoring. Temporary restore folders on Windows use a protected per-user ACL. Destination volumes must support that protection. Encryption and verification stream bytes in memory. OS paging, crash dumps, backups and access by processes with privileges on the running computer are outside the application's guarantees. Local settings store only the language. Temporary recovery records include a random staging path, a checksum and, for local encrypted partial files, a file identifier. An active operation holds the record open exclusively. Results including filenames are shown in the current window.

Archives preserve regular file contents, relative names and directories. Keep originals if you need Windows permissions, timestamps, alternate streams, links or filesystem-specific attributes. AnyHide rejects reparse-point inputs. Verified removal requires a single link, stable identity, contents, modification time and attributes. It retains files with explicit or protected access rules, additional streams, Windows encryption, read-only or system flags, and files whose checks cannot complete. Ordinary deletion offers no guarantee of media sanitization.

The AnyHide application source is MIT licensed. The adapted WiX installer theme retains its upstream license. The local password screening data includes hashed entries derived from [zxcvbn](https://github.com/dropbox/zxcvbn/tree/f0735425180b130d6c57efbc044a47c0c8f1fd65). To reproduce it, pass the pinned project's `data/passwords.txt` to `python Tests/build_password_blocklist.py`. Bundled dependency notices are in `licenses/`.

Report bugs through [GitHub Issues](https://github.com/SADEGmv/AnyHide/issues), or follow the [security policy](SECURITY.md) for a potential vulnerability.

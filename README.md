<p align="center">
  <img src="Installer/Artwork/Setup-Header.png" width="100" height="100" alt="AnyHide logo">
</p>

<h1 align="center">AnyHide — Offline File and Folder Encryption for Windows</h1>

<p align="center">Create password-protected <code>.Anyxh</code> archives, verify them, and restore your files locally.</p>

<p align="center">
  <strong><a href="https://github.com/SADEGmv/AnyHide/releases/latest">Download for Windows x64</a></strong> ·
  <a href="#how-to-open-an-anyxh-file">Open an Anyxh file</a> ·
  <a href="#documentation">Documentation</a>
</p>

AnyHide by **SADEGmv** is an open-source Windows desktop app for encrypting files and folders offline. Use it to protect a copy of your files before storing or sharing it. The app supports English and Persian.

| Encrypt | Verify | Restore |
| :---: | :---: | :---: |
| <img src="Desktop/Assets/AnyHide-Encrypt.png" width="64" alt=""> | <img src="Desktop/Assets/AnyHide-Verify.png" width="64" alt=""> | <img src="Desktop/Assets/AnyHide-Restore.png" width="64" alt=""> |
| Turn files and folders into a password-protected `.Anyxh` archive. | Check the entire archive with its password before relying on it, without extracting files. | Recover the contents into a new folder. Existing recovery folders are preserved. |

## How to open an Anyxh file

An **Anyxh file** (`.Anyxh`) is an encrypted AnyHide archive. To open one, you need **AnyHide for Windows x64** and the **archive password**. You can restore the files offline.

1. Download and run the [latest Windows installer](https://github.com/SADEGmv/AnyHide/releases/latest). Choose the EXE setup asset under **Assets**.
2. Double-click the `.Anyxh` file after installing, or open AnyHide, select **Restore**, and choose the archive.
3. Enter the password, choose a destination, and select **Restore**. Your files will be written into a new `<archive>-restored` folder.

> [!IMPORTANT]
> Ask the sender for the archive password if you don't have it. AnyHide cannot reset or recover a lost archive password.

[Open an Anyxh file · troubleshooting and فارسی](docs/OPEN-ANYXH-FILE.md)

## Install and get started

Download the EXE from [GitHub Releases](https://github.com/SADEGmv/AnyHide/releases/latest). It includes the desktop runtime and requires administrator approval. Release assets include SHA-256 checksums. The MSI is also available for managed deployment.

> [!NOTE]
> The current installer is unsigned, so Windows may show a SmartScreen or unrecognized-publisher warning. Download from the release page above and check the matching SHA-256 checksum before running it.

1. Open **Encrypt** and add files or folders.
2. Create and confirm a password, then choose a destination outside the selected source folders.
3. Run **Encrypt**. To check the result, select **Verify**, open the new archive, and enter the same password.

Keep a separate backup of important files. See the [usage guide](docs/USAGE.md) before enabling optional deletion of originals.

## What AnyHide supports

| | Details |
| --- | --- |
| Platform | Windows x64 desktop application, with English and Persian interfaces |
| File format | Password-protected `.Anyxh` archives. The current release uses format v2. |
| File size | Up to 20 GB (decimal) per input file when creating an archive |
| Folder contents | Regular files, relative paths and empty folders |
| Verification | Full authenticated verification without extracting files |
| Encryption | Argon2id for password-based key derivation and AES-256-GCM-based authenticated streaming. See the format spec for details. |

## Documentation

| Guide | What it covers |
| --- | --- |
| [Open an Anyxh file](docs/OPEN-ANYXH-FILE.md) | Restore a received file, troubleshoot opening problems, or read the Persian quick guide |
| [Usage guide](docs/USAGE.md) | Installation, encryption options, verification, restore and interrupted operations |
| [Threat model](docs/THREAT-MODEL.md) | What AnyHide protects and the limits of local encryption and deletion |
| [Anyxh format specification](docs/FORMAT.md) | Archive layout, cryptographic parameters and versioning |
| [Verification notes](docs/VERIFICATION.md) | Test results, test fixtures and historical release checks |
| [Changelog](CHANGELOG.md) | User-facing changes by version |

## Project

* `Core` contains envelope encryption, authenticated streaming, archive parsing, recovery staging and Windows handle-based removal.
* `Desktop` contains the WPF interface and file picker integration.
* `Tests` contains an executable test harness and independent wire-format fixtures. `docs/FORMAT.md` specifies the archive format.
* `Installer` and `.github/workflows/release.yml` contain the installer build scripts and tagged release workflow. The package ID and timestamps can vary between builds.

## Build and test

On x64 Windows install the SDK in `global.json`, Python 3 and PowerShell. For the installer build, install Visual Studio or Visual Studio Build Tools with the MSVC x64 C++ tools. From the repository root:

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

# Changelog

## 0.3.6

- Read restored files back before publishing a new folder. Recheck the archive location before each optional source deletion.
- Show verification, publication and removal separately. Cancellation stops further deletions and preserves completed output.
- Track interrupted local encryption and restore operations in a versioned recovery record. Defer cleanup when a drive is missing or the temporary file has changed identity.
- Limit simultaneous password derivations and report insufficient memory without lowering the selected profile.
- Build the Windows app and installer from one version setting. Include the exact input files and a SHA-256 manifest with each local build.

## 0.3.5

This local build introduced passphrase screening, additional cleanup of temporary buffers, optional higher-memory key derivation, a secure restore mode and checks for Windows metadata before optional deletion. Its installer supplied the version at build time.

## 0.3.4

First public GitHub release of AnyHide. This version provides a Windows x64 desktop app with English and Persian interfaces.

- Encrypt files and folders into password-protected `.Anyxh` format v2 archives.
- Verify archives without extracting plaintext and restore them into a new folder.
- Create separate archives for selected files or preserve folder structure in a single archive.
- Optionally remove eligible originals after verification and review which files were removed.
- Install offline using the bundled EXE, or use the standalone MSI for managed installation.

Archives from the earlier test format require their original application. See [the threat model](docs/THREAT-MODEL.md) for protection and recovery limits.

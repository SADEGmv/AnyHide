# Changelog

## 0.3.4

First public GitHub release of AnyHide. This version provides a Windows x64 desktop app with English and Persian interfaces.

- Encrypt files and folders into password-protected `.Anyxh` format v2 archives.
- Verify archives without extracting plaintext and restore them into a new folder.
- Create separate archives for selected files or preserve folder structure in a single archive.
- Optionally remove eligible originals after verification and review which files were removed.
- Install offline using the bundled EXE, or use the standalone MSI for managed installation.

Archives from the earlier test format require their original application. See [the threat model](docs/THREAT-MODEL.md) for protection and recovery limits.

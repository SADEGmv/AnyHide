# AnyHide usage guide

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

[Open a received .Anyxh file](OPEN-ANYXH-FILE.md) · [Threat model](THREAT-MODEL.md)

# AnyHide usage guide

## Install and use

Download the **EXE setup** asset from [Releases](https://github.com/SADEGmv/AnyHide/releases). The installer includes the desktop runtime and requires administrator approval. Release assets include SHA-256 checksums. The installer is unsigned, so Windows may show an unrecognized-publisher warning.

Use **Change** to choose an installation folder and select the desktop shortcut if you want one. Launch AnyHide from Start or the final setup screen. Once the file association is installed, opening a `.Anyxh` archive takes you to the password form in Restore.

1. Choose **Encrypt**, drop your files or folders, and enter a password of at least ten characters with uppercase and lowercase English letters, an ASCII digit and a symbol, then confirm it. Choose a destination outside the selected source folders. Existing output files are preserved.
2. Select **Create a separate archive for each selected file** for independent outputs when selecting multiple regular files. Folder archives retain relative paths and empty directories. Clear the output-name checkbox for a random suggested name.
3. Choose **Verify** to authenticate the entire package without extracting plaintext. Choose **Restore** to write into a fresh `<archive>-restored` folder under the destination. An existing recovery folder causes the operation to stop.
4. **Delete original files after full verification** applies only to the current operation, requires confirmation, and bypasses the Recycle Bin. AnyHide verifies the staged archive against the source names, lengths and file digests before publishing it. When removal is selected, the application verifies the published archive and keeps it open while it checks and removes each eligible source. The result lists deleted and retained files. Directories remain. In separate-output mode each successfully completed archive is independent.

If the process ends during recovery, reconnect the destination drive and use **Clean interrupted restores**. In the event of power loss, the partially recovered workspace may contain readable data. A crash during encryption may leave an encrypted `.part` file beside the requested destination.

Version 0.3.4 writes and reads format v2. Each source file can be up to 20 GB (decimal). The encrypted payload is padded into size ranges. Archives from the earlier test format require their original application.

[Open a received .Anyxh file](OPEN-ANYXH-FILE.md) · [Threat model](THREAT-MODEL.md)

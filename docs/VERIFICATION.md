# AnyHide verification

## 0.3.6 Windows x64 development checks, 2026-12-15

The local baseline had 180 passing checks. The expanded default run reached 214 passing checks. The stages overlap. The following results refer to the development binaries before final packaging. The build manifest and final logs accompany the local release separately.

| Test | Result |
|---|---|
| Process interruption | Stopped dedicated child processes during encryption, verification, before publication and during restore. Active operations retained their leases. Restart cleanup removed the recorded temporary data when available. |
| Recovery records | Damaged records, replaced partials, temporarily unavailable destinations and locked operations were retained. Matching records and earlier 0.3.5 records were handled on retry. |
| Cancellation and removal | Cancelled at six stages including checking the saved archive and before deletion. A failed final read kept the original. Cancellation between deletions retained the remaining file and both files restored from the archive. |
| Restore readback | Changed bytes, missing output, a changed destination, declined permission and cancellation prevented publication. Competing creates or restores to the same name produced one completed result. |
| Memory | A child process with a 192 MiB managed heap limit rejected the 256 MiB profile during creation, verification and restore without leaving output. Standard profile operations still worked. |
| Storage errors | Filled only a disposable 256 MiB NTFS virtual disk. Windows error 112 during encryption with deletion selected kept the original intact. Secure restore on a full disk left no final directory, staging folder or pending record. |
| BitLocker | On that disk, both policies rejected an unprotected volume without creating files. With real BitLocker protection active, encryption complete and the volume unlocked, secure restore succeeded after freeing space. SHA-256 matched. The test used the elevated core harness. |
| USB preflight | A real removable drive was queried without writing test data to it. An unprivileged query returned access denied. An elevated query reported an unencrypted drive. Both policies produced zero observed creation events. The physical USB preflight used an absent source to preclude output. |
| Compatibility | Archives made by 0.3.5 using each KDF profile restored byte-for-byte in 0.3.6. The earlier reader verified archives created with both profiles by 0.3.6. The wire format remains v2. |
| Interface | 27 WPF checks passed across English and Persian. Standard restore succeeded for an ordinary Windows account on an internal disk. |

This run did not physically unplug a drive or cut power. It did not exercise the installer on the host Windows installation or the interactive desktop elevation sequence end to end. These remain separate acceptance checks. No independent audit is implied.

## AH-01 through AH-07, local Windows x64 build, 2026-12-14

These results cover the working source and Release binaries. They do not certify an installer or a published release. Both local project copies built with zero warnings and zero errors. The test process and the desktop build used the same SHA-256 digest for `AnyHide.Core.dll`.

The Windows test run finished with **181 checks passed** and no skips. To repeat the core checks on an internal Windows test disk, run the following from the repository root with .NET 10.

```powershell
dotnet restore AnyHide.slnx --locked-mode
dotnet build AnyHide.slnx --no-restore -c Release
dotnet run --project Tests --no-build -c Release -- --large --capacity
```

| Item | Observed behavior |
|---|---|
| AH-01 and AH-02 | The stream tests retained references to test-owned plaintext and key buffers. They checked erasure after reads, writes, flushes, authentication failures and synchronous and asynchronous disposal, including injected I/O errors. |
| AH-03 | The desktop password path supports exact UTF-8 input and matching confirmations. Tests covered supplementary Unicode and compatibility with existing string callers. Erasure of all copies inside the runtime or Windows cannot be verified by these checks. |
| AH-04 | A real child process was stopped during staging on an internal disk. Cleanup skipped the active operation, removed the abandoned staging directory when retried and allowed a fresh restore. A temporarily unavailable destination kept its record. Rejected destination fixtures triggered zero file or directory creation events. |
| AH-05 | Creation rejected short, common and repetitive inputs. A multiword Persian passphrase worked. The reader retained support for existing v2 archives with shorter passwords. |
| AH-06 | Both 64 MiB and 256 MiB profiles passed. Tests covered independent fixtures, unsupported identifiers and profile changes. The 256 MiB option requires an updated reader. |
| AH-07 | In a mixed NTFS test with removal selected, one permitted file was deleted and five were retained. All six primary file streams restored byte-for-byte. The interface explains that NTFS metadata is outside the archive format. |

The large test compared the SHA-256 digest of an on-disk 1 GiB + 1 byte file before and after restoration. The separate 100,000,000,000-byte capacity test passed an authenticated synthetic stream through a bounded pipe. The input selection limit remains 20,000,000,000 bytes per file.

Separate local checks used the compiled desktop assemblies in memory. All 27 WPF checks passed across English and Persian, including both restore modes, the older-reader warning and the expanded layout at 780 × 940. Shorter windows can still scroll. An independent Python reader authenticated three segments in each of two archives created by the .NET writer. Both yielded the same Persian filename, 2,098,123 original bytes, end marker and expected zero padding.

### Storage and permissions

* With a standard Windows account, local restore produced the expected file. A separate preflight on a physical removable drive returned `AccessDenied` for the BitLocker query in both modes. The test deliberately used a missing synthetic input so no output could be written if the preflight ever failed to run. The file watcher saw zero AnyHide creation events. The destination tests in the core suite used a valid archive and simulated protection states.
* An earlier desktop integration run verified elevation for the status check, matched restored bytes on a real BitLocker-protected test volume and saw zero creations on an unencrypted USB drive. These observations preceded the final changes. A new UAC request to create a disposable test disk was cancelled before it ran, so the latest build has no fresh successful BitLocker hardware test.
* The suite injected `ERROR_DISK_FULL` at the stream and operation boundaries, with source removal selected during Windows creation. The original bytes remained, no final or partial archive was produced, and failed restore removed its staging and journal. No disk was physically filled.
* Two writers targeting the same archive were synchronized during creation. A second pair targeted the same restore folder. Each pair published just one complete result, with no overwrite, merged directories, leftover partial files or abandoned journal. The restored file at a multilingual path of 366 UTF-16 code units matched all 260,747 input bytes.
* No physical power cut or USB unplug was performed. Unencrypted internal storage in standard restore mode may retain readable staging data until cleanup succeeds. Secure restore requires an unlocked volume with fully active BitLocker protection.

## Historical checks for 0.3.0

On Windows x64 the core suite passed 72 checks including an on-disk 1 GiB + 1 byte SHA-256 round trip. A second run with the capacity check passed 73 checks. The latter framed and encrypted a synthetic 100,000,000,000-byte entry through the v2 envelope and streaming cipher, sent it through a bounded pipe, then authenticated the padded payload and checked its SHA-256 using the archive reader. The test did not create or restore a physical 100 GB file. Run the capacity test with the test executable's `--capacity` switch. A sparse-file selection check accepted exactly 20,000,000,000 bytes and rejected one extra byte directly and inside a folder.

The packaged desktop app started from a different working directory. UI automation selected a file, observed focus on the password box, checked that weak or mismatched passwords kept Encrypt disabled and that a valid matching pair enabled it. Opening a second instance with an archive selected Restore in the original window. The desktop executable contains its managed core.

The installation welcome page showed the default location, Change, the desktop checkbox and Install. Cancellation exited before installation. The extracted bundle's MSI matched the standalone MSI and all 14 installed payloads matched the publish folder. The compiled bundle includes the default Launch checkbox configuration, working directory, theme and nine animation images. The MSI contains the conditional Desktop shortcut and Start registration. A complete machine installation, upgrade, removal and the final Done/Launch interaction still require acceptance testing. The installer is unsigned.

## Historical checks for 0.2.0

The Release build targets Windows x64 and includes the .NET desktop runtime. The WPF application and test harness compile with .NET SDK 10.0.404. The shell registration initially opens an archive in Restore mode. The user must enter a password and explicitly choose an operation.

The cross-platform test run passed 31 checks, including a 1 GiB + 1 byte round trip, verification of the finalized archive before displaying success, recognized and invalid headers, cancellation, wrong passwords, truncated and modified archives, independent reader fixtures, safe extraction paths and cleanup.

The release contains separate program and file icons, both native multi-size ICO resources. The 17 supplied frames are stored as WPF resources. The graphical Burn bootstrapper embeds the MSI with all runtime files and can install offline.

The release EXE and MSI were built with native WiX Toolset 5.0.2 on Windows 10 x64. The MSI was extracted independently and the names and SHA-256 digests of all 254 files matched the self-contained publish tree. The MSI extracted from the Burn attached cabinet was byte-identical to the standalone MSI. Both installer PNGs and the theme matched the UI cabinet. The PE resources in both the application and the installer contain all ten source ICO images.

An archive written by release 0.1.0 restored under 0.2.0, and a 0.2.0 archive restored under 0.1.0. The source and both restored files had SHA-256 1e024d9cfbb4a861a31a286de2ef1c420dde7a8d994d6fcb1bce81b520d6e3a3.

The project includes Windows core, upgrade and interactive installer checks. This local build is unsigned. The tagged GitHub Actions workflow is supplied for the repository owner.

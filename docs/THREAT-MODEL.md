# AnyHide archive threat model

AnyHide protects files and internal names when another person obtains a copy of the archive. They can identify the format, see its outer name, size and timestamps, and try passwords offline. A strong passphrase matters. The application has no password reset service.

New passwords must have at least 15 Unicode code points after trimming outer whitespace for screening. The maximum is 1,024 UTF-16 code units. The offline screen checks common passwords, repetitions and predictable variants. It cannot establish how randomly a passphrase was chosen. The KDF uses the exact input, including whitespace. The creation policy leaves existing v2 passwords valid for reading.

The WPF application uses disposable password snapshots. It clears temporary UTF-16 and UTF-8 buffers and derived wrapping keys, including on failure. The streaming cipher erases consumed plaintext and clears its buffers and derived keys on errors and disposal. Callers of the public string overloads control the lifetime of those strings. The runtime, operating system and dependencies can make other copies. An abrupt process exit can prevent cleanup.

Creation streams data into a temporary encrypted file. AnyHide asks Windows to flush the file, authenticates the complete staged archive and compares each entry with the source names, lengths and digests before publishing the archive without overwriting an existing file. On a local Windows drive, the output uses the resolved volume identifier. Before each optional deletion, AnyHide rechecks the selected destination and saved archive identity. A successful read or flush cannot guarantee that hardware will retain data after a power loss. Keep independent backups.

One password derivation runs at a time in each process. The application checks the managed memory budget and reports insufficient memory. The runtime can still run out of memory. A failed operation never switches an existing archive to a lower-cost profile.

Optional source removal requires selection and confirmation. AnyHide authenticates the published archive and keeps it open while checking the source through its Windows handle. It checks identity, length, contents, link count, modification time, attributes, alternate streams and access rules. Files with additional streams, explicit or protected access rules, Windows encryption, system or read-only flags are retained. The archive stores regular file data and paths. Keep originals when inherited permissions, timestamps or other filesystem metadata matter. Removing several files involves individual deletions. Cancelling can leave some originals in place. Ordinary deletion cannot erase backups or guarantee storage-device sanitization.

Verification processes plaintext in memory. Standard restore allows unencrypted output only on disks that Windows reports as fixed, non-removable, non-hotplug storage on a recognized internal bus. This classification depends on the Windows storage driver. A USB disk reported as fixed with a USB bus does not qualify. Unknown device characteristics require BitLocker verification.

Secure restore always requires the Windows BitLocker provider to report completed encryption, active protection and an unlocked volume. Standard restore requires the same checks outside its internal-disk exception. A failed initial check blocks staging and journal creation. AnyHide uses the volume GUID through staging and publication and rechecks the applicable condition before publishing. Protection at rest depends on the volume remaining protected and locked when offline. An administrator can change protection during a restore.

Both modes write plaintext to an access-restricted staging directory on the destination volume. Before publication AnyHide checks the authenticated end of the stream, reads back the staged files, checks their sizes and SHA-256 digests, verifies the tree and rechecks the destination and folder permissions. An interruption can leave readable staging data, particularly on unencrypted internal disks. Restored files remain readable by the receiving account.

Automatic cleanup requires an exclusively opened recovery record, a matching random name and an available local volume GUID path. For a restore it checks the private current-user ACL. For an encrypted partial file it checks the file identifier through a Windows handle. The recovery record checksum detects accidental damage. It cannot establish authorship against another program running as the same user. Interrupted operations, missing volumes and transient locks can delay cleanup. Unmarked legacy records require manual cleanup. Network archive destinations lack local volume recovery tracking.

Someone controlling the logged-in account, an administrator or malware on the same machine can observe data during use. OS paging, crash dumps, backups and synchronization software can retain information. The application cannot guarantee forensic erasure.

Operation results are displayed in the current window. Temporary recovery records can reveal the destination parent directory. Windows and other software may retain their own file-selection history and metadata.

Double-clicking a registered archive selects it for Restore. Opening the form reads its header and waits for a password and an explicit operation. Windows retains control over the user's default application choice.

See [the wire format](FORMAT.md) and [verification results](VERIFICATION.md).

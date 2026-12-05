# AnyHide archive threat model

AnyHide protects files and internal names when another person obtains a copy of the archive. They can identify the format, see its outer name, size and timestamps, and try passwords offline. A strong passphrase matters. The application has no password reset service.

Creation streams data into a temporary encrypted file. AnyHide authenticates the complete staged archive and compares each entry with the source names, lengths and digests before publishing the archive without overwriting an existing file.

Optional source removal requires selection and confirmation. AnyHide authenticates the published archive and keeps it open while checking a source's identity, length, contents, link count and data streams through its open Windows handle. Changed or unsupported files can be retained. Removing several files involves individual deletions. Cancelling can leave some originals in place. Ordinary deletion cannot erase backups or guarantee storage-device sanitization.

Verification processes plaintext in memory. Restore writes plaintext to an access-restricted staging directory on the destination volume and publishes the new directory after authenticating the end of the stream. An interruption can leave staging data. The recovery journal enables cleanup when the destination becomes available again. Restored files remain readable by the receiving account.

Someone controlling the logged-in account, an administrator or malware on the same machine can observe data during use. OS paging, crash dumps, backups and synchronization software can retain information. The application cannot guarantee forensic erasure.

Operation results are displayed in the current window. AnyHide keeps a temporary recovery record for interrupted restore cleanup. Windows and other software may retain their own file-selection history and metadata.

Double-clicking a registered archive selects it for Restore. Opening the form reads its header and waits for a password and an explicit operation. Windows retains control over the user's default application choice.

See [the wire format](FORMAT.md) and [verification results](VERIFICATION.md).

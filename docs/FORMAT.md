# AnyHide Anyxh archive format v2

To restore the contents of a received archive, see [how to open an Anyxh file](OPEN-ANYXH-FILE.md).

The external extension is `.Anyxh`. The unencrypted, fixed-size 84-byte envelope selects one suite. The reader rejects unknown suites before allocating KDF memory.

| Offset | Bytes | Contents |
|---|---:|---|
| 0 | 6 | Hex 41 6E 79 58 48 02 (magic, version) |
| 6 | 1 | Suite identifier, 01 or 02 |
| 7 | 1 | Reserved, must be 00 |
| 8 | 16 | Random Argon2id salt |
| 24 | 12 | Random AES-GCM wrapping nonce |
| 36 | 32 | Encrypted file key |
| 68 | 16 | Wrapping authentication tag |

Encode the exact password as strict UTF-8 without normalization or a BOM. Argon2id v1.3 derives 32 bytes with three iterations and four lanes. Suite 01 uses 65,536 KiB and remains the default. Suite 02 uses 262,144 KiB. Readers accept only these fixed parameters, reject unknown suites and reserved bits before Argon2id allocation, and use the selected suite without fallback. Earlier suite-01-only readers require an update to open suite 02.

AES-256-GCM wraps an independent random 32-byte file key with the first 36 envelope bytes as associated data, including the suite identifier. Writers obtain fresh salt, nonce and file key from the OS-backed cryptographic RNG for every archive.

The following ciphertext uses the Tink AES256-GCM-HKDF-1MB streaming construction with the file key as input key material and the entire 84-byte envelope as associated data. The implementation uses the streaming code adapted from TinkStreamingAead 1.0.1 in Core/ThirdParty, with .NET HKDF and explicitly cleared per-stream plaintext buffers. Each segment's position and final flag participate in authentication. A full authenticated pass including end-of-stream is required before a restore can be published or source removal can begin.

The authenticated plaintext is a sequence of typed entries in parent-before-child order. All integer fields below are little-endian.

| Type byte | Remaining fields |
|---|---|
| 01 (directory) | Int32 UTF-8 byte length, then relative path bytes |
| 02 (file) | Same path encoding, Int64 nonnegative file length, exactly that many file bytes |
| 00 (end) | Zero padding up to the canonical length, then authenticated EOF |

Paths use forward slashes and strict UTF-8. Directory entries are explicit. Each entry must have a unique case-insensitive name. Parent segments must already be declared directories. Reject traversal, rooted names, empty components, Windows device names, reserved characters, trailing dots/spaces and names longer than 255 UTF-16 code units per component. Limits are 65,536 entries, 8,192 path bytes per entry, 16 MiB cumulative path data, plus the streaming construction's limits. V2 stores regular file contents without compression.

The length to round includes all entry headers, path bytes, contents and the end marker. Round up to a multiple of 4 KiB through 1 MiB, 64 KiB through 16 MiB, 1 MiB through 256 MiB, 4 MiB through 4 GiB, 16 MiB through 32 GiB and 64 MiB above 32 GiB. Already aligned payloads need zero extra bytes. The deterministic envelope and streaming overhead depends only on the padded length. The reader checks the exact count, zero contents and authenticated EOF. The range and external filename remain observable. The format supports files through 100,000,000,000 bytes inclusive and payloads up to 2 PiB. The creation policy admits up to 20,000,000,000 bytes per input file.

The verification pass before optional removal compares SHA-256 digests of the decrypted file data to digests computed while reading sources during this operation. These temporary digests are not published in the envelope. Full verify without source files uses authenticated decryption and the same structural checks.

The reader fixtures `Tests/Vectors/valid.Anyxh` and `Tests/Vectors/valid-high.Anyxh` cover suites 01 and 02 with the public test password `fixture`. Running `Tests/vectors.py` with Python cryptography generates them independently of the C# implementation, together with authenticated malformed-path and trailing-data examples.

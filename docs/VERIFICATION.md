# AnyHide 0.3.0 verification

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

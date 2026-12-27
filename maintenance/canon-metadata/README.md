# Canon camera information maintenance (FrameVault 1.0.0)

This update retains the portable layout and application/file/assembly version 1.0.0. The original application source was removed from the portable repository in `1d17f7e`; the rebuild script restores the last source from `ea603ae` in a new temporary directory and applies only the reader replacements and focused UI patch in this directory.

## Changes

- Prefer exact EXIF Make/Model, body serial, lens model/specification and manufacturer firmware tags over substring matches. Lens serial numbers cannot become body serial numbers.
- Use the bundled, unmodified ExifTool 13.71 command-line reader for manufacturer metadata and contextual lens identification. No network connection or photo upload is performed at runtime. Tags are read-only; the helper receives filenames over UTF-8 stdin so Korean paths work.
- Display direct lens metadata separately from the composite lens identity. A manufacturer inferred from that identity is labelled as an estimate. Ambiguous multi-brand identities are not promoted to a manufacturer.
- Accept explicit supported shutter counters, retain Nikon MakerNote `0x00a7`, and never substitute image counts/file indices/file numbers. Explain missing counters and missing manufacturing dates rather than returning unexplained `N/A` values. Photo counters are not guaranteed to count mechanical shutter actuations exclusively.
- Preserve basic EXIF when the helper is missing, fails or exceeds 20 seconds. WPD-like streams are staged with a 512MiB limit, cancellation and cleanup.

## Rebuild / test

From the repository root, with Git history, .NET 10 and Visual Studio 2026 Community installed:

```powershell
dotnet run --project maintenance/canon-metadata/tests/MetadataTests.csproj
./maintenance/canon-metadata/Build-Update.ps1
```

To include the real-card regression checks, append paths to an original EOS 200D JPG and CR2 to the test command after `--`. Test assertions do not print camera serial numbers. No user photos or metadata dumps are committed.

## Verification performed

- 34 assertions passed, including actual EOS 200D JPG/CR2, Canon firmware/body serial, composite Sigma lens identification, Nikon counter regression, misleading counter fields, all-zero serial, damaged metadata, UTF-8 paths, stream staging/cancellation/cleanup and missing-helper fallback.
- Release self-contained WinUI build completed; XBF and PRI artifacts verified, file/assembly version remains 1.0.0.0.
- The actual rebuilt production DLL was separately loaded and tested against both original SD-card files; model, body serial presence, firmware, contextual lens identity and unavailable counter results passed. Original sample SHA-256 values remained unchanged.
- New application launched and detected `EOS_DIGITAL`. Windows UI automation was stopped by the user's Escape key before the updated information dialog could be inspected; full visual verification of that dialog is not claimed.
- Original card samples were only read/copied locally; original hashes are checked separately and personal serial numbers/images are excluded from this repository.

## Bundled dependency provenance

- ExifTool 13.71 x64, linked by the publisher: https://exiftool.org/
- Archive: https://sourceforge.net/projects/exiftool/files/exiftool-13.71_64.zip/download
- Publisher checksums: https://exiftool.org/checksums-13.71.txt
- Verified SHA-256: `5f3fbd6803f8e5850aa7c998e3d482b7c3cd6bd2729d642cfa3d7fd85953bd09`
- Upstream source: https://github.com/exiftool/exiftool
- The supplied LICENSE, runtime licenses and readme files are retained under `app/tools/exiftool`. The launcher filename is changed from `exiftool(-k).exe` to `exiftool.exe` so it does not pause after command execution.

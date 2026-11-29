# Releasing Afterline

1. Set the same stable version in both projects. Add a section for that version to `CHANGELOG.md` first (headings New, Improved, Fixed; short plain sentences). The same text appears in the What's new window after an update and in the GitHub release notes (`build/ChangelogSection.ps1 -Version <version>` prints it). The self-test fails when the section for the built version is missing. Create `RELEASE_NOTES.md` from that text and the footer lines.
2. Build and run checks on Windows with the .NET 8 SDK. All test folders must be new and disposable.
3. Verify the exact ZIP that will be uploaded, including checksums and absence of personal data, logs, PDBs and test projects. Test any rebuilt ZIP again.
4. Have the owner approve the tested build, public text, release scope and exact message for every commit. Do not change repository visibility without approval.
5. Create the stable tag at the approved source commit. Upload exactly `Afterline-<version>-Windows-x64.zip` and `SHA256SUMS.txt`.
6. Review the draft and publish only after approval. Never overwrite an existing published version silently.

## Local checks

From the repository root in PowerShell:

```powershell
./build/Publish.ps1 -Destination ./artifacts/publish
./build/Check.ps1 -PackageFolder ./artifacts/publish/Afterline-2.0.0-Windows-x64 -EvidenceFolder ./artifacts/checks
./build/Package.ps1 -PackageFolder ./artifacts/publish/Afterline-2.0.0-Windows-x64 -EvidenceFolder ./artifacts/checks -Destination ./artifacts/assets
```

Use the matching version folder when preparing a later release. These scripts refuse existing destination folders; preserve failed-run evidence and choose a new destination for retries.

## GitHub Actions

**Build and check** runs manually or for relevant pull requests targeting main. It never publishes a release and does not run on every push. Artifacts expire after seven days.

**Prepare release** runs manually from main, rebuilds and checks both apps, then creates a draft release from that exact workflow commit. It does not publish automatically. The draft ZIP is a newly built artifact and may have a different checksum from local packages. Validate that ZIP before publishing; update the release's displayed hash to match SHA256SUMS.txt. The initial 2.0.0 publication can instead use the separately tested local ZIP.

Public workflow builds include a provenance attestation; private repositories on plans without attestation support skip that step. No provenance claim is made for an existing locally built ZIP just because the workflow exists. To verify an attested workflow ZIP:

```powershell
gh attestation verify Afterline-2.0.0-Windows-x64.zip --repo infamiera/afterline
```

The token defaults to read-only. Only the draft-release job receives release/attestation permissions. Actions are pinned to reviewed commit hashes. No Dependabot schedule, automatic updater checks or Canary workflow is added.

## Distribution notes

The application is not code-signed. Preserve user profiles and backups when testing upgrades. Live GitHub download/swap/rollback testing remains a separate test: publishing the same version as an installed app does not exercise an upgrade. Do not add a pre-release channel or change the repository's visibility without the owner's decision.

Review license and third-party attribution before making source public. Release immutability is a separate repository-setting decision and is not enabled by these files.

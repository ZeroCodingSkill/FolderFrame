# Update FolderFrame

1. [Download FolderFrame 0.5.21 for Windows 11 x64](https://github.com/ZeroCodingSkill/FolderFrame/releases/download/v0.5.21/FolderFrame-0.5.21-preview-x64.zip). Leave your current copy in place.
2. Extract the ZIP to a **new folder** on your PC. Choose a location where you can keep it.
3. Open the new `FolderFrame-Setup.exe` and select **Review update → Update**.
4. Once the update finishes, you can delete the previous copy. Keep the new EXE in place.

Your cover choices, hidden previews, app language, and on/off setting carry over. Uninstalling first erases those choices.

If an update is interrupted, reopen the same new app at its original path and review the resume option. Leave any registration that belongs to another application alone. A stopped installation stays off after an update.

## How the update works

Builds up to 0.5.8 changed the DLL path under the same five class identifiers. The Windows shell that had already loaded 0.5.4 could continue using that code. The old version correctly disabled its actions after the owner changed, leaving the menu empty.

[Release.ps1](../setup/Release.ps1) now generates a distinct identifier for the thumbnail provider and each command per release. The last 48 bits encode the major, minor and patch numbers. The same generator provides C++ GUID constants, the managed setup table and identifiers for compatible prior versions. User preferences remain in a separate, stable location.

[Upgrade.cs](../setup/Upgrade.cs) verifies the old version, stages the new files and classes, updates the existing verb slots, then switches the directory binding. The product record, previous version and expected component hashes constrain the change. The old classes remain available for rollback until the switch is verified. Cleanup checks ownership before retiring them. See [Microsoft's shell registration guidance](https://learn.microsoft.com/en-us/windows/win32/shell/reg-shell-exts).

See [Releases.json](../Releases.json) for supported upgrades.

An enabled upgrade offers automatic repair according to the verified previous configuration, or initially selects it for versions predating the feature. A missing, changed or unverifiable startup entry on a version with this feature leaves the box clear. The user can review the choice. Upgrades from 0.5.4 and later leave the account-wide thumbnail cache in place. Version 0.5.17 checks the native CPU architecture before registering its x64 component. Switching off or removing an existing registration remains available.

## Preparing the next version

Use the verified four-component build and the published checksum list. Review the proposal before adding `-Apply`. Do not overwrite an installed version in place.

```powershell
./PrepareNextRelease.ps1 -NextVersion 0.5.22 -PublishedBuild ./out -PublishedChecksums ./FolderFrame-0.5.21-SHA256.txt
```

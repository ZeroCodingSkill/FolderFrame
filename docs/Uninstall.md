# Disable or remove FolderFrame

Close the settings window freely. Keep the active settings EXE where it was installed. Deleting or moving it while enabled may initiate removal and erase choices. Deleting the ZIP is safe.

- **Turn off** detaches the provider and menu items, stops automatic repair and removes its startup registration. The app retains choices and stays in Installed apps.
- **Uninstall…** in FolderFrame removes the extension, commands, startup entry and saved preferences. Leave **Restore previews in closed folders** selected and choose **Uninstall and refresh**. This option is available even after you turn the extension off. Clear the box to keep the thumbnail cache. Earlier covers may then remain visible after a restart.
- **Windows Settings → Apps → Installed apps → FolderFrame → Uninstall** explains the same cleanup. Confirming includes it. To keep the cache, choose **No** and use the in-app option.
- **Restore previews if this app is missing** is a separate choice during activation or an active update. If a missing EXE triggers automatic removal, the helper reads the saved choice before erasing settings. An absent or invalid choice never authorizes cleanup. Detection requires the helper or a request to the active extension. Use Installed apps when FolderFrame is off.

## What changes on this PC

Restoring closed folders asks Windows to clear **all saved file and folder thumbnails for this account**, including previews created by other apps. Browsing may be slower while Windows generates new thumbnails. This leaves your original files, custom icons and downloads intact. A view that already has the old picture in memory may need to be reopened.

After successful removal, the [shared removal code](../setup/Lifecycle.cs) checks that no provider or command remains before the [cleanup routine](../setup/ThumbnailReset.cs) calls the Windows Thumbnail Cache handler. It uses the [full-category request](https://learn.microsoft.com/en-us/windows/win32/api/emptyvc/nf-emptyvc-iemptyvolumecache-purge) once. It does not scan your folders, collect their paths, delete cache databases manually or restart Explorer. Canceling removal or leaving an incomplete installation skips the request.

If Windows declines cleanup, removal still succeeds. Interactive removal explains how to finish in English. Open **Settings → System → Storage → Temporary files**, clear every other category, then select **Thumbnails** only. Check that Downloads is clear before choosing **Remove files**.

The installer changes only registrations owned by this account's installation. A loaded DLL can remain mapped until its host unloads it. Locked or modified components may require later cleanup. A previously cached preview may briefly remain visible. A hidden preview does not restrict access to files.

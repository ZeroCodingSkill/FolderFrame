# Automatic folder preview repair

Windows can keep several sizes of the same folder preview. A correct large cover can coexist with an old Windows front flap or a black square around a smaller copy.

**Fix previews automatically** starts an optional helper immediately and at sign-in. It listens for Explorer navigation and view changes. It also watches for the removal of the active settings EXE. Turn off FolderFrame to stop it and remove its startup entry. The separate **Refresh thumbnails now** setting can clear cached previews for files and folders across the account. The automatic checks do not request that cleanup. **Compatibility → Check now** reports the configured state and session readiness separately. **Start now** can restart an already configured helper without adding a startup item.

If the settings EXE goes missing, [automatic removal](Uninstall.md) follows the separate choice made at activation. The normal repair loop never clears the shared thumbnail cache.

## Work during browsing

In 0.5.16 a scroll in one Explorer window can restrict the next pass to that window. For a single known tab the helper can use the existing subscription to reacquire the live view. Ambiguous tabs use regular enumeration. A navigation or a burst across windows can expand the check again. The helper requests visible list items, checks their indices and falls back to a bounded shell enumeration if Windows withholds them.

Each batch can reuse a thumbnail-cache interface, a graphics context and a single row buffer. The helper yields after up to 32 rows, with an elapsed-time check between items. The separate file watcher in the provider uses one nonblocking wait when all directory events are quiet.

The 0.5.17 helper uses the hidden window it already owns to notice [display changes](https://learn.microsoft.com/en-us/windows/win32/gdi/wm-displaychange) and [system notifications](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-settingchange). It schedules a pass when the display or work area changes, or when thumbnail or desktop icon display resumes. It leaves unrelated preferences alone. Repair depends on the notifications Windows sends. No timer or polling loop was added.

Hidden desktop icons are skipped. The helper checks desktop entries through [GetVisibleItem](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifolderview2-getvisibleitem) up to the reported item count or 4,096, with at most 32 per batch. If the count is unavailable, the existing limit of 128 applies. An ordinary folder with missing accessibility data also retains the bounded fallback. When icons-only mode is active, file-change notifications still invalidate entries but skip automatic re-extraction. Explicit commands and requested removal remain separate.

## How an old front flap is recognized

[SavedPreview.h](../src/SavedPreview.h) reads four points from the installed Windows front and rear folder layers once per process. These points lie on the sides of the folder outside the artwork area. The comparison uses small color tolerances for resizing. The sample columns stay outside the maximum cover width even when rounding changes at small icon sizes. Below 32 px the flap comparison is skipped to avoid sampling cover content. If the system art cannot be distinguished, the check leaves it alone. No personal image or icon resource is copied to disk.

[Refresh.h](../src/Refresh.h) checks the largest stored square and, for a large entry, the intermediate sizes starting at 256 px. An opaque black margin has its own repair path. A matching transparent front flap requires a readable cover, an eligible local folder and no explicit hide or custom icon. The provider rechecks choices when rendering. A bounded set of up to 128 recent folder identities limits repeat checks for 30 seconds while the directory timestamp and pin state are unchanged.

[ShellObserver.h](../src/ShellObserver.h) and [Visible.h](../src/Visible.h) check visible items in preview views. Windows can omit an event or withhold visible row information. When the helper is active, a folder command query can also schedule a background check of that single eligible folder. This covers selections in details or list views. No command needs to be chosen. The query does not change the pin or hidden state.

[DirectoryWatch.h](../src/DirectoryWatch.h) uses its existing bounded queue for these checks and for delayed checks after a large render. The view and queued checks respect the icons-only setting and the DisableThumbnails user policy. The large-render check can operate without the sign-in helper.

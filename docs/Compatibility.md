# Compatibility

## Display and Windows requirements

The release targets **Windows 11 on x64**. The EXE needs a permanent, writable installation location for the per-user components in local application data. Keep the settings EXE on an ordinary fixed local drive. Use a standard account without elevation. A Windows on ARM device needs a compatible native Explorer extension. This ZIP contains no ARM64 or x86 build.

The provider receives a [maximum icon size in pixels](https://learn.microsoft.com/en-us/windows/win32/api/thumbcache/nf-thumbcache-ithumbnailprovider-getthumbnail). It fits the source picture inside the folder, regardless of the desktop aspect ratio. Folder selection and drawing do not branch on monitor count, resolution, Windows language, installed wallpaper or desktop scale. The settings illustration uses verified system images if available and has its own fallback. Automatic repair checks the local Windows folder artwork and can skip a front-flap correction if the system art differs.

The settings app uses [per-monitor DPI awareness](https://learn.microsoft.com/en-us/windows/win32/hidpi/setting-the-default-dpi-awareness-for-a-process) and the current [work area](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-monitorinfo). It accepts negative monitor origins, adjusts spacing when narrow and scrolls vertically when short. The work area can be smaller than the panel.

### Conditions that can change the result

- **File Explorer view.** Use an icon view that displays thumbnails. Small icons, List and Details do not run automatic view repair. A user setting or [thumbnail policy](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-thumbnails) can hide images. FolderFrame preserves those choices.
- **Managed PCs.** If Windows [requires approved shell extensions](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-windowsexplorer#enforceshellextensionsecurity), settings checks the five identifiers for this version against user and system approvals. A missing entry can affect previews or commands. The app explains the issue in English and leaves the one-time activation rebuild unchecked. It never edits an approval list. Local application control can impose additional restrictions.
- **Location and content.** The extension handles ordinary eligible local folders. It skips root, hidden, system and network folders, reparse points, offline placeholders, custom folder icons and paths beyond its limits. A video or document requires a usable Windows thumbnail handler. Some formats require optional Windows codecs.
- **Menus and helper.** Use **Show more options** with one supported file or folder. Disabling the helper at sign-in can delay automatic repairs. It does not disable the registered thumbnail provider.

## Run the local check

Open the copy of FolderFrame-Setup.exe that manages the installed version. Expand **Compatibility** and select **Check now**. The same controls are **호환성 → 지금 확인** in Korean and **互換性 → 今すぐ確認** in Japanese. A check is optional. Normal cover selection requires no action in settings.

- **Display** gives the work monitor's pixel dimensions, work area, scaling and monitor count. A warning appears if Windows reports that the settings window is unaware of per-monitor DPI. The report is per monitor. Moving settings to another monitor and running the check again should reflect that monitor.
- **Windows** identifies the icons-only option or a user policy that hides thumbnails. The app leaves Windows settings alone. Use a preview-capable view such as Large icons. A view can hide thumbnails even with a clean report.
- **Automatic repair** checks both the startup registration and the session's readiness signal. If an already configured helper is stopped, **Start now** can start the verified installed file in the current session. It does not override the Windows Startup apps setting.
- **Explorer** asks the running desktop for commands on the included Lake PNG and Video AVI. One **Use as folder cover** entry per file is expected. Use **Show more options** in Explorer. The check does not invoke a command or verify how the menu looks on screen.
- **Preview** [requests a Lake thumbnail](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ishellitemimagefactory-getimage) at 256 px. The check uses the returned square image size from 32 to 1,024 px. It checks the perimeter and three proportional points below the normal flap in this known picture. A hidden sample, an old preview or altered Windows art can change the result.

The report is generated locally and can be selected and copied. The app sends no report. It includes no file paths, names from personal folders or images. Windows may cache a requested sample. To preserve privacy, the checks only consider the matching original samples on a fixed local drive. They skip linked folders, offline samples, unsupported paths and sample directories with extra entries. The controls remain usable if sample checks are skipped. The check runs on a background thread. If a shell extension responds slowly, settings shows a delay message after eight seconds. A second check cannot overlap the first.

## Design limits

| Component | Decision |
| --- | --- |
| Explorer provider | Operates on requested pixel sizes. It has no screen coordinates, target resolution, DPI table or dependency on app language. The output bitmap is limited to 1024 × 1024 × 4 bytes. Processing a source image requires additional memory. The caller can request scaling separately. See [IThumbnailProvider](https://learn.microsoft.com/en-us/windows/win32/api/thumbcache/nf-thumbcache-ithumbnailprovider-getthumbnail) and [IShellItemImageFactory](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nf-shobjidl_core-ishellitemimagefactory-getimage). |
| Cached copies | Checks start at 256 px and advance according to returned cache dimensions. This value is independent of monitor resolution. The observed Windows sizes and conversion behavior are local observations. See [repair strategy](Automatic.md) and [IThumbnailCache](https://learn.microsoft.com/en-us/windows/win32/api/thumbcache/nf-thumbcache-ithumbnailcache-getthumbnail). |
| App window | [The manifest](../setup/Setup.manifest) selects [Per Monitor V2 awareness](https://learn.microsoft.com/en-us/windows/win32/hidpi/setting-the-default-dpi-awareness-for-a-process). [DisplayArea.cs](../setup/DisplayArea.cs) reads the current monitor, work area, window frame and [window DPI](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdpiforwindow). The narrower layout retains the comparison. A scrollable area handles short work areas. Only the app's own settings window is repositioned when necessary. |
| System settings | [Compatibility.cs](../setup/Compatibility.cs) reads [the shell flags](https://learn.microsoft.com/en-us/windows/win32/api/shlobj_core/ns-shlobj_core-shellflagstate), the Explorer IconsOnly preference and the [DisableThumbnails user policy](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-thumbnails). An icons-only warning clears the default choice for a one-time rebuild. Automatic repair skips preview views and queued checks while the restriction applies. |
| CPU and codecs | This download contains an x64 extension. Setup checks the native architecture before enabling or upgrading. No ARM64 or x86 package is included. Windows file handlers and codecs determine which [formats](Formats.md) have usable previews. |
| Language | [App language](Settings.md) offers English, Korean, and Japanese. Safety notices, diagnostic explanations, errors, and reports stay in English. [Messages.cs](../setup/Messages.cs) maps system exceptions to English actions and hexadecimal error codes. Dialogs request English through [MessageBoxExW](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-messageboxexw). Windows owns its own UI, such as security prompts. |

## Sharing a result

The local report can include your Windows build, display size and scaling. Share only the details needed to describe a problem.

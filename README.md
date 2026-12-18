<h1 align="center">FolderFrame</h1>

<p align="center">See the whole picture without opening the folder.</p>

<p align="center">
  <a href="https://github.com/ZeroCodingSkill/FolderFrame/releases/download/v0.5.21/FolderFrame-0.5.21-preview-x64.zip"><strong>Download for Windows 11 x64 (ZIP)</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/ZeroCodingSkill/FolderFrame/releases/tag/v0.5.21">Release notes (v0.5.21 Preview)</a>
</p>

<p align="center">
  <img src="docs/windows/coast-windows.png" width="24%" align="middle" alt="Windows 11 hides the water behind the yellow folder flap">
  &emsp;⟶&emsp;
  <img src="docs/windows/automatic.png" width="24%" align="middle" alt="FolderFrame shows the whole scene, including the reflection on the water">
  <br>
  <em>The same folder in File Explorer, before and after turning on FolderFrame.</em>
</p>

FolderFrame removes the yellow flap from folder previews in Windows 11 File Explorer. By default, it picks a photo, video thumbnail, or document preview from each local folder. You can choose a different cover or hide the preview for just one folder.

## Get started

https://github.com/user-attachments/assets/b6700be7-c813-41e1-81b0-77d34fefad5b

Already using FolderFrame? [Update without losing your covers](docs/Updates.md).

1. Extract the ZIP to a folder you plan to keep on your PC.
2. Open `FolderFrame-Setup.exe` and turn on **Use FolderFrame**. Review the options and confirm.
3. If File Explorer already shows thumbnails, keep your current view. Otherwise, open **View** and choose **Medium icons**, **Large icons**, or **Extra large icons**.

> [!IMPORTANT]
> You can close the settings window. Keep `FolderFrame-Setup.exe` where it is. Moving or deleting it while FolderFrame is on can uninstall the app and erase your cover choices.

<details>
<summary>What changes when I turn on FolderFrame?</summary>

This unsigned preview adds an extension to File Explorer for your Windows account. If the extension fails, File Explorer may stop responding.

- **Fix previews automatically** runs a helper at sign-in. It refreshes old previews as you browse.
- **Refresh thumbnails now** clears all saved file and folder thumbnails for your account. Windows rebuilds them as you browse. Your original files stay intact.
- **Restore previews if this app is missing** clears those thumbnails if FolderFrame uninstalls itself because the EXE is missing.

[Settings](docs/Settings.md) · [Automatic repair](docs/Automatic.md)

</details>

## Choose a folder cover

To set or replace a cover, right-click a photo or video **inside the folder** and select **Show more options → Use as folder cover**. Go up one level to see the result.

Right-click **the folder itself** and select **Show more options**. You’ll see **Hide folder preview** when the preview is on, or **Show folder preview** when it’s off. Hiding the preview keeps your cover choice and leaves file thumbnails unchanged.

If you’ve picked a cover yourself, you’ll also see **Choose automatically**. Select it to let FolderFrame choose again. If the preview is hidden, it stays hidden.

[Try it with the sample files in the ZIP](docs/FolderControls.md#try-the-sample-folder)

## Common questions

<details>
<summary>Can I use a high-resolution JPEG?</summary>

Yes. For JPEGs over 64 megapixels, FolderFrame uses the small preview saved inside the file. If it can’t read one, automatic selection skips the file. If you chose the file yourself, your previous cover stays in place.

[Image size limits](docs/Formats.md#large-jpegs)

</details>

<details>
<summary>How does FolderFrame choose a cover?</summary>

FolderFrame looks for pictures with names like `cover.jpg` first. It then tries other photos, starting with the most recently modified. If none work, it looks for a video or document thumbnail. It skips subfolders.

[Selection rules](docs/FolderControls.md) · [Supported formats](docs/Formats.md)

</details>

<details>
<summary>Why do some folders still look the same?</summary>

Check that Windows thumbnails are enabled. Folders with custom icons or no usable preview keep their usual appearance. FolderFrame skips network folders and online-only files.

Open FolderFrame and select **Compatibility → Check now** to [check your Windows settings](docs/Compatibility.md).

</details>

<details>
<summary>How do I switch back to Windows previews?</summary>

Turn off **Use FolderFrame** to restore Windows previews and keep your cover choices. To remove the app and its settings, select **Uninstall…** in FolderFrame. Leave **Restore previews in closed folders** selected to clear all saved file and folder thumbnails for your account.

[Removal options](docs/Uninstall.md)

</details>

---

[Update FolderFrame](docs/Updates.md) · [Report an issue](https://github.com/ZeroCodingSkill/FolderFrame/issues) · [Build from source](docs/PathTests.md) · [MIT license](LICENSE)

# Folder covers in File Explorer

## Choose a cover

Right-click one supported photo or video **inside** a folder and choose **Show more options → Use as folder cover**. Go up one level to see the cover on the folder. For a video, FolderFrame uses the thumbnail Windows provides.

To replace the cover, repeat these steps with another file. If the new file can’t produce a preview, FolderFrame keeps your previous choice. If the chosen file goes missing, FolderFrame falls back to automatic selection.

## Hide a preview or go back to automatic selection

Right-click the **folder** and select **Show more options**. The commands you see depend on the folder’s current settings.

| Command | When it appears | What happens |
| --- | --- | --- |
| **Hide folder preview** | The preview is visible. | Shows a plain folder icon and remembers your cover choice. |
| **Show folder preview** | The preview is hidden. | Restores your chosen cover or resumes automatic selection. |
| **Choose automatically** | You chose a cover yourself. | Clears your choice. A hidden preview stays hidden. |

Hiding a preview only changes the folder icon. Anyone with access can still open the files. Other apps and cached views may still show the content.

## Try the sample folder

The [download](https://github.com/ZeroCodingSkill/FolderFrame/releases/download/v0.5.21/FolderFrame-0.5.21-preview-x64.zip) includes a folder called `Try covers`. With FolderFrame on, open it in File Explorer using **Medium icons**, **Large icons**, or **Extra large icons**.

1. Look at the `Project` folder. Its automatic cover is `cover.jpg`.
2. Open `Project`, right-click `Poster.PNG`, and select **Show more options → Use as folder cover**. Go back to `Try covers` to see the new picture.
3. Right-click `Project` and select **Show more options → Hide folder preview**. The picture disappears.
4. Select **Show folder preview** from the same menu. The poster returns because FolderFrame remembers your choice.
5. Select **Choose automatically** to return to `cover.jpg`.

You can also try `Film.avi` if Windows can show a thumbnail for it. Choosing the same file that FolderFrame would pick automatically changes how the cover is selected, even if the picture stays the same.

## Automatic selection order

FolderFrame looks at files directly inside the folder. A photo in `Trips\Tokyo` can represent `Tokyo`, but FolderFrame won’t use it for `Trips`.

1. Pictures named `cover`, `folder`, `front`, `poster`, or `thumbnail`, in that order. The extension can be any [supported picture format](Formats.md).
2. Other pictures, followed by camera RAW files.
3. Videos and documents with a usable Windows thumbnail.
4. Text files, including TXT, CSV, and Markdown, if Windows can preview them.

Within a group, FolderFrame tries the most recently modified file first. It uses the file name to break ties. Folders with a custom icon or no usable thumbnail keep their usual Windows appearance.

### Limits

A cover you choose is checked first. Automatic selection examines up to 8,192 entries and tries up to 12 pictures. It then tries up to four other files, with one extra attempt for a different media type in some cases. A time limit can stop the search earlier.

The file size limit is 64 MiB for ordinary pictures and 512 MiB for camera RAW files. FolderFrame decodes images up to 64 megapixels directly. [Larger JPEGs](Formats.md#large-jpegs) need a thumbnail embedded in the file. RAW files use Windows thumbnails.

## Where your choices are stored

FolderFrame saves your choices in your Windows account. It records the folder and file identifiers and the chosen file’s name. It doesn’t copy images into your folders or create `desktop.ini` files.

[How FolderFrame stores choices](../src/FolderChoices.h) · [How it handles commands](../src/ExplorerCommands.h) · [Back to FolderFrame](../README.md)

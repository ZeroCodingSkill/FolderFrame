# Supported file types

[MediaFormats.h](../src/MediaFormats.h) is shared by automatic selection, the pin command and command registration. Thumbnails depend on Windows' image decoders and installed shell providers. The installer adds no codecs.

The menu recognizes 41 image and video extensions. Windows must be able to provide a preview for the file.

| File group | Recognized extensions |
| --- | --- |
| Pictures | JPG, JPEG, JPE, JFIF, PNG, APNG, BMP, GIF, TIF, TIFF, WebP, HEIC, HEIF, HIF, AVIF |
| Cameras | DNG, ARW, CR2, CR3, NEF |
| Movies | MP4, MP4V, M4V, MOV, MKV, AVI, WMV, MPEG, MPG, WebM, TS, M2TS, M2T, MTS, 3GP, 3G2, 3GPP, ASF, FLV, VOB, OGV |

FolderFrame also considers document and text files during automatic selection. A file extension alone does not guarantee a preview. The full list is in [MediaFormats.h](../src/MediaFormats.h).

## Large JPEGs

For JPEGs up to 64 megapixels, FolderFrame reads the image directly. For larger JPEGs, it asks Windows for a thumbnail already embedded in the file. It skips the full image and never writes a thumbnail to the file.

- The JPEG must be at most 64 MiB, with neither side longer than 50,000 pixels.
- For images over 64 megapixels, the embedded thumbnail must be readable and no larger than 1,024 pixels on either side. A very small thumbnail can look soft at larger icon sizes.
- A thumbnail in File Explorer can come from the Windows cache. Seeing one there doesn’t guarantee that the JPEG has a thumbnail inside it.

If a large JPEG has no usable embedded thumbnail, automatic selection tries the next candidate. **Use as folder cover** explains why the file can’t be used and keeps your previous choice.

[How FolderFrame chooses a cover](FolderControls.md#automatic-selection-order)

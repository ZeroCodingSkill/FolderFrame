# Settings

English is the default on every Windows display language. Open **App language** and select **English**, **한국어**, or **日本語**. The page updates immediately, including the help, controls, comparison captions, and accessible labels. The setting is saved for the current Windows account. Turning FolderFrame off keeps it. Full removal clears it. Unknown language codes fall back to English.

| English | 한국어 | 日本語 |
| --- | --- | --- |
| Use FolderFrame | FolderFrame 사용 | FolderFrame を使用する |
| App language | 앱 표시 언어 | アプリの表示言語 |
| Example | 예시 | 表示例 |
| Compatibility | 호환성 | 互換性 |
| Check now | 지금 확인 | 今すぐ確認 |
| Turn on FolderFrame? | FolderFrame을 켜시겠습니까? | FolderFrame をオンにしますか? |
| Fix previews automatically | 미리 보기 자동 복구 | プレビューを自動修復する |
| Refresh thumbnails now | 지금 미리 보기 새로 고침 | 今すぐサムネイルを再作成する |
| Restore previews if this app is missing | 앱 이동 또는 삭제 시 기본 미리 보기 복원 | アプリの移動・削除時にプレビューを元に戻す |
| Turn on and refresh | 켜고 새로 고침 | オンにしてサムネイルを再作成 |
| Turn on | 켜기 | オンにする |
| Review update | 업데이트 내용 확인 | 更新内容の確認 |
| Update and refresh | 업데이트 후 미리 보기 새로 고침 | 更新してサムネイルを再作成 |
| Uninstall and refresh | 제거 후 미리 보기 새로 고침 | アンインストールしてサムネイルを再作成 |
| Cancel | 취소 | キャンセル |

FolderFrame keeps safety notices, explanations of system changes, errors, diagnostic results, and File Explorer commands in English. The help shows the command names exactly as they appear in the FolderFrame menu. Windows supplies its own menu labels and system dialogs. App language never changes Explorer settings or how a cover is selected.

The English labels use short actions and sentence case, following [Microsoft’s guidance for Windows apps](https://learn.microsoft.com/en-us/windows/apps/design/style/writing-style). The [settings code](../setup/Setup.cs) uses three required strings per translated label. Stable [language codes](../setup/Registration.cs) keep earlier English and Korean choices compatible. The [uninstaller](../setup/Lifecycle.cs) recognizes all three codes.

The switch is the first setting. The example shows **Before · Windows** and **After · FolderFrame** side by side. [FolderExample.cs](../setup/FolderExample.cs) reads recognized Windows 11 artwork locally or uses a blue pattern. Changing a folder cover in File Explorer leaves the example unchanged. The usual enabled footer asks you to keep the settings file in its current folder.

## Choices before applying changes

- **Fix previews automatically** controls the optional [sign-in helper](Automatic.md).
- **Refresh thumbnails now** asks Windows to clear all file and folder thumbnails for this account when you confirm the current change. They are recreated as you browse.
- **Restore previews if this app is missing** applies to a later automatic removal. It is saved when you confirm the change.
- **Uninstall…** offers **Restore previews in closed folders** even while FolderFrame is off. Read the [removal details](Uninstall.md) before clearing the cache.

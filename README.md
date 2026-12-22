# DirNames

**Restore filenames from another folder or a saved directory listing.**

[Инструкция на русском](README.ru.md) · [Download for Windows](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) · [Releases and checksums](https://github.com/MakliJ/DirNames/releases/latest)

A recovery tool left you with files such as `VID_0037.wmv`. You still have the original names in a backup folder or an old Windows `dir` listing. DirNames finds unique pairs by **exact byte size and extension**. If the extensions changed during recovery, select **Не учитывать расширение** (Ignore extension) to match by size alone.

**Each file keeps its own extension in both modes.** Only the part before the last dot comes from the reference. The examples below assume the sizes match.

It works with any extension, including video, photo, audio, document and archive formats. The folders can have different layouts.

| Current name | Reference name | Default | Ignore extension |
|---|---|---|---|
| `VID_0037.wmv` | `Mountain trail.mp4` | No match | `Mountain trail.wmv` |
| `IMG_0042.JPG` | `Sunrise.jpg` | `Sunrise.JPG` | `Sunrise.JPG` |
| `audio_17` | `Ocean waves.wav` | No match | `Ocean waves` |
| `Park.wmv` | `Park.mpeg` | No match | Already correct |

**Review the pairs before applying.** Different files can have the same size. DirNames does not compare file contents or convert formats. Back up important files first.

## Start with two folders

Download [DirNames.exe](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) into a writable folder outside the two folders you want to compare. Run the file directly on Windows with .NET Framework 4.8. The app is unsigned. The interface and status messages are in Russian. The controls below are listed in screen order.

1. In the **top row**, select the folder with the names you want to keep. Use **Выбрать папку** to browse or drag the folder into the field.
2. In the **bottom row**, select the folder whose files you want to rename. **Поменять местами** swaps the two rows.
3. If the extensions changed, check **Не учитывать расширение**. It starts unchecked. Click **Сравнить** to create a report and preview.
4. Check the target folder and the columns **Сейчас** (current), **Новое имя** (actual new name) and **В образце** (reference). Click **Переименовать** and confirm to apply.

![Folder picker with Ignore extension enabled. The top folder provides names and the bottom folder receives them.](docs/select.png)

In this size-only preview, six files qualify. Group 8 contains several files of the same size. They are all skipped, even if an extension could narrow down the choices. To switch modes, click **Назад** (Back), change the checkbox and compare again.

![Preview of a comparison with unique matches, ambiguous names and missing files](docs/preview.png)

**Search filters the display only.** Applying the plan processes every eligible pair, including rows hidden by a filter. Files stay in their existing subfolders. Folders are never renamed.

Click **Вернуть прежние имена** to undo. After reopening the app, use **Отменить последнее переименование**. Keep the `Таблицы` folder next to the executable. It contains the reports, plans and undo journals.

## Command Prompt

Open `cmd.exe` in the folder containing DirNames.exe. Replace the example paths with your own. For each new comparison, choose an unused CSV filename.

**1. Create a report** without renaming any files. Choose one of these two commands for a new `pairs.csv`.

Match by size and extension

```bat
DirNames.exe match "C:\Example\Original" "C:\Example\Recovered" "pairs.csv"
```

Match by size alone (Ignore extension)

```bat
DirNames.exe match "C:\Example\Original" "C:\Example\Recovered" "pairs.csv" --ignore-extension
```

The mode is saved in the plan. Preview the changes in the selected folder with the same command in either mode.

```bat
DirNames.exe rename "pairs.csv" "C:\Example\Recovered"
```

The CSV starts with the two current names. Columns 5 and 6 show the decision for each direction. **Переименовать** means rename and **Несколько вариантов** means multiple candidates. **Новое имя в папке 1** and **Новое имя в папке 2** show the proposed names for the respective folders. A blank new name means no rename.

**2. Apply** after reviewing the CSV. **The final path selects the folder that changes.** Use either of the two original roots. Here, only files in `Recovered` are renamed.

```bat
DirNames.exe rename "pairs.csv" "C:\Example\Recovered" --apply
```

**Undo** the changes in that same folder.

```bat
DirNames.exe undo "pairs.csv" "C:\Example\Recovered" --apply
```

To rename files in `Original` instead, use that folder as the last path in the preview and apply commands. Both directions use names saved **at comparison time**. Running the opposite direction does not undo a previous rename. Use `undo` to roll back, or compare again for current names.

## Only have an old file list?

Either input can be a folder or a text file from `dir /n /c /s`. Use **Из TXT** in the window, or replace a folder path in `match` with the listing. The original files can be offline. The folder you actually rename must be available at the path recorded in the listing.

To save a Unicode listing for later, run these lines in Command Prompt. Use a new filename outside the scanned folder. The `>` operator overwrites that file if it already exists.

```bat
set "DIRCMD="
cmd /d /u /c dir "C:\Example\Original" /n /c /s > "original.txt"
DirNames.exe match "original.txt" "C:\Example\Recovered" "pairs-from-list.csv"
```

## What gets skipped?

- Matching is recursive across both trees. Names, timestamps and relative paths are ignored. By default, the final extension is compared case-insensitively. Files without extensions match only other extensionless files in this mode.
- Size-only matching requires the byte count to be unique on each side. A file without an extension stays extensionless. If a dotted reference name would introduce an extension, or the new name is invalid on Windows, the row is marked **Имя не подходит** and skipped.
- A pair must be unique on both sides. Missing matches, ambiguous groups and conflicting names stay out of the plan. A name swap can be completed using temporary names.
- Direct scans skip hidden and system entries, reparse points, the running executable and its report folder. Saved lists must use standard English or Russian Windows DIR output. Check for access errors when creating them.
- The UTF-8 CSV uses a semicolon separator. Keep the original unchanged with its `.plan` file. For annotations, save a copy. Use only plans you created or trust.
- Renaming checks paths and sizes again. A different file of the same size can still go undetected. Avoid editing or syncing the folder during the operation. On non-NTFS volumes, additional integrity checks can read entire target files.
- If a run is interrupted, keep the `.undo` or `.reverse.undo` journal and any `.dn-*.tmp` files. Resolve any locks, then run `undo` for the same folder. Undo restores names only.

## Build and test

From a source checkout on Windows, run the following in PowerShell. The build uses the .NET Framework C# compiler and WPF. The test creates temporary folders, checks both directions, verifies file contents and tests undo.

```powershell
.\source\build.cmd
.\tests\Smoke.ps1
.\tests\SizeOnly.ps1
```

The executable includes the [MIT License](LICENSE). Run `DirNames.exe --license` to read it or `DirNames.exe --help` for help in English and Russian.

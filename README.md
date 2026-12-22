# DirNames

**Restore filenames from another folder or a saved directory listing.**

[Инструкция на русском](README.ru.md) · [Download for Windows](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) · [Releases and checksums](https://github.com/MakliJ/DirNames/releases/latest)

A recovery tool left you with files such as `VID_0037.MP4`. You still have the original names in a backup folder or an old Windows `dir` listing. DirNames looks for a unique match by **exact byte size and extension**, then shows which names it can restore in place.

It works with any extension, including video, photo, audio, document and archive formats. The folders can have different layouts.

| Current name | Reference name | What happens |
|---|---|---|
| `VID_0037.MP4` | `Mountain trail.mp4` | One match on each side. The name can be restored. |
| `Map.png` | `Map.png` | Already correct. |
| `IMG_0511.JPG` | Two JPGs of the same size | Ambiguous. The file keeps its name. |

**Review the pairs before applying.** Different files can have the same size and extension. DirNames does not compare the contents of the two folders. Back up important files first.

## Start with two folders

Download [DirNames.exe](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) into a writable folder outside the two folders you want to compare. Run the file directly on Windows with .NET Framework 4.8. The app is unsigned. The interface and status messages are in Russian. The controls below are listed in screen order.

1. In the **top row**, select the folder with the names you want to keep. Use **Выбрать папку** to browse or drag the folder into the field.
2. In the **bottom row**, select the folder whose files you want to rename. **Поменять местами** swaps the two rows.
3. Click **Сравнить** to compare. This step only creates the report and plan.
4. Check **Сейчас** (current name), **Имя по образцу** (reference name) and the target path above the table. Click **Переименовать** and confirm to apply.

![Folder picker. The top folder provides names and the bottom folder receives them.](docs/select.png)

The preview below uses sample listings. Six files qualify. The four ambiguous JPG entries share group 8, so you can review all candidates together.

![Preview of a comparison with unique matches, ambiguous names and missing files](docs/preview.png)

**Search filters the display only.** Applying the plan processes every eligible pair, including rows hidden by a filter. Files stay in their existing subfolders. Folders are never renamed.

Click **Вернуть прежние имена** to undo. After reopening the app, use **Отменить последнее переименование**. Keep the `Таблицы` folder next to the executable. It contains the reports, plans and undo journals.

## Command Prompt

Open `cmd.exe` in the folder containing DirNames.exe. Replace the example paths with your own. For each new comparison, choose an unused CSV filename.

**1. Compare and preview** without renaming any files.

```bat
DirNames.exe match "C:\Example\Original" "C:\Example\Recovered" "pairs.csv"
DirNames.exe rename "pairs.csv" "C:\Example\Recovered"
```

In the CSV, the first two columns show the names in folders 1 and 2. Columns 5 and 6 show the decision for each direction. Look for **Переименовать** (rename) in the column for the folder you intend to change. **Несколько вариантов** means there are multiple candidates.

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

- Matching is recursive across both trees. Names, timestamps and relative paths are ignored. The final extension is case-insensitive. Files without extensions form their own group.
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
```

The executable includes the [MIT License](LICENSE). Run `DirNames.exe --license` to read it or `DirNames.exe --help` for help in English and Russian.

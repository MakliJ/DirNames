# DirNames

[Download for Windows](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) · [Инструкция на русском](README.ru.md) · [Releases and checksums](https://github.com/MakliJ/DirNames/releases/latest)

**Restore filenames from another folder or a saved Windows `dir` listing.** Suppose a recovery tool left you with `00017.wmv`, and your backup lists `Trip.mpeg`. Match the two and the recovered file becomes **`Trip.wmv`**. It keeps its own extension, contents and location.

## Get started

Download [DirNames.exe](https://github.com/MakliJ/DirNames/releases/latest/download/DirNames.exe) to a writable folder outside the two folders you want to compare. Double-click to run. The app is portable, unsigned and requires Windows with .NET Framework 4.8. The interface and status messages are in Russian. The labels below follow the order on screen.

1. Choose the reference folder in the **top row** and the folder to rename in the **bottom row**. Subfolders are included. Click **Поменять местами** to swap the two folders.
2. Adjust the settings or leave both fields blank. Click **Сравнить** (Compare) to preview without changing any names.
3. Check the target folder and the columns **Сейчас** (current), **Новое имя** (new name) and **В образце** (reference). Review unresolved files if needed. Click **Переименовать** (Rename) and confirm.

![Choose folders, set a minimum size and enter a percentage tolerance](docs/select.png)

| Setting | What it does |
|---|---|
| Не учитывать расширение · Ignore extension | Enable if extensions changed during recovery. By default, extensions have to match, ignoring case. Files always keep their own extensions, including case. |
| Минимальный размер, МБ · Minimum size | Enter `10` to include only files **larger than 10 MB**. Files at or below the threshold on either side are excluded from matching and the CSV. Blank includes all sizes. `0` excludes empty files. 1 MB = 1,048,576 bytes. |
| Допустимая разница в размере, % · Tolerance | Blank or `0` means exact sizes only. Enter `1` to look for remaining matches within 1% inclusive. Both `0.5` and `0,5` are accepted. |

**Exact matches take priority.** If the same size exists on both sides but multiple files could match, those entries are reserved for manual review. Among the remaining files, each must be the other's unique closest eligible match in bytes. Paired files are removed from further consideration. Ties stay unresolved.

The percentage difference is the absolute difference in bytes divided by the reference size, multiplied by 100. For example, 1,000,000,000 and 1,010,000,000 bytes differ by **1%**. With a 1% tolerance, one more byte would fall outside the limit. The comparison uses the unrounded difference. An empty reference can only match another empty file automatically.

![Four proposed renames, including two exact matches and two within the 1% tolerance](docs/preview.png)

The size column shows the current file's size, or the reference size if there is no current file. Hover over the size or delta to see both paths and sizes. The CSV includes **Байт 1** (reference bytes), **Байт 2** (current bytes), **Дельта, %** (percentage difference) and **Подбор** (exact, within tolerance or manual).

## Review unresolved files

Check **Только проблемные** (Problems only) to see unmatched files, ambiguous groups and name conflicts. **Только изменения** (Changes only) shows proposed renames.

![Problems only filter](docs/problems.png)

1. Double-click an unpaired row on either side or select it and click **Подобрать пару…** (Find a match).
2. The closest available candidates appear first. Search by name or folder, check the difference and the proposed filename, then click **Связать** (Pair). To pick a file outside the tolerance, enable **Показать и за пределами допуска** and confirm the exception.
3. Click **Разъединить** (Unpair) to change a match. **Пропустить** (Skip) excludes a row from renaming. Clear the filters, select a skipped row and click **Вернуть в работу** to restore it.

![Choosing one of three files of the same size](docs/pick.png)

A manual decision updates the current CSV and plan and rechecks name conflicts. Close the CSV in Excel before editing matches. To change the settings, click **Назад** (Back) and compare again.

**Review all pairs before applying.** Search and filters change the view only. Applying the plan processes every eligible pair, including hidden rows. Different files can have the same size. DirNames does not compare contents across folders. Back up important files first.

Click **Вернуть прежние имена** to undo or use **Отменить последнее переименование** after reopening the app. Keep the `Таблицы` folder next to the executable. When updating, replace only the EXE.

## Command Prompt

Open `cmd.exe` in the folder containing DirNames.exe. Replace the example paths with your own. For each new comparison, choose an unused CSV filename.

**1. Create a report** without renaming any files. Choose one of these two commands for a new `pairs.csv`.

Match by size and extension

```bat
DirNames.exe match "C:\Example\Original" "C:\Example\Recovered" "pairs.csv"
```

Ignore extensions, exclude files up to 1 MB and allow a 1% difference. All three options can be used independently.

```bat
DirNames.exe match "C:\Example\Original" "C:\Example\Recovered" "pairs.csv" --ignore-extension --min-mb 1 --delta-percent 1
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

To rename files in `Original` instead, use that folder as the last path in the preview and apply commands. Both directions use the names saved **at comparison time**. The first input remains the percentage reference even when applying the plan in reverse. Running the opposite direction does not undo a previous rename. Use `undo` to roll back, or compare again for current names.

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
- A file without an extension stays extensionless. If a dotted reference name would introduce an extension, or the new name is invalid on Windows, the row is marked **Имя не подходит** and skipped.
- Only unambiguous pairs are selected automatically. Missing matches, unresolved groups and conflicting names stay out of the plan. A name swap can be completed using temporary names.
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
.\tests\Tolerance.ps1
```

The executable includes the [MIT License](LICENSE). Run `DirNames.exe --license` to read it or `DirNames.exe --help` for help in English and Russian.

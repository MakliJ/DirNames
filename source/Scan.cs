using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static partial class DirNames {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool FindNextFileW(IntPtr handle,out FindData data);

    // Enumerate a live folder tree without opening file contents or launching cmd.exe.
    static Listing ScanFolder(string root) {
        int skipped;
        return ScanFolder(root,null,null,out skipped);
    }

    // The exclusions are absolute paths. Count a skipped directory once, without entering it.
    static Listing ScanFolder(string root,string excludedFile,string excludedDirectory,out int skippedEntries) {
        const uint Hidden=0x2, SystemFile=0x4;
        const int FileNotFound=2, NoMoreFiles=18;
        skippedEntries=0;
        Check(!String.IsNullOrEmpty(root) && root.Length>2,"Укажи полный путь к выбранной папке.");
        var result=new Listing { Root=Folder(root.Replace('/','\\')) };
        if (!String.IsNullOrEmpty(excludedDirectory)) {
            excludedDirectory=Folder(excludedDirectory.Replace('/','\\'));
            Check(!Under(result.Root,excludedDirectory),"Выбери папку с файлами за пределами папки отчётов.");
        }
        if (excludedFile!=null) excludedFile=excludedFile.Replace('/','\\');
        var pending=new Stack<string>();
        pending.Push(result.Root);
        while (pending.Count>0) {
            string dir=pending.Pop();
            CheckFolders(dir);
            // Drive roots themselves can have both hidden and system attributes.
            if (dir==result.Root && dir.Length>3) {
                uint attr=GetFileAttributesW(Native(dir));
                if (attr==UInt32.MaxValue) throw WinError(dir,Marshal.GetLastWin32Error());
                Check((attr & (Hidden|SystemFile))==0,"Выбрана скрытая или системная папка. " + dir);
            }
            Check(result.Dirs.Add(dir),"Папка встречается дважды. " + dir);
            FindData entry;
            IntPtr cursor=FindFirstFileW(Native(Join(dir,"*")),out entry);
            if (cursor==new IntPtr(-1)) {
                int error=Marshal.GetLastWin32Error();
                if (error!=FileNotFound) throw WinError(dir,error);
                CheckFolders(dir); // An empty directory can return no wildcard matches.
                continue;
            }
            var children=new List<string>();
            var names=new HashSet<string>(CI);
            int closeError=0;
            try {
                do {
                    if (entry.Name=="." || entry.Name=="..") continue;
                    string path=Join(dir,entry.Name);
                    if ((entry.Attr & (Hidden|SystemFile|Reparse))!=0 ||
                        CI.Equals(path,excludedFile) || CI.Equals(path,excludedDirectory)) {
                        skippedEntries++;
                        continue;
                    }
                    Leaf(entry.Name);
                    Check(names.Add(entry.Name),"Совпадают имена без учёта регистра. " + path);
                    if ((entry.Attr & DirAttribute)!=0) {
                        children.Add(path);
                    } else {
                        long size=checked((long)(((ulong)entry.High << 32) | entry.Low));
                        result.Files.Add(new Item { Dir=dir, Name=entry.Name, Bytes=size });
                        result.Total=checked(result.Total+size);
                    }
                } while (FindNextFileW(cursor,out entry));
                int error=Marshal.GetLastWin32Error();
                if (error!=NoMoreFiles) throw WinError(dir,error);
            } finally {
                if (!FindClose(cursor)) closeError=Marshal.GetLastWin32Error();
            }
            if (closeError!=0) throw WinError(dir,closeError);
            // Match the depth-first directory order of DIR /S without recursive calls.
            for (int i=children.Count-1;i>=0;i--) pending.Push(children[i]);
        }
        return result;
    }
}

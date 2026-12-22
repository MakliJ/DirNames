using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static partial class DirNames {
    // Native Unicode file operations keep long names literal, including [ ], &, %, ! and leading spaces.
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct FindData {
        public uint Attr;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Access, Written;
        public uint High, Low, Reserved0, Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=14)] public string ShortName;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct FileData {
        public uint Attr;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Access, Written;
        public uint Volume, High, Low, Links, IdHigh, IdLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr FindFirstFileW(string path,out FindData data);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool FindClose(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetFileAttributesW(string name);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h,out FileData info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileExW(string from,string target,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformationW(string root, IntPtr vol, uint nVol, IntPtr serial, IntPtr max,
        IntPtr flags, StringBuilder system, uint nSystem);
    const uint DirAttribute=0x10, Reparse=0x400;
    static bool useFileId;
    static void SetVerification(string root) {
        string volume=root.Substring(0,3);
        if (root.StartsWith(@"\\",StringComparison.Ordinal)) {
            int i=root.IndexOf('\\',root.IndexOf('\\',2)+1);
            volume=WithSlash(i<0 ? root : root.Substring(0,i));
        }
        var type=new StringBuilder(128);
        useFileId=GetVolumeInformationW(volume,IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,type,128)
            && CI.Equals(type.ToString(),"NTFS");
        if (!useFileId) Console.WriteLine("Вне NTFS для проверки сохранности будут прочитаны файлы выбранной папки. Это может занять время.");
    }
    static string Native(string path) {
        return path.StartsWith(@"\\",StringComparison.Ordinal) ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
    }
    static IOException WinError(string path,int code) {
        return new IOException(path + ". " + new Win32Exception(code).Message + " (" + code + ")");
    }
    static void CheckFolders(string dir) {
        int at=dir.StartsWith(@"\\",StringComparison.Ordinal) ? dir.IndexOf('\\',dir.IndexOf('\\',2)+1) : 3;
        if (at<0) at=dir.Length;
        while(true) {
            string here=dir.Substring(0,at);
            uint attr=GetFileAttributesW(Native(here));
            if (attr==UInt32.MaxValue) throw WinError(here,Marshal.GetLastWin32Error());
            Check((attr & (DirAttribute|Reparse))==DirAttribute, "Недоступная папка или ссылка. " + here);
            if (at==dir.Length) break;
            at=dir.IndexOf('\\',at+1);
            if (at<0) at=dir.Length;
        }
    }
    static string ExistingName(string path) {
        FindData f;
        IntPtr h=FindFirstFileW(Native(path),out f);
        if (h==new IntPtr(-1)) {
            int err=Marshal.GetLastWin32Error();
            if (err==2) return null;
            throw WinError(path,err);
        }
        FindClose(h);
        return f.Name;
    }
    static string Identify(string path,long bytes,bool metadataOnly=false) {
        // NTFS IDs survive renames. Elsewhere file IDs can change, so use a checksum for verification only.
        bool read=!useFileId && !metadataOnly;
        using (var h=CreateFileW(Native(path),read ? 0x80000000U : 0U,read ? 1U : 7U,IntPtr.Zero,3,0x00200000,IntPtr.Zero)) {
            if (h.IsInvalid) throw WinError(path,Marshal.GetLastWin32Error());
            FileData info;
            if (!GetFileInformationByHandle(h,out info)) throw WinError(path,Marshal.GetLastWin32Error());
            Check((info.Attr & (DirAttribute|Reparse))==0,"Вместо файла обнаружена папка или ссылка. " + path);
            Check((((long)info.High << 32) | info.Low)==bytes,"Размер изменился. Обнови опись. " + path);
            string mark=String.Format(Inv,"{0:X8}-{1:X8}{2:X8}-",info.Volume,info.Written.dwHighDateTime,info.Written.dwLowDateTime);
            if (useFileId) return mark+String.Format(Inv,"{0:X8}{1:X8}",info.IdHigh,info.IdLow);
            if (!read) return mark;
            using (var input=new FileStream(h,FileAccess.Read,1024*1024)) return mark+Digest(input);
        }
    }
    static void MoveOne(Op op,string next) {
        string old=op.PathOf(op.Current), dest=op.PathOf(next);
        CheckFolders(op.Dir);
        Check(ExistingName(old)==op.Current && op.Stamp.StartsWith(Identify(old,op.Bytes,true),StringComparison.Ordinal),
            "Файл изменился или исчез. " + old);
        // MOVEFILE_WRITE_THROUGH only. Neither replacing an existing entry nor copying is allowed.
        if (!MoveFileExW(Native(old),Native(dest),8)) throw WinError(old+" → "+dest,Marshal.GetLastWin32Error());
        op.Current=next;
    }
}

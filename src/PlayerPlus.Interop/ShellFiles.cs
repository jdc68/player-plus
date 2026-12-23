using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class ShellFiles
{
    private const uint DRIVE_FIXED = 3;
    private const uint FOF_NOCONFIRMATION = 0x10;
    private const uint FOF_ALLOWUNDO = 0x40;
    private const uint FOF_WANTNUKEWARNING = 0x4000;
    private const uint FOFX_RECYCLEONDELETE = 0x80000;
    private const int SHCNE_UPDATEITEM = 0x2000;
    private const uint SHCNF_PATHW = 0x5;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;

    // Explorer windows draw the file again, thumbnail included
    public static void NotifyChanged(string path) => SHChangeNotify(SHCNE_UPDATEITEM, SHCNF_PATHW, path, 0);

    // Explorer reads file types, icons and Open with again
    public static void NotifyAssociationsChanged() => SHChangeNotify(SHCNE_ASSOCCHANGED, 0, 0, 0);

    // only local fixed drives have a Recycle Bin; USB sticks, optical and network drives don't
    public static bool HasRecycleBin(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        return GetDriveType(root) == DRIVE_FIXED;
    }

    // call on an STA thread; true when every file went to the Recycle Bin. recycled gets each file and its place in the bin
    public static bool Recycle(nint owner, IEnumerable<string> paths, ICollection<(string Path, string? Bin)>? recycled = null)
    {
        var operation = (IFileOperation)new FileOperation();
        try
        {
            // FOF_NOCONFIRMATION: we ask ourselves; FOF_WANTNUKEWARNING: the shell still asks before a permanent delete
            operation.SetOperationFlags(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOFX_RECYCLEONDELETE);
            if (owner != 0) operation.SetOwnerWindow(owner);
            if (recycled != null) operation.Advise(new RecycleSink(recycled));
            var any = false;
            foreach (var path in paths)
            {
                var iid = typeof(IShellItem).GUID;
                if (SHCreateItemFromParsingName(path, 0, ref iid, out var item) != 0 || item == null) continue;
                operation.DeleteItem(item, 0);
                Marshal.ReleaseComObject(item);
                any = true;
            }
            if (!any) return false;
            return operation.PerformOperations() == 0 && !operation.GetAnyOperationsAborted();
        }
        finally
        {
            Marshal.ReleaseComObject(operation);
        }
    }

    // files of one folder, selected in a File Explorer window
    public static bool ShowInFolder(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return false;
        var folder = Path.GetDirectoryName(paths[0]);
        if (folder == null || SHParseDisplayName(folder, 0, out var folderId, 0, out _) != 0) return false;
        var items = new List<nint>();
        try
        {
            foreach (var path in paths)
            {
                if (SHParseDisplayName(path, 0, out var id, 0, out _) == 0) items.Add(id);
            }
            return SHOpenFolderAndSelectItems(folderId, (uint)items.Count, [.. items], 0) == 0;
        }
        finally
        {
            foreach (var id in items) ILFree(id);
            ILFree(folderId);
        }
    }

    [ComImport]
    [Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint context, ref Guid handler, ref Guid iid, out nint result);
        void GetParent(out IShellItem parent);
        [PreserveSig]
        int GetDisplayName(uint form, out nint name);
    }

    private const uint SIGDN_FILESYSPATH = 0x80058000;

    private static string? PathOf(IShellItem? item)
    {
        if (item == null || item.GetDisplayName(SIGDN_FILESYSPATH, out var name) != 0) return null;
        try
        {
            return Marshal.PtrToStringUni(name);
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    [ComImport]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem? item, nint newName);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem? item, nint newName, int result, IShellItem? created);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem? item, IShellItem? folder, nint newName);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem? item, IShellItem? folder, nint newName, int result, IShellItem? created);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem? item, IShellItem? folder, nint newName);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem? item, IShellItem? folder, nint newName, int result, IShellItem? created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem? item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem? item, int result, IShellItem? created);
        [PreserveSig] int PreNewItem(uint flags, IShellItem? folder, nint newName);
        [PreserveSig] int PostNewItem(uint flags, IShellItem? folder, nint newName, nint template, uint attributes, int result, IShellItem? created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    private sealed class RecycleSink(ICollection<(string Path, string? Bin)> recycled) : IFileOperationProgressSink
    {
        public int PostDeleteItem(uint flags, IShellItem? item, int result, IShellItem? created)
        {
            // no item in the bin: deleted for good after the shell's own question
            if (result >= 0 && created != null && PathOf(item) is { } path) recycled.Add((path, PathOf(created)));
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, IShellItem? item, nint newName) => 0;
        public int PostRenameItem(uint flags, IShellItem? item, nint newName, int result, IShellItem? created) => 0;
        public int PreMoveItem(uint flags, IShellItem? item, IShellItem? folder, nint newName) => 0;
        public int PostMoveItem(uint flags, IShellItem? item, IShellItem? folder, nint newName, int result, IShellItem? created) => 0;
        public int PreCopyItem(uint flags, IShellItem? item, IShellItem? folder, nint newName) => 0;
        public int PostCopyItem(uint flags, IShellItem? item, IShellItem? folder, nint newName, int result, IShellItem? created) => 0;
        public int PreDeleteItem(uint flags, IShellItem? item) => 0;
        public int PreNewItem(uint flags, IShellItem? folder, nint newName) => 0;
        public int PostNewItem(uint flags, IShellItem? folder, nint newName, nint template, uint attributes, int result, IShellItem? created) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [ComImport]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        uint Advise(IFileOperationProgressSink sink);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(nint dialog);
        void SetProperties(nint properties);
        void SetOwnerWindow(nint owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(nint items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, nint sink);
        void RenameItems(nint items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, nint sink);
        void MoveItems(nint items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, nint sink);
        void CopyItems(nint items, IShellItem folder);
        void DeleteItem(IShellItem item, nint sink);
        void DeleteItems(nint items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string? template, nint sink);
        [PreserveSig]
        int PerformOperations();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetAnyOperationsAborted();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, nint bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(nint folder, uint count, nint[] items, uint flags);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(nint pidl);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial void SHChangeNotify(int eventId, uint flags, string item1, nint item2);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveType(string root);
}

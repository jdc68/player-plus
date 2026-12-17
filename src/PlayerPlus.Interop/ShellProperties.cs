using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class ShellProperties
{
    private const int GPS_BESTEFFORT = 0x40;

    // shell property names to display strings, formatted as Explorer shows them; missing ones are left out
    public static Dictionary<string, string> Read(string path, IEnumerable<string> names)
    {
        var values = new Dictionary<string, string>();
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(path, 0, GPS_BESTEFFORT, ref iid, out var store) != 0 || store == null) return values;
        try
        {
            foreach (var name in names)
            {
                if (PSGetPropertyKeyFromName(name, out var key) != 0) continue;
                if (store.GetValue(key, out var value) != 0) continue;
                try
                {
                    if (value.Type == 0) continue;
                    if (PSFormatForDisplayAlloc(key, value, 0, out var text) == 0 && !string.IsNullOrWhiteSpace(text)) values[name] = text.Trim();
                }
                finally
                {
                    PropVariantClear(ref value);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
        return values;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        private readonly ushort reserved1, reserved2, reserved3;
        private readonly nint value1, value2;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string path, nint bindContext, int flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    private static extern int PSGetPropertyKeyFromName(string name, out PropertyKey key);

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    private static extern int PSFormatForDisplayAlloc(in PropertyKey key, in PropVariant value, int flags,
        [MarshalAs(UnmanagedType.LPWStr)] out string? text);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}

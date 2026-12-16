using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class Shlwapi
{
    // Explorer's own name order: "2" before "10"
    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int StrCmpLogicalW(string a, string b);
}

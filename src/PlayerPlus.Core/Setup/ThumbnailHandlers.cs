using Microsoft.Win32;

namespace PlayerPlus.Core.Setup;

// thumbnails in Explorer for the formats Windows shows only an icon for
public static class ThumbnailHandlers
{
    public const string ClassId = "{0e205299-aae6-483f-8b5d-96a25049482a}";
    public const string FileName = "PlayerPlus.Thumbnails.comhost.dll";
    private const string Classes = @"Software\Classes";
    private const string Handler = @"ShellEx\{e357fccd-a995-4576-b01f-234630154e96}";

    private static readonly string[] NoHandler = [".flv", ".ape", ".wv", ".dsf", ".dff", ".svg"];
    // Windows has a handler for these, which is no use without the extension from the Store
    private static readonly string[] NeedCodec = [".heic", ".heif", ".avif", ".jxl"];

    public static void Register(RegistryKey user, RegistryKey machine, string folder, Func<string, bool> windowsOpens)
    {
        Unregister(user);
        var library = Path.Combine(folder, FileName);
        if (!File.Exists(library)) return;
        using (var server = user.CreateSubKey($@"{Classes}\CLSID\{ClassId}"))
        {
            server.SetValue("", "Player+ thumbnails");
            using var inproc = server.CreateSubKey("InprocServer32");
            inproc.SetValue("", library);
            inproc.SetValue("ThreadingModel", "Both");
        }
        var wanted = NoHandler.Where(ext => !HasHandler(user, ext) && !HasHandler(machine, ext))
            .Concat(NeedCodec.Where(ext => !HasHandler(user, ext) && !windowsOpens(ext)));
        foreach (var ext in wanted)
        {
            using var handler = user.CreateSubKey($@"{Classes}\{ext}\{Handler}");
            handler.SetValue("", ClassId);
        }
    }

    // only our own handlers go
    public static void Unregister(RegistryKey user)
    {
        foreach (var ext in NoHandler.Concat(NeedCodec))
        {
            using (var handler = user.OpenSubKey($@"{Classes}\{ext}\{Handler}"))
                if (!string.Equals(handler?.GetValue("") as string, ClassId, StringComparison.OrdinalIgnoreCase)) continue;
            user.DeleteSubKeyTree($@"{Classes}\{ext}\{Handler}", throwOnMissingSubKey: false);
        }
        user.DeleteSubKeyTree($@"{Classes}\CLSID\{ClassId}", throwOnMissingSubKey: false);
    }

    private static bool HasHandler(RegistryKey root, string ext)
    {
        foreach (var key in new[] { ext, $@"SystemFileAssociations\{ext}" })
        {
            using var handler = root.OpenSubKey($@"{Classes}\{key}\{Handler}");
            if (handler?.GetValue("") is string { Length: > 0 }) return true;
        }
        return false;
    }
}

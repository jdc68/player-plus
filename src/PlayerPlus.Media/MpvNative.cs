using System.Runtime.InteropServices;

namespace PlayerPlus.Media;

internal static unsafe partial class MpvNative
{
    public const string Lib = MpvLibrary.FileName;

    public const int EventNone = 0;
    public const int EventShutdown = 1;
    public const int EventLogMessage = 2;
    public const int EventStartFile = 6;
    public const int EventEndFile = 7;
    public const int EventFileLoaded = 8;
    public const int EventVideoReconfig = 17;
    public const int EventSeek = 20;
    public const int EventPlaybackRestart = 21;
    public const int EventPropertyChange = 22;

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public int Id;
        public int Error;
        public ulong ReplyUserdata;
        public void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyData
    {
        public byte* Name;
        public MpvFormat Format;
        public void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EndFileData
    {
        public int Reason;
        public int Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LogData
    {
        public byte* Prefix;
        public byte* Level;
        public byte* Text;
        public int LogLevel;
    }

    public const int FormatNodeMap = 8;
    public const int FormatByteArray = 9;

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct Node
    {
        [FieldOffset(0)] public long Int;
        [FieldOffset(0)] public void* Data;
        [FieldOffset(8)] public int Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NodeList
    {
        public int Count;
        public Node* Values;
        public byte** Keys;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ByteArray
    {
        public byte* Data;
        public nuint Size;
    }

    [LibraryImport(Lib)] public static partial ulong mpv_client_api_version();
    [LibraryImport(Lib)] public static partial nint mpv_error_string(int error);
    [LibraryImport(Lib)] public static partial void mpv_free(nint data);
    [LibraryImport(Lib)] public static partial nint mpv_create();
    [LibraryImport(Lib)] public static partial int mpv_initialize(nint ctx);
    [LibraryImport(Lib)] public static partial void mpv_terminate_destroy(nint ctx);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_set_option_string(nint ctx, string name, string data);
    [LibraryImport(Lib)] public static partial int mpv_command(nint ctx, nint* args);
    [LibraryImport(Lib)] public static partial int mpv_command_ret(nint ctx, nint* args, Node* result);
    [LibraryImport(Lib)] public static partial void mpv_free_node_contents(Node* node);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_set_property_string(nint ctx, string name, string data);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_set_property(nint ctx, string name, MpvFormat format, void* data);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_get_property(nint ctx, string name, MpvFormat format, void* data);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial nint mpv_get_property_string(nint ctx, string name);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_observe_property(nint ctx, ulong userdata, string name, MpvFormat format);
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)] public static partial int mpv_request_log_messages(nint ctx, string minLevel);
    [LibraryImport(Lib)] public static partial Event* mpv_wait_event(nint ctx, double timeout);
    [LibraryImport(Lib)] public static partial void mpv_wakeup(nint ctx);

    public static string ErrorText(int error) => Marshal.PtrToStringUTF8(mpv_error_string(error)) ?? error.ToString();
}

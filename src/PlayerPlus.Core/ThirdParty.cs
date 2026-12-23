namespace PlayerPlus.Core;

public sealed record ThirdPartyLibrary(string Name, string Use, string License, string Url, string[] Files);

public static class ThirdParty
{
    // every file of the build that isn't ours; tools/check-licenses.ps1 holds the publish folder to this list
    public static IReadOnlyList<ThirdPartyLibrary> Libraries { get; } =
    [
        new("mpv (libmpv)", "Video and audio playback", "GPLv3 (this build)",
            "https://github.com/shinchiro/mpv-winbuild-cmake", ["libmpv-2.dll"]),
        new("FFmpeg", "Decoders and containers, inside libmpv", "GPLv3 (this build)", "https://ffmpeg.org", []),
        new("libass", "Subtitles, inside libmpv", "ISC", "https://github.com/libass/libass", []),
        new("libplacebo", "Video rendering, inside libmpv", "LGPL 2.1+", "https://code.videolan.org/videolan/libplacebo", []),
        new("Other libraries of the libmpv build", "HarfBuzz, FreeType, FriBidi, dav1d, Little CMS, LuaJIT, zimg and more",
            "Each under its own license", "https://github.com/shinchiro/mpv-winbuild-cmake/tree/master/packages", []),
        new("Magick.NET (ImageMagick)", "SVG, and HEIC, AVIF and JPEG XL when Windows has no codec", "Apache 2.0",
            "https://github.com/dlemstra/Magick.NET", ["Magick.NET-Q8-x64.dll", "Magick.NET.Core.dll", "Magick.Native-Q8-x64.dll"]),
        new("Other libraries of the Magick.NET build", "libheif, libde265, dav1d, libjxl, librsvg, Cairo, Pango and more",
            "Each under its own license", "https://github.com/dlemstra/Magick.Native", []),
        new("Geist and Geist Mono", "Fonts", "SIL Open Font License 1.1", "https://github.com/vercel/geist-font", []),
        new("C#/WinRT and the Windows SDK projection", "Media keys and the system media overlay", "MIT",
            "https://github.com/microsoft/CsWinRT", ["WinRT.Runtime.dll", "Microsoft.Windows.SDK.NET.dll"]),
        new(".NET and WPF", "Runtime, installed separately", "MIT", "https://github.com/dotnet/runtime", []),
    ];
}

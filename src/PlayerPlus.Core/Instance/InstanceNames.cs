namespace PlayerPlus.Core.Instance;

public static class InstanceNames
{
    // client.c builds the same names
    public static string Mutex(string? profile) => @"Local\PlayerPlus" + Suffix(profile);

    public static string Pipe(uint sessionId, string? profile) => $"PlayerPlus.{sessionId}{Suffix(profile)}";

    private static string Suffix(string? profile) =>
        string.IsNullOrWhiteSpace(profile) ? "" : "." + profile.Trim(' ', '\t');
}

# Dot-source from test scripts: Player+ windows then open on the smallest screen,
# away from the one the user works on. Does nothing with a single screen.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Namespace TestScreen -Name Dpi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[TestScreen.Dpi]::SetProcessDPIAware() | Out-Null
$screens = [System.Windows.Forms.Screen]::AllScreens
if ($screens.Count -gt 1) {
    $small = $screens | Sort-Object { $_.Bounds.Width * $_.Bounds.Height } | Select-Object -First 1
    $b = $small.Bounds
    $env:PLAYERPLUS_TEST_SCREEN = "$($b.X + [int]($b.Width / 2)),$($b.Y + [int]($b.Height / 2))"
}

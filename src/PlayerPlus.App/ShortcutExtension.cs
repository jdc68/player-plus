using System.Windows.Markup;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

[MarkupExtensionReturnType(typeof(string))]
public sealed class ShortcutExtension : MarkupExtension
{
    public ShortcutExtension()
    {
    }

    public ShortcutExtension(Command command) => Command = command;

    [ConstructorArgument("command")]
    public Command Command { get; set; }

    public string? Label { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) => Text(Command, Label);

    internal static string Text(Command command, string? label = null)
    {
        var keys = InputMap.ShortcutFor(command);
        if (label == null) return keys;
        return keys.Length == 0 ? label : $"{label} ({keys})";
    }
}

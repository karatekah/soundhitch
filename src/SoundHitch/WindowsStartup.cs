using Microsoft.Win32;

namespace SoundHitch;

internal sealed class WindowsStartup(string executable,
    string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    internal const string Argument = "--startup";
    private const string ValueName = "SoundHitch";
    private string Command => $"\"{executable}\" {Argument}";

    internal enum Registration { Off, Current, OtherCopy }

    internal Registration Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(keyPath);
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return Registration.Off;
        return StringComparer.OrdinalIgnoreCase.Equals(value as string, Command)
            ? Registration.Current : Registration.OtherCopy;
    }

    internal void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            if (Command.Length > 260 || Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Run the portable SoundHitch executable from a shorter path.");
            using var key = Registry.CurrentUser.CreateSubKey(keyPath);
            key.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        else
        {
            using var key = Registry.CurrentUser.OpenSubKey(keyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

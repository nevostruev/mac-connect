using Microsoft.Win32;

// Names match the existing per-user DWORD values.
internal enum Preference { DisplayScale, ScrollSpeed, SharpenEnabled, SharedClipboard, SkipArdWarning }

internal static class Preferences
{
    const string Path=@"HKEY_CURRENT_USER\Software\MacConnect";

    internal static bool Unavailable(Exception ex) =>
        ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException;

    internal static int? Read(Preference key)
    {
        try { return Registry.GetValue(Path,key.ToString(),null) as int?; }
        catch(Exception ex) when(Unavailable(ex)) { return null; }
    }

    internal static bool Save(Preference key,int value)
    {
        try
        {
            Registry.SetValue(Path,key.ToString(),value,RegistryValueKind.DWord);
            return true;
        }
        catch(Exception ex) when(Unavailable(ex)) { return false; }
    }
}

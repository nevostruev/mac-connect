using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;

internal sealed record SavedWindow(string Key,Size? Size)
{
    const string Path=@"HKEY_CURRENT_USER\Software\MacConnect\WindowSizes";

    internal static string Id(Computer mac,string user,bool adaptive)
    {
        var identity=string.Join('\0',mac.Host.ToUpperInvariant(),mac.Port.ToString(),user,adaptive?"HEVC":"ARD");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    internal static Size? Decode(object? value)
    {
        if(value is not long packed) return null;
        int width=(int)(packed>>32),height=(int)packed;
        return width is >=440 and <=65535 && height is >=100 and <=65535 ? new Size(width,height) : null;
    }

    internal static long Encode(Size size)=>((long)Math.Round(size.Width)<<32)|(uint)Math.Round(size.Height);

    internal static SavedWindow Load(Computer mac,string user,bool adaptive)
    {
        string key=Id(mac,user,adaptive);
        try { return new(key,Decode(Registry.GetValue(Path,key,null))); }
        catch(Exception ex) when(Preferences.Unavailable(ex)) { return new(key,null); }
    }

    internal void Save(Size size)
    {
        long value=Encode(size);
        if(Decode(value)==null || Decode(value)==Size) return;
        try { Registry.SetValue(Path,Key,value,RegistryValueKind.QWord); }
        catch(Exception ex) when(Preferences.Unavailable(ex)) { }
    }
}

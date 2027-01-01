using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

internal record Profile(string Target, Computer Mac, string User, string? Fingerprint=null)
{
    internal bool Matches(Computer other) =>
        Mac.Port==other.Port && StringComparer.OrdinalIgnoreCase.Equals(Mac.Host,other.Host)
        && StringComparer.OrdinalIgnoreCase.Equals(Mac.ServiceHost,other.ServiceHost);
    public override string ToString() => $"{Mac.Name}   ·   {User}   ·   {Mac.Host}:{Mac.Port}";
}

internal static class Vault
{
    const string Prefix="MacConnect/";
    const int Generic=1, LocalMachine=2, NotFound=1168;
    const string Lib="advapi32.dll";

    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Credential
    {
        public int Flags, Type;
        public string Target;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME Written;
        public int Size;
        public IntPtr Blob;
        public int Persist, AttributeCount;
        public IntPtr Attributes, Alias;
        public string User;
    }

    [DllImport(Lib,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredEnumerate(string filter,int flags,out int count,out IntPtr list);
    [DllImport(Lib,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredRead(string target,int type,int flags,out IntPtr entry);
    [DllImport(Lib,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredWrite(ref Credential entry,int flags);
    [DllImport(Lib,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CredDelete(string target,int type,int flags);
    [DllImport(Lib)] static extern void CredFree(IntPtr buffer);

    public static Profile Create(Computer mac,string user) => new(Prefix+Guid.NewGuid().ToString("N"),mac,user);

    static Profile? Decode(Credential entry)
    {
        if(entry.Type!=Generic || !entry.Target.StartsWith(Prefix,StringComparison.Ordinal)
            || !Guid.TryParseExact(entry.Target[Prefix.Length..],"N",out _)) return null;
        return ParseComment(entry.Target,entry.User,entry.Comment);
    }

    internal static Profile? ParseComment(string target,string user,string? comment)
    {
        if(comment==null || string.IsNullOrWhiteSpace(user)) return null;
        bool pinned=comment.StartsWith("v2|",StringComparison.Ordinal);
        // Keep the final display name intact, including any pipe characters.
        var parts=comment.Split('|',pinned ? 6 : 5);
        if(parts.Length!=(pinned ? 6 : 5) || (!pinned && parts[0]!="v1") ||
            !int.TryParse(parts[1],out int port) || port is <1 or >65535) return null;
        if(pinned && !MacConnect.HP.HostTrust.Valid(parts[4])) return null;
        return new(target,new Computer(parts[^1],parts[2],port,parts[3]),user,pinned ? parts[4] : null);
    }

    public static List<Profile> List()
    {
        if(!CredEnumerate(Prefix+"*",0,out int count,out var list))
        {
            int error=Marshal.GetLastWin32Error();
            if(error==NotFound) return [];
            throw new Win32Exception(error);
        }
        try
        {
            List<Profile> profiles=[];
            for(int i=0;i<count;i++)
            {
                var entry=Marshal.PtrToStructure<Credential>(Marshal.ReadIntPtr(list,i*IntPtr.Size));
                if(Decode(entry) is {} profile) profiles.Add(profile);
            }
            return profiles.OrderBy(p=>p.Mac.Name).ThenBy(p=>p.User).ToList();
        }
        finally { CredFree(list); }
    }

    public static byte[] Read(Profile profile)
    {
        if(!CredRead(profile.Target,Generic,0,out var ptr)) throw new Win32Exception();
        try
        {
            var entry=Marshal.PtrToStructure<Credential>(ptr);
            if(Decode(entry)!=profile || entry.Size<=0 || entry.Size%2!=0)
                throw new InvalidOperationException("Saved account changed. Refresh Saved.");
            var data=new byte[entry.Size];
            try
            {
                Marshal.Copy(entry.Blob,data,0,data.Length);
                return Encoding.Convert(Encoding.Unicode,Encoding.UTF8,data);
            }
            finally { CryptographicOperations.ZeroMemory(data); }
        }
        finally { CredFree(ptr); }
    }

    internal static string Comment(Profile profile)
    {
        var mac=profile.Mac;
        if(mac.Host.Contains('|') || mac.ServiceHost.Contains('|') || mac.ToString().Contains('\0') || mac.ServiceHost.Contains('\0'))
            throw new ArgumentException("Invalid computer address.");
        if(profile.Fingerprint is {} pin && !MacConnect.HP.HostTrust.Valid(pin))
            throw new ArgumentException("Invalid Mac fingerprint.");
        string comment=profile.Fingerprint==null
            ? $"v1|{mac.Port}|{mac.Host}|{mac.ServiceHost}|{mac.Name}"
            : $"v2|{mac.Port}|{mac.Host}|{mac.ServiceHost}|{profile.Fingerprint}|{mac.Name}";
        if(comment.Length>255) throw new ArgumentException("The Mac name and address are too long for Credential Manager.");
        return comment;
    }

    static Credential Entry(Profile profile)=>new() { Type=Generic, Persist=LocalMachine, Target=profile.Target,
        User=profile.User, Comment=Comment(profile) };

    public static Profile Pin(Profile original,string fingerprint)
    {
        if(original.Fingerprint!=null) throw new InvalidOperationException("Mac already has a fingerprint.");
        var pinned=original with {Fingerprint=fingerprint};
        var entry=Entry(pinned);
        if(!CredRead(original.Target,Generic,0,out var ptr)) throw new Win32Exception();
        try
        {
            if(Decode(Marshal.PtrToStructure<Credential>(ptr))!=original)
                throw new InvalidOperationException("Saved account changed. Refresh Saved.");
        }
        finally { CredFree(ptr); }
        const int PreserveCredentialBlob=1;
        if(!CredWrite(ref entry,PreserveCredentialBlob)) throw new Win32Exception();
        return pinned;
    }

    public static void Save(Profile profile,byte[] password)
    {
        var entry=Entry(profile);
        var data=Encoding.Convert(Encoding.UTF8,Encoding.Unicode,password);
        var handle=GCHandle.Alloc(data,GCHandleType.Pinned);
        try
        {
            entry.Size=data.Length;
            entry.Blob=handle.AddrOfPinnedObject();
            if(!CredWrite(ref entry,0)) throw new Win32Exception();
        }
        finally { CryptographicOperations.ZeroMemory(data); handle.Free(); }
    }

    public static void Forget(Profile profile)
    {
        if(!CredDelete(profile.Target,Generic,0) && Marshal.GetLastWin32Error()!=NotFound)
            throw new Win32Exception();
    }
}

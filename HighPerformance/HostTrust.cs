using System.Security.Cryptography;

namespace MacConnect.HP;

internal sealed class HostKeyChanged(string expected,string received)
    : Exception("Mac identity changed. Connection blocked before sending your password.")
{
    internal string Expected=>expected;
    internal string Received=>received;
}

internal sealed class HostTrust(string? saved,Func<string,bool> confirm)
{
    internal string? Accepted {get;private set;}

    internal static string Fingerprint(RSA key)=>
        Convert.ToBase64String(SHA256.HashData(key.ExportSubjectPublicKeyInfo())).TrimEnd('=');

    internal static bool Valid(string value)
    {
        Span<byte> bytes=stackalloc byte[32];
        return value.Length==43 && Convert.TryFromBase64String(value+"=",bytes,out int n)
            && n==32 && Convert.ToBase64String(bytes)==value+"=";
    }

    internal void Verify(RSA server)
    {
        string received=Fingerprint(server);
        if(saved!=null && saved!=received) throw new HostKeyChanged(saved,received);
        if(saved==null && !confirm(received))
            throw new OperationCanceledException("Mac trust declined. No password was sent.");
        Accepted=received;
    }
}

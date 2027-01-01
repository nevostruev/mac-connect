using MacConnect.HP;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

static class TrustTests
{
    internal static readonly string Pin=Convert.ToBase64String(new byte[32]).TrimEnd('=');

    static void Check(bool value)
    {
        if(!value) throw new Exception("Host trust check failed.");
    }

    internal static async Task Run()
    {
        var account=Vault.Create(new Computer("Test | Mac","192.0.2.1",5900,"test.local"),"test");
        foreach(var profile in new[]{account,account with {Fingerprint=Pin}})
            Check(Vault.ParseComment(profile.Target,profile.User,Vault.Comment(profile))==profile);
        Check(Vault.ParseComment(account.Target,"test","v2|5900|test|test.local|bad|Mac")==null);
        Check(!HostTrust.Valid(Pin[..42]) && !HostTrust.Valid(Pin+"="));

        using var key=RSA.Create(2048);
        string actual=HostTrust.Fingerprint(key);
        Check(HostTrust.Valid(actual));
        await Exchange(key.ExportSubjectPublicKeyInfo(),actual,null,false);
        await Exchange(key.ExportSubjectPublicKeyInfo(),actual,null,true);
        await Exchange(key.ExportRSAPublicKey(),actual,actual,true);
        await Exchange(key.ExportSubjectPublicKeyInfo(),actual,Pin,false);
        Console.WriteLine("PASS: v1/v2 comments, first use, key continuity, no credentials on rejection or key change");
    }

    // Use only the public-key exchange. Simulate a failed login after a permitted send.
    static async Task Exchange(byte[] der,string actual,string? saved,bool permit)
    {
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using var client=new TcpClient { ReceiveTimeout=3000 };
        await client.ConnectAsync((IPEndPoint)server.LocalEndpoint);
        using var peer=await server.AcceptTcpClientAsync();
        peer.ReceiveTimeout=3000;
        int prompts=0;
        var trust=new HostTrust(saved,pin=>{prompts++; Check(pin==actual); return permit;});
        byte[] password="synthetic"u8.ToArray();
        var login=Task.Run(()=>{
            using var control=new AppleControl(client.GetStream(),trust);
            try { control.Start("test",password,null); throw new Exception("Unexpected success"); }
            catch(OperationCanceledException) when(!permit && saved==null) {}
            catch(HostKeyChanged ex) when(saved==Pin && ex.Expected==Pin && ex.Received==actual) {}
            catch(UnauthorizedAccessException) when(permit) {}
            finally { client.Close(); }
        });
        var stream=peer.GetStream();
        stream.Write("RFB 003.889\n"u8);
        stream.ReadExactly(new byte[12]);
        stream.Write([1,33]);
        stream.ReadExactly(new byte[15]);
        byte[] reply=new byte[10+der.Length];
        WriteInt32BigEndian(reply,6+der.Length);
        WriteInt32BigEndian(reply.AsSpan(6),der.Length);
        der.CopyTo(reply,10);
        stream.Write(reply);
        if(permit)
        {
            byte[] header=new byte[4];
            stream.ReadExactly(header);
            int size=ReadUInt16BigEndian(header.AsSpan(2));
            Check(size>0);
            stream.ReadExactly(new byte[size]);
            stream.Write([0,0,0,1]);
        }
        await login.WaitAsync(TimeSpan.FromSeconds(5));
        Check(stream.ReadByte()==-1 && password.All(b=>b==0));
        Check(prompts==(saved==null ? 1 : 0));
        Check(trust.Accepted==(permit ? actual : null));
    }
}

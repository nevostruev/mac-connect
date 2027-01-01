using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// Apple RFB 3.889, RSA1 login, then the 1103 record channel.
// RSA1 does not certify the host identity. Check continuity on the same socket.
internal sealed class AppleControl(NetworkStream stream,HostTrust trust) : IDisposable
{
    readonly Aes cipher=Aes.Create();
    readonly Aes incoming=Aes.Create();
    readonly object sendLock=new();
    byte[] tx=[],rx=[];
    uint sent,received;
    public int Width,Height;
    public void Dispose() { cipher.Dispose(); incoming.Dispose(); }

    byte[] Read(int n)
    {
        if(n<0 || n>1048576) throw new InvalidDataException("Invalid control message size.");
        byte[] data=new byte[n];
        stream.ReadExactly(data);
        return data;
    }
    int Word()=>ReadUInt16BigEndian(Read(2));
    int Int()=>ReadInt32BigEndian(Read(4));

    void Authenticate(string user,byte[] password)
    {
        if(!Read(12).AsSpan().SequenceEqual("RFB 003.889\n"u8))
            throw new IOException("Apple Screen Sharing 3.889 required.");
        stream.Write("RFB 003.889\n"u8);
        if(!Read(Read(1)[0]).Contains((byte)33)) throw new IOException("Mac did not offer RSA1.");
        stream.Write(Convert.FromHexString("210000000A01005253413100000000"));
        var greeting=Read(Int());
        if(greeting.Length<6 || greeting.Length>8192) throw new InvalidDataException("Invalid server key.");
        var der=greeting.AsSpan(6,ReadInt32BigEndian(greeting.AsSpan(2)));
        using var server=RSA.Create();
        try { server.ImportSubjectPublicKeyInfo(der,out _); }
        catch(CryptographicException){ server.ImportRSAPublicKey(der,out _); }
        if(server.KeySize!=2048) throw new IOException("Unexpected RSA1 key size.");
        trust.Verify(server);
        var fields=RandomNumberGenerator.GetBytes(128);
        cipher.KeySize=128;
        cipher.GenerateKey();
        try
        {
            if(Encoding.UTF8.GetByteCount(user)>63 || password.Length>63) throw new ArgumentException("Account fields must fit in 63 bytes.");
            fields[Encoding.UTF8.GetBytes(user,fields)]=0;
            password.CopyTo(fields,64);
            fields[64+password.Length]=0;
            var secret=cipher.Key;
            try
            {
                byte[] envelope=[1,0,82,83,65,49,0,1,..cipher.EncryptEcb(fields,PaddingMode.None),
                    0,1,..server.Encrypt(secret,RSAEncryptionPadding.Pkcs1)];
                stream.Write([0,0,(byte)(envelope.Length>>8),(byte)envelope.Length,..envelope]);
            }
            finally { CryptographicOperations.ZeroMemory(secret); }
        }
        finally { CryptographicOperations.ZeroMemory(fields); }
        if(Int()!=0 || Int()!=0) throw new UnauthorizedAccessException("Mac rejected the Apple media login.");
    }

    public void Start(string user,byte[] password,DisplayMode? mode)
    {
        try { Authenticate(user,password); }
        finally { CryptographicOperations.ZeroMemory(password); }
        stream.Write([0xc1]);
        Width=Word(); Height=Word();
        Read(16); Read(Int());
        var viewer=new byte[66];
        viewer[0]=33;viewer[3]=62;viewer[5]=1;
        int[] identity=[2,6,1,0,15,3,0];
        for(int i=0;i<identity.Length;i++) WriteInt32BigEndian(viewer.AsSpan(6+i*4),identity[i]);
        foreach(var bit in new[]{0,2,3,20,21,30,31,32,35,81}) viewer[34+bit/8]|=(byte)(128>>(bit%8));
        stream.Write([..viewer,18,0,0,1,0,1,0,1,0,0,0,1]);
        Thread.Sleep(100);
        int[] encodings=[1010,1011,1002,6,16,1104,1100,-223,1101,1105,1107,1109,1110];
        byte[] list=new byte[4+encodings.Length*4];
        list[0]=2;list[3]=(byte)encodings.Length;
        for(int i=0;i<encodings.Length;i++) WriteInt32BigEndian(list.AsSpan(4+4*i),encodings[i]);
        stream.Write(list);
        for(int i=0;i<16;i++)
        {
            int type=Word();
            if(type==74) throw new IOException("Sign in to the console account on the Mac first.");
            if((type>>8)==20) { Read(6); continue; }
            if(type!=0 || Word()!=1) throw new IOException("Unexpected Apple control prelude.");
            Read(8);
            int encoding=Int();
            if(encoding!=1103) { Read(Word()); continue; }
            Read(4);
            var next=cipher.DecryptEcb(Read(32),PaddingMode.None);
            try { InitializeRecords(next); }
            finally { CryptographicOperations.ZeroMemory(next); }
            stream.Write([18,0,0,2,0,1,0,0]);
            Thread.Sleep(200);
            if(mode!=null) Send(mode.Configuration());
            Send(list);
            return;
        }
        throw new IOException("Missing Apple media transport key.");
    }

    internal void InitializeRecords(byte[] material)
    {
        incoming.Key=cipher.Key=material[..16];
        tx=material[16..];
        rx=tx.ToArray();
    }

    static byte[] Digest(uint seq,byte[] plain)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        Span<byte> n=stackalloc byte[4];
        WriteUInt32BigEndian(n,seq);
        hash.AppendData(n);
        hash.AppendData(plain.AsSpan(0,plain.Length-20));
        return hash.GetHashAndReset();
    }

    public void Send(byte[] body)
    {
        lock(sendLock) WriteRecord(stream,body);
    }

    // Apple expects a separate authenticated record for each pointer event.
    // Combine only the final socket write, never the record bodies.
    internal void SendWheelBatch(ReadOnlySpan<byte> batch)
    {
        if(batch.Length is 0 or >1200 || batch.Length%12!=0) throw new InvalidDataException();
        lock(sendLock)
        {
            using var output=new MemoryStream(batch.Length/6*34);
            for(int i=0;i<batch.Length;i+=6) WriteRecord(output,batch.Slice(i,6));
            stream.Write(output.GetBuffer(),0,(int)output.Length);
        }
    }

    void WriteRecord(Stream output,ReadOnlySpan<byte> body)
    {
        if(body.Length>65498) throw new InvalidDataException();
        var plain=RandomNumberGenerator.GetBytes((body.Length+37)&~15);
        try
        {
            WriteUInt16BigEndian(plain,(ushort)body.Length);
            body.CopyTo(plain.AsSpan(2));
            Digest(sent++,plain).CopyTo(plain,plain.Length-20);
            var encrypted=cipher.EncryptCbc(plain,tx,PaddingMode.None);
            tx=encrypted[^16..];
            output.Write([(byte)(encrypted.Length>>8),(byte)encrypted.Length,..encrypted]);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public byte[] Receive()
    {
        var data=Read(Word());
        if(data.Length<32 || data.Length%16!=0) throw new InvalidDataException("Invalid encrypted record length.");
        var plain=incoming.DecryptCbc(data,rx,PaddingMode.None);
        rx=data[^16..];
        if(!CryptographicOperations.FixedTimeEquals(Digest(received++,plain),plain.AsSpan(plain.Length-20)))
            throw new InvalidDataException("Apple record authentication failed.");
        int size=ReadUInt16BigEndian(plain);
        if(size>plain.Length-22) throw new InvalidDataException();
        return plain[2..(size+2)];
    }
}

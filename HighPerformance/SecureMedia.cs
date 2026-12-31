using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// RFC 3711 / 6188 AES-256-CM with 80-bit authentication tags.
// One instance per direction, stream and protocol. Called by one thread.
internal sealed class SecureMedia : IDisposable
{
    readonly Aes aes=Aes.Create();
    readonly byte[] auth,salt;
    readonly byte[] blocks=new byte[8192];
    readonly byte[] mask=new byte[8192];
    long latest=-1;
    ulong seen;
    uint? source;
    uint counter;

    public SecureMedia(byte[] material,bool control=false)
    {
        if(material.Length!=46) throw new ArgumentException("Expected 46 SRTP key bytes");
        aes.Key=material[..32];
        byte[] Derive(int label,int length)
        {
            byte[] nonce=new byte[32];
            material.AsSpan(32).CopyTo(nonce);
            nonce[7]^=(byte)(label+(control ? 3:0));
            nonce.AsSpan(0,16).CopyTo(nonce.AsSpan(16));
            nonce[31]=1;
            return aes.EncryptEcb(nonce,PaddingMode.None)[..length];
        }
        auth=Derive(1,20);
        salt=Derive(2,14);
        aes.Key=Derive(0,32);
    }

    void Crypt(Span<byte> bytes,uint id,long number)
    {
        if(bytes.Length>blocks.Length) throw new ArgumentException();
        int size=(bytes.Length+15)&~15;
        if(size==0) return;
        var iv=blocks.AsSpan(0,16);
        iv.Clear();
        WriteUInt32BigEndian(iv[4..],id);
        WriteUInt64BigEndian(iv[8..],(ulong)number<<16);
        for(int i=0;i<14;i++) iv[i]^=salt[i];
        for(int pos=16;pos<size;pos+=16)
        {
            iv.CopyTo(blocks.AsSpan(pos));
            WriteUInt16BigEndian(blocks.AsSpan(pos+14),(ushort)(pos>>4));
        }
        aes.EncryptEcb(blocks.AsSpan(0,size),mask,PaddingMode.None);
        for(int i=0;i<bytes.Length;i++) bytes[i]^=mask[i];
    }

    void Tag(Span<byte> data,Span<byte> result)
    {
        Span<byte> hash=stackalloc byte[20];
        HMACSHA1.HashData(auth,data,hash);
        hash[..10].CopyTo(result);
    }

    public byte[] ProtectReport(byte[] report)
    {
        byte[] data=[..report,..new byte[14]];
        uint n=++counter;
        Crypt(data.AsSpan(8,report.Length-8),ReadUInt32BigEndian(data.AsSpan(4)),n);
        WriteUInt32BigEndian(data.AsSpan(report.Length),n|0x80000000);
        Tag(data.AsSpan(0,report.Length+4),data.AsSpan(report.Length+4));
        return data;
    }

    public byte[] ProtectRtp(byte[] rtp,uint cycle=0)
    {
        byte[] data=[..rtp,..new byte[10]];
        long n=((long)cycle<<16)|ReadUInt16BigEndian(data.AsSpan(2));
        Crypt(data.AsSpan(12,rtp.Length-12),ReadUInt32BigEndian(data.AsSpan(8)),n);
        WriteUInt32BigEndian(data.AsSpan(rtp.Length),cycle);
        Tag(data.AsSpan(0,rtp.Length+4),data.AsSpan(rtp.Length));
        return data;
    }

    public int Open(Span<byte> packet,out long index)
    {
        index=-1;
        if(packet.Length is <23 or >8192 || packet[0]>>6!=2) return 0;
        uint id=ReadUInt32BigEndian(packet[8..]);
        if(source!=null && id!=source) return 0;
        int seq=ReadUInt16BigEndian(packet[2..]);
        long n=latest<0 ? seq : latest+unchecked((short)(seq-latest));
        if(n<0 || latest-n>=64 || (n<=latest && (seen&(1UL<<(int)(latest-n)))!=0)) return 0;
        var body=packet[..^10];
        Span<byte> supplied=stackalloc byte[10];
        packet[^10..].CopyTo(supplied);
        WriteUInt32BigEndian(packet[^10..],(uint)(n>>16));
        Span<byte> computed=stackalloc byte[10];
        Tag(packet[..^6],computed);
        if(!CryptographicOperations.FixedTimeEquals(supplied,computed)) return 0;
        source=id;
        if(n>latest)
        {
            seen=n-latest>=64 ? 1 : (seen<<(int)(n-latest))|1;
            latest=n;
        }
        else seen|=1UL<<(int)(latest-n);
        int offset=12+4*(packet[0]&15);
        if((packet[0]&16)!=0)
        {
            if(offset+4>body.Length) return 0;
            offset+=4+4*ReadUInt16BigEndian(body[(offset+2)..]);
        }
        if(offset>=body.Length) return 0;
        Crypt(body[offset..],id,n);
        index=n;
        return offset;
    }

    public void Dispose()
    {
        aes.Dispose();
        CryptographicOperations.ZeroMemory(auth);
        CryptographicOperations.ZeroMemory(salt);
        CryptographicOperations.ZeroMemory(mask);
    }
}

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

internal sealed class MediaOffer : IDisposable
{
    public readonly byte[] AudioOut=RandomNumberGenerator.GetBytes(46);
    public readonly byte[] VideoOut=RandomNumberGenerator.GetBytes(46);
    public readonly byte[] VideoIn=RandomNumberGenerator.GetBytes(46);
    public readonly uint VideoId=ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));
    public readonly uint AudioId=ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(AudioOut);
        CryptographicOperations.ZeroMemory(VideoIn);
        CryptographicOperations.ZeroMemory(VideoOut);
    }

    // Only wire types 0 and 2 are needed for AVConference offers.
    sealed class Fields : MemoryStream
    {
        void Var(ulong n)
        {
            while(n>127) { WriteByte((byte)(n|128)); n>>=7; }
            WriteByte((byte)n);
        }
        public Fields V(int key,ulong value){ Var((ulong)key<<3); Var(value); return this; }
        public Fields Bytes(int key,byte[] data)
        {
            Var((ulong)(key<<3|2)); Var((ulong)data.Length); Write(data); return this;
        }
        public Fields Text(int key,string text)=>Bytes(key,Encoding.ASCII.GetBytes(text));
        public Fields Nested(int key,Fields value)=>Bytes(key,value.ToArray());
    }

    // Flat binary property list. Each entry is an ASCII key and data, string or integer.
    static byte[] Plist(params (string key,object value)[] items)
    {
        using var output=new MemoryStream();
        output.Write("bplist00"u8);
        List<int> offsets=[];
        void Word(int n){ output.WriteByte((byte)(n>>8)); output.WriteByte((byte)n); }
        void Add(object value)
        {
            offsets.Add((int)output.Position);
            if(value is int number){ output.Write([0x10,(byte)number]);return; }
            byte[] bytes=value as byte[] ?? Encoding.ASCII.GetBytes((string)value);
            int tag=value is byte[] ? 64 : 80;
            output.WriteByte((byte)(tag+Math.Min(15,bytes.Length)));
            if(bytes.Length>=15){output.WriteByte(0x11); Word(bytes.Length);}
            output.Write(bytes);
        }
        offsets.Add(8);
        output.WriteByte((byte)(0xd0+items.Length));
        for(int i=1;i<=items.Length*2;i++) output.WriteByte((byte)i);
        foreach(var item in items) Add(item.key);
        foreach(var item in items) Add(item.value);
        int table=(int)output.Position;
        foreach(int offset in offsets) Word(offset);
        byte[] trailer=new byte[32];
        trailer[6]=2; trailer[7]=1; trailer[15]=(byte)offsets.Count;
        WriteInt32BigEndian(trailer.AsSpan(28),table);
        output.Write(trailer);
        return output.ToArray();
    }

    byte[] Description(bool video)
    {
        var info=new Fields().V(1,1).V(2,1);
        if(video)
        {
            var payload=new Fields().V(1,100);
            for(uint operation=1;operation<=2;operation++)
                payload.Nested(2,new Fields().V(1,1).V(2,operation).V(3,50115).V(4,0));
            payload.Text(3,"FLS;LF:-1;POS:5;EOD:1;HTS:2;RR:3;POSE:4;AR:16/9,5/8;XR:16/9,5/8;").V(4,14);
            // Single-picture HEVC: one timestamp, one complete desktop.
            info.Nested(5,new Fields().V(1,VideoId).V(2,0).Nested(3,payload)
                .V(6,1).V(7,0).V(8,24).V(9,1).V(12,1));
        }
        else info.Nested(3,new Fields().V(1,AudioId).V(2,0).V(3,0).V(4,1000).V(5,0).V(6,0));
        info.Text(6,"MacConnect").V(8,0);
        for(int bit=0;bit<=18;bit++)
            info.Nested(9,new Fields().V(1,bit<12 ? 1u<<bit : 0).V(2,60000000).V(3,bit>=12 ? 1u<<bit : 0));
        info.V(13,(ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()*1000000).V(14,2).V(16,0).V(18,1);
        var endpoint=new Fields().V(1,0).V(2,1).Text(3,"Windows-x64").Text(4,"1.0").Text(5,"11");
        using var compressed=new MemoryStream();
        using(var zip=new ZLibStream(compressed,CompressionLevel.Optimal,true)) zip.Write(info.ToArray());
        return Plist(("avcMediaStreamNegotiatorMediaBlob",compressed.ToArray()),
            ("avcMediaStreamNegotiatorMode",video?7:8),
            ("avcMediaStreamOptionCallID",Guid.NewGuid().ToString().ToUpperInvariant()),
            ("avcMediaStreamOptionRemoteEndpointInfo",endpoint.ToArray()));
    }

    public byte[] Build()
    {
        var audio=Description(false);
        var video=Description(true);
        byte[] packet=[..new byte[20],..Guid.NewGuid().ToByteArray(true),..AudioOut,
            ..RandomNumberGenerator.GetBytes(46),..audio,..VideoOut,..VideoIn,..video];
        packet[0]=28; packet[5]=3; packet[9]=7;
        WriteUInt16BigEndian(packet.AsSpan(2),(ushort)(packet.Length-4));
        WriteUInt16BigEndian(packet.AsSpan(10),(ushort)audio.Length);
        WriteUInt16BigEndian(packet.AsSpan(12),(ushort)video.Length);
        return packet;
    }
}

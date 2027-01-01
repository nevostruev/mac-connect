using System.IO;
using System.IO.Compression;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// Apple Screen Sharing packed pasteboard, carried inside the control stream.
internal sealed class AppleClipboard
{
    const int Limit=4*1024*1024;
    static readonly UTF8Encoding Utf8=new(false,true);
    static ReadOnlySpan<byte> TextType=>"public.utf8-plain-text"u8;
    internal static byte[] Subscribe(bool enabled)=>[21,0,0,(byte)(enabled?1:2),0,0,0,0];
    internal static byte[] Request(uint id)
    {
        byte[] packet=[11,0,0,0,0,0,0,0];
        WriteUInt32BigEndian(packet.AsSpan(4),id);
        return packet;
    }

    internal static byte[]? Pack(string text)
    {
        if(text.Length is 0 or >Limit || text.Contains('\0')) return null;
        text=text.ReplaceLineEndings("\n");
        int n=Encoding.UTF8.GetByteCount(text);
        int size=20+TextType.Length+n;
        if(size>Limit) return null;
        var item=new byte[size];
        WriteInt32BigEndian(item,1);
        WriteInt32BigEndian(item.AsSpan(4),TextType.Length);
        TextType.CopyTo(item.AsSpan(8));
        // Zero flags and zero type tags precede the flavor data.
        WriteInt32BigEndian(item.AsSpan(16+TextType.Length),n);
        Encoding.UTF8.GetBytes(text,item.AsSpan(size-n));
        using var output=new MemoryStream();
        output.Position=16;
        using var zip=new ZLibStream(output,CompressionLevel.Fastest,true);
        zip.Write(item);
        zip.Flush(); // Apple's upload ends at Z_SYNC_FLUSH.
        if(output.Length>65498) return null; // One AppleControl.Send record.
        var packet=output.ToArray();
        packet[0]=31;
        WriteInt32BigEndian(packet.AsSpan(8),size);
        WriteInt32BigEndian(packet.AsSpan(12),packet.Length-16);
        return packet;
    }

    static int Number(ref ReadOnlySpan<byte> data)
    {
        if(data.Length<4) throw new InvalidDataException();
        int value=ReadInt32BigEndian(data);
        data=data[4..];
        if(value<0) throw new InvalidDataException();
        return value;
    }

    static ReadOnlySpan<byte> Field(ref ReadOnlySpan<byte> data)
    {
        int n=Number(ref data);
        if(n>data.Length) throw new InvalidDataException();
        var field=data[..n];
        data=data[n..];
        return field;
    }

    static string? Decode(byte[] compressed,int size)
    {
        try
        {
            using var zip=new ZLibStream(new MemoryStream(compressed),CompressionMode.Decompress);
            var bytes=new byte[size];
            zip.ReadExactly(bytes);
            if(zip.ReadByte()!=-1) return null;
            ReadOnlySpan<byte> data=bytes;
            var result=new List<string>();
            while(!data.IsEmpty)
            {
                int count=Number(ref data);
                if(count>4096 || result.Count>=4096) return null;
                string? text=null;
                for(int i=0;i<count;i++)
                {
                    var type=Field(ref data);
                    bool utf8=type.SequenceEqual(TextType);
                    Number(ref data);
                    int tags=Number(ref data);
                    if(tags>4096) return null;
                    for(int j=0;j<tags;j++)
                    {
                        Field(ref data);
                        utf8|=Field(ref data).SequenceEqual("text/plain"u8);
                    }
                    var value=Field(ref data);
                    if(utf8) text=Utf8.GetString(value);
                    else if(text==null && type.SequenceEqual("public.utf16-plain-text"u8) && value.Length>=2)
                    {
                        bool big=value.StartsWith(new byte[]{0xfe,0xff});
                        if(big || value.StartsWith(new byte[]{0xff,0xfe})) value=value[2..];
                        text=new UnicodeEncoding(big,false,true).GetString(value);
                    }
                }
                if(!string.IsNullOrEmpty(text) && !text.Contains('\0')) result.Add(text);
            }
            return result.Count==0 ? null : string.Join("\r\n",result).ReplaceLineEndings("\r\n");
        }
        catch(Exception e) when(e is IOException or InvalidDataException or DecoderFallbackException) { return null; }
    }

    // A packed reply can span encrypted records. Drain large image replies
    // without allocating their advertised size or blocking the video loop.
    readonly byte[] header=new byte[16];
    int used,remaining,size;
    byte[]? payload;
    uint id;
    internal volatile uint Pending;
    internal Action? Changed;
    internal Action<uint,string>? Received;

    internal ReadOnlySpan<byte> Consume(ReadOnlySpan<byte> data)
    {
        while(!data.IsEmpty)
        {
            if(used==0 && data[0] is not (20 or 31)) break;
            if(used<16)
            {
                int target=(used==0 ? data[0] : header[0])==20 ? 4 : 16;
                int take=Math.Min(target-used,data.Length);
                data[..take].CopyTo(header.AsSpan(used));
                used+=take;
                data=data[take..];
                if(used<target) break;
                used=16;
                if(header[0]==20)
                {
                    remaining=ReadUInt16BigEndian(header.AsSpan(2));
                    payload=remaining>=4 ? new byte[4] : null;
                }
                else
                {
                    id=ReadUInt32BigEndian(header.AsSpan(4));
                    size=ReadInt32BigEndian(header.AsSpan(8));
                    remaining=ReadInt32BigEndian(header.AsSpan(12));
                    if(remaining is <0 or >536870912) throw new InvalidDataException("Invalid pasteboard length.");
                    payload=id!=0 && id==Pending && size is >0 and <=Limit && remaining is >0 and <=Limit
                        ? new byte[remaining] : null;
                }
            }
            int n=Math.Min(remaining,data.Length);
            if(payload!=null)
            {
                int offset=(header[0]==20 ? ReadUInt16BigEndian(header.AsSpan(2)) : payload.Length)-remaining;
                if(offset<payload.Length) data[..Math.Min(n,payload.Length-offset)].CopyTo(payload.AsSpan(offset));
            }
            remaining-=n;
            data=data[n..];
            if(remaining!=0) break;
            used=0;
            if(header[0]==20)
            {
                if(payload is [0,1,0,2]) Changed?.Invoke();
            }
            else if(payload!=null && id==Pending && Decode(payload,size) is {} text) Received?.Invoke(id,text);
            payload=null;
        }
        return data;
    }
}

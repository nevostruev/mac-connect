using System.IO;
using System.IO.Compression;
using System.Windows.Input;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// Apple CursorImage (1104). A zero-length payload selects a session-local ID.
// Keep the inflater alive for senders that sync-flush between images.
internal sealed class AppleCursor(Action<uint,byte[]?> changed) : IDisposable
{
    readonly MemoryStream input=new();
    ZLibStream? inflater;

    public void Dispose()
    {
        inflater?.Dispose();
        input.Dispose();
    }

    // Returns true if the server changed layout and needs another full request.
    public bool Update(ReadOnlySpan<byte> message)
    {
        if(message.Length<4 || message[0]!=0) return false;
        bool layout=false;
        int count=ReadUInt16BigEndian(message[2..]);
        var r=message[4..];
        for(int i=0;i<count && r.Length>=12;i++)
        {
            int encoding=ReadInt32BigEndian(r[8..]);
            if(encoding==1104)
            {
                if(r.Length<20) break;
                uint id=ReadUInt32BigEndian(r[12..]);
                int size=ReadInt32BigEndian(r[16..]);
                if(size<0 || size>r.Length-20) break;
                if(size==0) changed(id,null);
                else
                {
                    var image=Decode(r[..12],r.Slice(20,size));
                    if(image!=null) changed(id,image);
                }
                r=r[(20+size)..];
            }
            else if(encoding is 1105 or 1107 or 1109 or 1110)
            {
                if(r.Length<14) break;
                int length=14+ReadUInt16BigEndian(r[12..]);
                if(length>r.Length) break;
                layout|=encoding==1105;
                r=r[length..];
            }
            else break;
        }
        return layout;
    }

    byte[]? Decode(ReadOnlySpan<byte> header,ReadOnlySpan<byte> compressed)
    {
        int x=ReadUInt16BigEndian(header),y=ReadUInt16BigEndian(header[2..]);
        int w=ReadUInt16BigEndian(header[4..]),h=ReadUInt16BigEndian(header[6..]);
        if(w>256 || h>256 || x>=w || y>=h) return null;
        int count=w*h;
        byte[] data=new byte[5*count];
        input.SetLength(0);
        input.Write(compressed);
        input.Position=0;
        if(compressed.Length>=2 && compressed[0]==0x78 && ReadUInt16BigEndian(compressed)%31==0)
        {
            inflater?.Dispose();
            inflater=new ZLibStream(input,CompressionMode.Decompress,true);
        }
        if(inflater==null) return null;
        try { inflater.ReadExactly(data); }
        catch(Exception ex) when(ex is InvalidDataException or IOException)
        {
            inflater.Dispose();
            inflater=null;
            return null;
        }

        // Construct a single-image Windows CUR with a bottom-up 32-bit DIB
        // and DWORD-aligned transparency mask. Zero encodes dimension 256.
        int stride=((w+31)/32)*4;
        using var file=new MemoryStream();
        using var writer=new BinaryWriter(file);
        writer.Write(new byte[]{0,0,2,0,1,0,(byte)w,(byte)h,0,0});
        writer.Write((ushort)x);
        writer.Write((ushort)y);
        writer.Write(40+4*count+stride*h);
        writer.Write(22);
        writer.Write(40);
        writer.Write(w);
        writer.Write(h*2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(new byte[24]);
        byte[] mask=new byte[stride*h];
        bool visible=false;
        for(int row=0;row<h;row++)
        {
            int start=(h-1-row)*w;
            for(int col=0;col<w;col++)
            {
                int pixel=start+col;
                byte alpha=data[4*count+pixel];
                data[4*pixel+3]=alpha;
                if(alpha==0) mask[row*stride+col/8]|=(byte)(128>>(col%8));
                else visible=true;
            }
            writer.Write(data,start*4,w*4);
        }
        writer.Write(mask);
        return visible ? file.ToArray() : null;
    }
}

// Confined to the WPF dispatcher. Never change the system-wide cursor.
internal sealed class CursorCache : IDisposable
{
    readonly Dictionary<uint,Cursor> cache=new();
    public Cursor? Select(uint id,byte[]? image)
    {
        if(image==null) return cache.GetValueOrDefault(id);
        using var stream=new MemoryStream(image);
        Cursor cursor;
        try { cursor=new Cursor(stream,true); }
        catch(Exception ex) when(ex is ArgumentException or IOException or System.ComponentModel.Win32Exception)
        { return null; }
        if(cache.Remove(id,out var previous)) previous.Dispose();
        if(cache.Count>=128)
        {
            var oldest=cache.First();
            cache.Remove(oldest.Key);
            oldest.Value.Dispose();
        }
        return cache[id]=cursor;
    }

    public void Dispose()
    {
        foreach(var cursor in cache.Values) cursor.Dispose();
        cache.Clear();
    }
}

using MacConnect.HP;
using System.IO;
using System.IO.Compression;
using static System.Buffers.Binary.BinaryPrimitives;

static class CursorTests
{
    static void Check(bool value)
    {
        if(!value) throw new InvalidDataException("Cursor test failed.");
    }

    static byte[] Message(uint id,byte[] payload)
    {
        byte[] packet=[0,0,0,1,..new byte[20],..payload];
        if(payload.Length>0)
        {
            packet[5]=3;
            packet[7]=9;
            packet[9]=32;
            packet[11]=32;
        }
        WriteInt32BigEndian(packet.AsSpan(12),1104);
        WriteUInt32BigEndian(packet.AsSpan(16),id);
        WriteInt32BigEndian(packet.AsSpan(20),payload.Length);
        return packet;
    }

    public static void Run()
    {
        byte[] raw=new byte[32*32*5];
        raw[0]=23;
        raw[4096]=255;
        raw[4097]=127;
        using var compressed=new MemoryStream();
        using var zlib=new ZLibStream(compressed,CompressionLevel.SmallestSize,true);
        zlib.Write(raw);
        zlib.Flush();
        int split=(int)compressed.Length;
        byte[] store=Message(1000,compressed.ToArray());
        zlib.Write(raw);
        zlib.Flush();
        byte[] second=Message(1001,compressed.ToArray()[split..]);
        using var cache=new CursorCache();
        System.Windows.Input.Cursor? selected=null;
        int changes=0;
        using var decoder=new AppleCursor((id,image)=>{
            changes++;
            if(image!=null)
            {
                Check(ReadUInt16LittleEndian(image.AsSpan(10))==3 && ReadUInt16LittleEndian(image.AsSpan(12))==9);
                int top=62+31*128;
                Check(image[top]==23 && image[top+3]==255 && image[top+7]==127);
                Check(image[62+4096+31*4]==63);
            }
            selected=cache.Select(id,image);
        });
        decoder.Update(store);
        var first=selected;
        Check(first!=null);
        decoder.Update(second);
        Check(selected!=null && selected!=first);
        byte[] select=Message(1000,[]);
        Check(decoder.Update([0,0,0,2,0,0,0,0,0,0,0,0,0,0,4,81,0,0,..select.AsSpan(4)]));
        Check(selected==first);
        decoder.Update(store[..^1]);
        decoder.Update(Message(77,[120,218,255,255]));
        Check(changes==3);
        decoder.Update(Message(999,[]));
        Check(selected==null);
        decoder.Update(store);
        Check(selected!=null && selected!=first);
        cache.Dispose();
        Check(cache.Select(1000,null)==null);
        Console.WriteLine("PASS: Mac cursor hotspot, BGRA/alpha, Windows cursor creation, streaming zlib, layout, cache and cleanup");
    }
}

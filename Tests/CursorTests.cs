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
        // Two opposing arrowheads, with a transparent gap at the hotspot.
        foreach(int axis in Enumerable.Range(0,4))
        {
            double cos=Math.Cos(axis*Math.PI/4),sin=Math.Sin(axis*Math.PI/4);
            byte[] shape=new byte[24*24*5];
            for(int y=-12;y<12;y++)
            for(int x=-12;x<12;x++)
            {
                double u=Math.Abs(x*cos+y*sin),v=Math.Abs(y*cos-x*sin);
                if(u>=2 && u+1.6*v<=10.5) shape[24*24*4+(y+12)*24+x+12]=255;
            }
            Check(ResizeCursor.Direction(shape,24,24,12,12)==axis);
            Check(!AppleCursor.IsTextPointer(shape,24,24,12,12));
            Check(ResizeCursor.Direction(shape,24,24,2,2)==-1);
            var rendered=ResizeCursor.Draw(axis,48);
            Check(rendered[48*48*4+24*48+24]==0);
            Check(rendered.Skip(48*48*4).Any(a=>a is >0 and <255));
            for(int i=0;i<48*48;i++)
                if(rendered[4*48*48+i]>0)
                    Check(Math.Abs(i%48-24)<=15 && Math.Abs(i/48-24)<=15);
        }
        byte[] beam=new byte[24*24*5];
        for(int y=2;y<=22;y++) beam[24*24*4+y*24+12]=255;
        Check(ResizeCursor.Direction(beam,24,24,12,12)==-1);
        Check(!AppleCursor.IsTextPointer(beam,24,24,12,12));
        foreach(int row in new[]{2,22})
            beam.AsSpan(24*24*4+row*24+9,7).Fill(255);
        Check(AppleCursor.IsTextPointer(beam,24,24,12,12));
        Check(!AppleCursor.IsTextPointer(beam,24,24,1,1));
        Console.WriteLine("PASS: compact horizontal, vertical and diagonal resize cursors, off-center and text cursor fallback");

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
        // Transparent blue beside opaque red must never produce a blue fringe.
        byte[] edge=[0,0,255,0,255,0,0,0,255,0];
        var smooth=AppleCursor.Resample(edge,2,1,4,1);
        Check(smooth[16]==255 && smooth[17] is >127 and <255 && smooth[18] is >0 and <128 && smooth[19]==0);
        Check(smooth[4]==0 && smooth[6]==255 && smooth[8]==0 && smooth[10]==255);
        var small=AppleCursor.Resample(edge,2,1,1,1);
        Check(small[4] is 127 or 128 && small[0]==0 && small[2]==255);

        using var cache=new CursorCache();
        using var textPayload=new MemoryStream();
        using(var encoder=new ZLibStream(textPayload,CompressionLevel.Optimal,true)) encoder.Write(beam);
        var textMessage=Message(42,textPayload.ToArray());
        textMessage[5]=textMessage[7]=12;
        textMessage[9]=textMessage[11]=24;
        System.Windows.Input.Cursor? textCursor=null;
        using var textDecoder=new AppleCursor((id,image)=>textCursor=cache.Select(id,image),48);
        textDecoder.Update(textMessage);
        Check(textCursor==System.Windows.Input.Cursors.IBeam);
        textCursor=null;
        textDecoder.Update(Message(42,[]));
        Check(textCursor==System.Windows.Input.Cursors.IBeam);
        Console.WriteLine("PASS: native I-beam from compressed cursor and cached selection");
        byte[]? scaled=null;
        using var scaledDecoder=new AppleCursor((_,image)=>scaled=image,48);
        scaledDecoder.Update(store);
        Check(scaled!=null && scaled[6]==48 && scaled[7]==48);
        Check(ReadUInt16LittleEndian(scaled.AsSpan(10))==5 && ReadUInt16LittleEndian(scaled.AsSpan(12))==14);
        Check(cache.Select(55,scaled)!=null);
        Console.WriteLine("PASS: antialiased cursor scaling, transparency and scaled hotspot");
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

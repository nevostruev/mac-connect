using System.IO;
using System.IO.Compression;
using static System.Buffers.Binary.BinaryPrimitives;

static class DecoderTests
{
    public static void Run()
    {
        byte[] Update(int kind,int w,int h,byte[] payload,int x=0,int y=0) =>
            [0,0,0,1,0,(byte)x,0,(byte)y,0,(byte)w,0,(byte)h,0,0,0,(byte)kind,..payload];
        var frame=new FrameBuffer(32,16);
        void Check(bool pass) { if(!pass) throw new Exception("Decoder mismatch"); }
        void Feed(byte[] data,int count=1)
        {
            using var decoder=new RfbDecoder(new MemoryStream(data),frame);
            for(int i=0;i<count;i++) decoder.Update();
        }
        void Reject(byte[] bad)
        {
            try { Feed(bad); throw new Exception("Invalid rectangle accepted"); }
            catch(InvalidDataException) {}
        }
        Feed(Update(5,17,2,[14,1,0,0,0,2,0,0,0,1,0x10,0x11,0]));
        Check(frame.Pixel(0,0)==1 && frame.Pixel(2,1)==2 && frame.Pixel(16,1)==1);
        Feed(Update(5,2,1,[26,3,0,0,0,1,4,0,0,0,16,0]));
        Check(frame.Pixel(0,0)==3 && frame.Pixel(1,0)==4);
        Feed(Update(1,2,2,[0,0,0,0],1,1));
        Check(frame.Pixel(1,1)==3 && frame.Pixel(2,1)==4 && frame.Pixel(2,2)==2);
        Reject(Update(1,2,2,[0,31,0,0]));
        Reject(Update(5,1,1,[14,0,0,0,0,1,0,0,0,1,0,1]));

        using var compressed=new MemoryStream();
        using var zip=new ZLibStream(compressed,CompressionLevel.Fastest,true);
        byte[] Z(byte[] plain)
        {
            int start=(int)compressed.Length;
            zip.Write(plain);
            zip.Flush();
            int size=(int)compressed.Length-start;
            var payload=new byte[size+4];
            WriteInt32BigEndian(payload,size);
            compressed.GetBuffer().AsSpan(start,size).CopyTo(payload.AsSpan(4));
            return Update(16,3,2,payload);
        }
        var data=new MemoryStream();
        foreach(var tile in new byte[][]{
            [1,1,2,3], [2,1,0,0,2,0,0,0x40,0xa0], [128,3,0,0,5],
            [130,4,0,0,5,0,0,0,129,4], [0,1,0,0,2,0,0,3,0,0,4,0,0,5,0,0,6,0,0]})
            data.Write(Z(tile));
        data.Write(Z([128,0,0,0,6]));
        data.Position=0;
        using var reader=new RfbDecoder(data,frame);
        int requests=0;
        reader.RequestNext=incremental=>{ Check(incremental); requests++; };
        foreach(var expected in new[]{0x30201,2,3,5,6})
        {
            reader.Update();
            Check(frame.Pixel(2,1)==expected);
        }
        Check(requests==5);
        try { reader.Update(); throw new Exception("Overlong run accepted"); }
        catch(InvalidDataException) {}
        Check(frame.Pixel(2,1)==6);
        using var resized=new RfbDecoder(new MemoryStream([0,0,0,1,0,0,0,0,5,0,2,208,255,255,255,33]),frame);
        bool changed=false;
        resized.LayoutChanged=(w,h,next,screen,error)=>changed=w==1280 && h==720 && next.Width==w && screen==null;
        resized.Update();
        Check(changed && resized.Resized);
        Console.WriteLine("PASS: resize, Hextile, overlapping CopyRect, persistent ZRLE and invalid tiles");
    }
}

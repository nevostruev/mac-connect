using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

internal record RemoteScreen(int Id,int Flags);

// Only the background receive loop uses this reader. Never hold a framebuffer
// lock while waiting for bytes, including during decompression.
internal sealed class RfbDecoder(Stream input,FrameBuffer frame) : IDisposable
{
    readonly int[] scratch=ArrayPool<int>.Shared.Rent(65536);
    readonly int[] palette=new int[127];
    readonly byte[] header=new byte[12];
    readonly byte[] buffer=new byte[16384];
    int index,end;
    long waiting;
    Chunk? chunk;
    BufferedStream? inflated;

    public void Dispose()
    {
        inflated?.Dispose();
        ArrayPool<int>.Shared.Return(scratch,clearArray:true);
    }

    int Receive(Span<byte> bytes)
    {
        long start=Stopwatch.GetTimestamp();
        int n=input.Read(bytes);
        waiting+=Stopwatch.GetTimestamp()-start;
        if(n==0) throw new EndOfStreamException();
        frame.Received(n);
        return n;
    }

    void Read(Span<byte> data)
    {
        while(!data.IsEmpty)
        {
            if(index==end)
            {
                if(data.Length>=buffer.Length)
                {
                    data=data[Receive(data)..];
                    continue;
                }
                index=0;
                end=Receive(buffer);
            }
            int n=Math.Min(end-index,data.Length);
            buffer.AsSpan(index,n).CopyTo(data);
            index+=n;
            data=data[n..];
        }
    }

    int Byte()
    {
        if(index==end) { index=0; end=Receive(buffer); }
        return buffer[index++];
    }

    int Word()=>Byte()<<8 | Byte();
    int Length()
    {
        Read(header.AsSpan(0,4));
        return ReadInt32BigEndian(header);
    }

    internal bool Resized {get; private set;}
    internal Action<bool>? RequestNext {get;set;}
    internal Action<int,int,FrameBuffer,RemoteScreen?,int>? LayoutChanged;
    RemoteScreen? screen;

    void Layout(int kind,int reason,int status,int w,int h)
    {
        RemoteScreen? first=null;
        if(kind==-308)
        {
            int n=Byte();
            Byte(); Word();
            for(int i=0;i<n;i++)
            {
                int id=Length();
                Word(); Word(); Word(); Word();
                int flags=Length();
                if(n==1) first=new(id,flags);
            }
            if(reason==1 && status!=0)
            {
                LayoutChanged?.Invoke(frame.Width,frame.Height,frame,screen,status);
                return;
            }
        }
        if((long)w*h is 0 or >33554432) throw Invalid();
        if(w!=frame.Width || h!=frame.Height)
        {
            frame=new FrameBuffer(w,h);
            Resized=true;
        }
        screen=first;
        LayoutChanged?.Invoke(w,h,frame,screen,0);
    }

    public void Update()
    {
        Resized=false;
        while(true)
        {
            int message=Byte();
            if(message==0) break;
            if(message==2) continue;
            if(message!=3) throw new InvalidDataException("Unexpected server message.");
            Read(header.AsSpan(0,3));
            int length=Length();
            if(length is <0 or >4194304) throw new InvalidDataException("Invalid clipboard size.");
            while(length>0)
            {
                var part=MemoryMarshal.AsBytes(scratch.AsSpan())[..Math.Min(length,scratch.Length*4)];
                Read(part);
                length-=part.Length;
            }
        }
        Byte();
        int count=Word();
        bool requested=false;
        for(int i=0;i<count;i++)
        {
            int x=Word(),y=Word(),w=Word(),h=Word(),kind=Length();
            if(kind is -308 or -223)
            {
                Layout(kind,x,y,w,h);
                continue;
            }
            frame.Check(x,y,w,h);
            // One request ahead. Do not wait for the pixels or the UI to
            // finish before letting the server prepare another update.
            // Large raw transfers ran faster without overlap in the loopback test.
            if(i==0 && (kind!=0 || w*h<=65536))
            {
                RequestNext?.Invoke(true);
                requested=true;
            }
            long start=Stopwatch.GetTimestamp();
            waiting=0;
            string name;
            switch(kind)
            {
                case 0: name="Raw"; Raw(x,y,w,h); break;
                case 1: name="CopyRect"; frame.Copy(x,y,w,h,Word(),Word()); break;
                case 5: name="Hextile"; Hextile(x,y,w,h); break;
                case 16: name="ZRLE"; Zrle(x,y,w,h); break;
                default: throw new InvalidDataException($"Unsupported encoding {kind}.");
            }
            frame.Decoded(name,Stopwatch.GetTimestamp()-start-waiting);
        }
        frame.Updated();
        if(Resized || !requested) RequestNext?.Invoke(!Resized);
    }

    void Raw(int x,int y,int w,int h)
    {
        int rows=scratch.Length/w;
        for(int i=0;i<h;i+=rows)
        {
            int n=Math.Min(rows,h-i);
            Read(MemoryMarshal.AsBytes(scratch.AsSpan(0,n*w)));
            frame.Put(x,y+i,w,n,scratch);
        }
    }

    int Colour()=>Byte() | Byte()<<8 | Byte()<<16 | Byte()<<24;
    static InvalidDataException Invalid()=>new("Invalid compressed screen tile.");

    void Hextile(int x,int y,int w,int h)
    {
        int? bg=null,fg=null;
        for(int j=0;j<h;j+=16)
        for(int i=0;i<w;i+=16)
        {
            int tw=Math.Min(16,w-i),th=Math.Min(16,h-j);
            int flags=Byte();
            if((flags&1)!=0) { Raw(x+i,y+j,tw,th); continue; }
            if((flags&2)!=0) bg=Colour();
            if((flags&4)!=0) fg=Colour();
            scratch.AsSpan(0,tw*th).Fill(bg??throw Invalid());
            int count=(flags&8)!=0 ? Byte() : 0;
            for(int k=0;k<count;k++)
            {
                int colour=(flags&16)!=0 ? Colour() : fg??throw Invalid();
                int pos=Byte(),size=Byte(),left=pos>>4,top=pos&15;
                int rw=(size>>4)+1,rh=(size&15)+1;
                if(left+rw>tw || top+rh>th) throw Invalid();
                for(int r=0;r<rh;r++) scratch.AsSpan((top+r)*tw+left,rw).Fill(colour);
            }
            frame.Put(x+i,y+j,tw,th,scratch);
        }
    }

    // RFB uses one continuous zlib stream with a sync flush per rectangle.
    // Limit each read to this rectangle so headers never reach the inflater.
    sealed class Chunk(RfbDecoder owner) : Stream
    {
        public int Remaining;
        public override int Read(byte[] bytes,int offset,int count)=>Read(bytes.AsSpan(offset,count));
        public override int Read(Span<byte> bytes)
        {
            int n=Math.Min(bytes.Length,Remaining);
            owner.Read(bytes[..n]);
            Remaining-=n;
            return n;
        }
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>throw new NotSupportedException();
        public override long Position { get=>throw new NotSupportedException(); set=>throw new NotSupportedException(); }
        public override void Flush() {}
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] bytes,int offset,int count)=>throw new NotSupportedException();
    }

    int Z()
    {
        int b=inflated!.ReadByte();
        return b<0 ? throw Invalid() : b;
    }
    int Pixel()=>Z() | Z()<<8 | Z()<<16;

    void Zrle(int x,int y,int w,int h)
    {
        chunk??=new(this);
        inflated??=new BufferedStream(new ZLibStream(chunk,CompressionMode.Decompress),16384);
        int length=Length();
        if(length<=0 || length>8L*w*h+65536) throw Invalid();
        chunk.Remaining=length;
        for(int j=0;j<h;j+=64)
        for(int i=0;i<w;i+=64)
        {
            int tw=Math.Min(64,w-i),th=Math.Min(64,h-j);
            Tile(tw,th);
            frame.Put(x+i,y+j,tw,th,scratch);
        }
        if(inflated.ReadByte()!=-1 || chunk.Remaining!=0) throw Invalid();
    }

    void Tile(int w,int h)
    {
        int mode=Z(),size=mode&127,n=w*h;
        if(mode is >=17 and <=127 or 129) throw Invalid();
        for(int i=0;i<size;i++) palette[i]=Pixel();
        if(mode==0)
        {
            for(int i=0;i<n;i++) scratch[i]=Pixel();
        }
        else if(mode==1) scratch.AsSpan(0,n).Fill(palette[0]);
        else if(mode<128)
        {
            int bits=size==2 ? 1 : size<=4 ? 2 : 4;
            for(int y=0;y<h;y++)
            {
                int packed=0;
                for(int x=0;x<w;x++)
                {
                    int shift=x*bits%8;
                    if(shift==0) packed=Z();
                    int k=(packed>>(8-bits-shift))&((1<<bits)-1);
                    if(k>=size) throw Invalid();
                    scratch[y*w+x]=palette[k];
                }
            }
        }
        else
        {
            for(int pos=0;pos<n;)
            {
                int k=size==0 ? 128 : Z();
                if(size!=0 && (k&127)>=size) throw Invalid();
                int colour=size==0 ? Pixel() : palette[k&127];
                int run=1;
                if(k>=128)
                {
                    int extra;
                    do
                    {
                        extra=Z();
                        run+=extra;
                        if(run>n-pos) throw Invalid();
                    } while(extra==255);
                }
                scratch.AsSpan(pos,run).Fill(colour);
                pos+=run;
            }
        }
    }
}

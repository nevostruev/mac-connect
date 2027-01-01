using System.IO;
using System.IO.Compression;
using System.Windows.Input;
using System.Runtime.InteropServices;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// Apple CursorImage (1104). A zero-length payload selects a session-local ID.
// Keep the inflater alive for senders that sync-flush between images.
internal sealed class AppleCursor(Action<uint,byte[]?> changed,int targetSize=0) : IDisposable
{
    // A valid CUR always contains a header. Reserve an empty image for the
    // native text pointer. Null remains a request to select a cached cursor.
    internal static readonly byte[] TextPointer=Array.Empty<byte>();

    internal static bool IsTextPointer(byte[] data,int w,int h,int x,int y) =>
        HasBeam(data,w,h,x,y,false) || HasBeam(data,w,h,x,y,true);

    static bool HasBeam(byte[] data,int w,int h,int x,int y,bool light)
    {
        // Look for a continuous, narrow stem and wider caps at both ends.
        // Measure the ink rather than the transparent padding or shadow.
        if(h<10 || w<3) return false;
        Span<int> left=stackalloc int[h];
        Span<int> right=stackalloc int[h];
        left.Fill(w);
        right.Fill(-1);
        int top=h,bottom=-1;
        for(int p=0;p<w*h;p++)
        {
            if(data[4*w*h+p]<140) continue;
            int b=data[4*p],g=data[4*p+1],r=data[4*p+2];
            if(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))>45) return false;
            if(light ? r+g+b<405 : r+g+b>360) continue;
            int row=p/w,col=p%w;
            top=Math.Min(top,row);
            bottom=row;
            left[row]=Math.Min(left[row],col);
            right[row]=col;
        }
        int height=bottom-top+1;
        if(height<10 || Math.Abs(2*y-top-bottom)>height*.3) return false;
        int middle=(top+bottom)/2;
        double center=(left[middle]+right[middle])*.5;
        if(Math.Abs(x-center)>Math.Max(1.5,height*.1)) return false;
        int cap=height/4,stem=0,upper=0,lower=0;
        for(int row=top;row<=bottom;row++)
        {
            int width=right[row]-left[row]+1;
            if(width<=0 || width>height*.65) return false;
            if(row<top+cap || row>bottom-cap)
            {
                if(left[row]>=center || right[row]<=center) continue;
                if(row<top+cap) upper=Math.Max(upper,width);
                else lower=Math.Max(lower,width);
            }
            else
            {
                if(Math.Abs(left[row]+right[row]-2*center)>2) return false;
                // Outlined beams can have a small diamond or crossbar at the hotspot.
                if(Math.Abs(row-middle)<=height*.1 && width<=height*.38) continue;
                stem=Math.Max(stem,width);
            }
        }
        return stem<=Math.Max(2,height*.22) && Math.Min(upper,lower)>=stem+2;
    }

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);
    internal static int SystemSize=>Math.Clamp(GetSystemMetrics(13),1,256); // SM_CXCURSOR

    readonly MemoryStream input=new();
    ZLibStream? inflater;

    public void Dispose()
    {
        inflater?.Dispose();
        input.Dispose();
    }

    // Returns true if the server changed layout and needs another full request.
    public bool Update(ReadOnlySpan<byte> message,Action<DisplayMode>? report=null)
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
                if(encoding==1105 && length>=24 && report!=null)
                {
                    int w=ReadUInt16BigEndian(r[16..]),h=ReadUInt16BigEndian(r[18..]);
                    int pw=ReadUInt16BigEndian(r[20..]),ph=ReadUInt16BigEndian(r[22..]);
                    if(w*h!=0 && pw*ph!=0) report(new(w,h,pw,ph));
                }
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

        if(IsTextPointer(data,w,h,x,y)) return TextPointer;
        int axis=targetSize is >0 and <=256 ? ResizeCursor.Direction(data,w,h,x,y) : -1;
        if(axis>=0)
        {
            w=h=targetSize;
            x=y=targetSize/2;
            count=w*h;
            data=ResizeCursor.Draw(axis,targetSize);
        }
        else if(targetSize is >0 and <=256)
        {
            data=FitArtwork(data,w,h,targetSize,ref x,ref y);
            w=h=targetSize;
            count=w*h;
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

    // Windows reports the entire cursor canvas, including transparent margins.
    // Match the visible span of our resize pointers without enlarging artwork
    // that already has enough padding. Keep the canvas at the system size.
    static byte[] FitArtwork(byte[] data,int w,int h,int size,ref int x,ref int y)
    {
        var alpha=data.AsSpan(4*w*h);
        int peak=0;
        foreach(byte a in alpha) peak=Math.Max(peak,a);
        int left=w,top=h,right=-1,bottom=-1;
        for(int p=0;p<alpha.Length;p++)
        {
            if(alpha[p]*2<peak) continue;
            left=Math.Min(left,p%w);
            right=Math.Max(right,p%w);
            top=Math.Min(top,p/w);
            bottom=p/w;
        }
        int span=Math.Max(right-left+1,bottom-top+1);
        double scale=Math.Min((double)size/Math.Max(w,h),size*.6/span);
        int width=Math.Max(1,(int)Math.Round(w*scale));
        int height=Math.Max(1,(int)Math.Round(h*scale));
        int dx=(size-width)/2,dy=(size-height)/2;
        x=dx+Math.Min(width-1,(x*width+w/2)/w);
        y=dy+Math.Min(height-1,(y*height+h/2)/h);
        var image=width==w && height==h ? data : Resample(data,w,h,width,height);
        if(width==size && height==size) return image;
        byte[] canvas=new byte[size*size*5];
        for(int row=0;row<height;row++)
        {
            int dest=(dy+row)*size+dx;
            Array.Copy(image,row*width*4,canvas,dest*4,width*4);
            Array.Copy(image,width*height*4+row*width,canvas,size*size*4+dest,width);
        }
        return canvas;
    }

    // Catmull-Rom interpolation. Widen the filter for downsampling and
    // weight colors by coverage so transparent pixels cannot tint edges.
    static double Weight(double distance)
    {
        double t=Math.Abs(distance);
        if(t>=2) return 0;
        return t<1 ? 1+t*t*(1.5*t-2.5) : 0.5*(2-t)*(2-t)*(1-t);
    }

    internal static byte[] Resample(byte[] source,int w,int h,int width,int height)
    {
        int count=width*height;
        byte[] result=new byte[count*5];
        double sx=(double)w/width,sy=(double)h/height;
        double fx=Math.Max(1,sx),fy=Math.Max(1,sy);
        static byte Channel(double value)=>(byte)Math.Clamp(Math.Round(value),0,255);
        for(int row=0;row<height;row++)
        {
            double y=(row+.5)*sy-.5;
            for(int col=0;col<width;col++)
            {
                double x=(col+.5)*sx-.5;
                double total=0,a=0,b=0,g=0,r=0;
                for(int j=(int)Math.Ceiling(y-2*fy);j<y+2*fy;j++)
                {
                    double wy=Weight((y-j)/fy);
                    int line=Math.Clamp(j,0,h-1)*w;
                    for(int i=(int)Math.Ceiling(x-2*fx);i<x+2*fx;i++)
                    {
                        int p=line+Math.Clamp(i,0,w-1);
                        double weight=wy*Weight((x-i)/fx);
                        double coverage=weight*source[4*w*h+p];
                        total+=weight;
                        a+=coverage;
                        b+=coverage*source[4*p];
                        g+=coverage*source[4*p+1];
                        r+=coverage*source[4*p+2];
                    }
                }
                int dst=row*width+col;
                byte alpha=Channel(a/total);
                if(alpha==0) continue;
                result[4*count+dst]=alpha;
                result[4*dst]=Channel(b/a);
                result[4*dst+1]=Channel(g/a);
                result[4*dst+2]=Channel(r/a);
            }
        }
        return result;
    }
}

// Confined to the WPF dispatcher. Never change the system-wide cursor.
internal sealed class CursorCache : IDisposable
{
    readonly Dictionary<uint,Cursor> cache=new();
    public Cursor? Select(uint id,byte[]? image)
    {
        if(image==null) return cache.GetValueOrDefault(id);
        Cursor cursor;
        if(image==AppleCursor.TextPointer) cursor=Cursors.IBeam;
        else
        {
            using var stream=new MemoryStream(image);
            try { cursor=new Cursor(stream,scaleWithDpi:false); }
            catch(Exception ex) when(ex is ArgumentException or IOException or System.ComponentModel.Win32Exception)
            { return null; }
        }
        if(cache.Remove(id,out var previous)) Release(previous);
        if(cache.Count>=128)
        {
            var oldest=cache.First();
            cache.Remove(oldest.Key);
            Release(oldest.Value);
        }
        return cache[id]=cursor;
    }

    static void Release(Cursor cursor)
    {
        if(cursor!=Cursors.IBeam) cursor.Dispose();
    }

    public void Dispose()
    {
        foreach(var cursor in cache.Values) Release(cursor);
        cache.Clear();
    }
}

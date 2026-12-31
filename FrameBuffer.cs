using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;

internal sealed class FrameBuffer(int width,int height)
{
    internal int Width=>width;
    internal int Height=>height;
    readonly int[] pixels=new int[width*height];
    readonly object gate=new();
    readonly Int32Rect[] regions=new Int32Rect[24];
    int regionCount;
    long received, decodeTicks, renderTicks, updates, frames;
    long since=Stopwatch.GetTimestamp();
    volatile string encoding="Waiting";

    internal void Check(int x,int y,int w,int h)
    {
        if(x<0 || y<0 || w<=0 || h<=0 || x>width-w || y>height-h)
            throw new System.IO.InvalidDataException("Screen rectangle outside desktop.");
    }

    void Mark(int x,int y,int w,int h)
    {
        // Combine adjacent tiles, but avoid a full desktop copy for sparse changes.
        // Bounded storage also limits the number of WPF calls per render tick.
        for(int i=regionCount-1;i>=0;i--)
        {
            var r=regions[i];
            int left=Math.Min(x,r.X),top=Math.Min(y,r.Y);
            int rw=Math.Max(x+w,r.X+r.Width)-left,rh=Math.Max(y+h,r.Y+r.Height)-top;
            if((long)rw*rh<=w*h+r.Width*r.Height+256 || (i==0 && regionCount==regions.Length))
            {
                regions[i]=new(left,top,rw,rh);
                return;
            }
        }
        regions[regionCount++]=new(x,y,w,h);
    }
    internal void Put(int x,int y,int w,int h,ReadOnlySpan<int> source)
    {
        Check(x,y,w,h);
        lock(gate)
        {
            if(w==width) source[..(w*h)].CopyTo(pixels.AsSpan(y*width));
            else for(int row=0;row<h;row++)
                source.Slice(row*w,w).CopyTo(pixels.AsSpan((y+row)*width+x,w));
            Mark(x,y,w,h);
        }
    }

    internal void Copy(int x,int y,int w,int h,int sx,int sy)
    {
        Check(x,y,w,h);
        Check(sx,sy,w,h);
        lock(gate)
        {
            for(int i=0;i<h;i++)
            {
                int row=sy<y ? h-1-i : i;
                Array.Copy(pixels,(sy+row)*width+sx,pixels,(y+row)*width+x,w);
            }
            Mark(x,y,w,h);
        }
    }

    internal int Pixel(int x,int y) { lock(gate) return pixels[y*width+x]; }

    internal bool Present(WriteableBitmap target)
    {
        lock(gate)
        {
            if(regionCount==0) return false;
            long begin=Stopwatch.GetTimestamp();
            for(int i=0;i<regionCount;i++)
            {
                var r=regions[i];
                target.WritePixels(r,pixels,width*4,r.X,r.Y);
            }
            regionCount=0;
            renderTicks+=Stopwatch.GetTimestamp()-begin;
            frames++;
            return true;
        }
    }

    internal void Received(int count)=>Interlocked.Add(ref received,count);
    internal void Decoded(string kind,long ticks)
    {
        encoding=kind;
        Interlocked.Add(ref decodeTicks,ticks);
    }
    internal void Updated()=>Interlocked.Increment(ref updates);

    internal string Sample()
    {
        double seconds=Math.Max(.001,Stopwatch.GetElapsedTime(since).TotalSeconds);
        since=Stopwatch.GetTimestamp();
        double mbps=Interlocked.Exchange(ref received,0)*8e-6/seconds;
        long count=Interlocked.Exchange(ref updates,0);
        double decode=Interlocked.Exchange(ref decodeTicks,0)*1000d/Stopwatch.Frequency/Math.Max(1,count);
        double render=renderTicks*1000d/Stopwatch.Frequency/Math.Max(1,frames);
        string text=$"{width} × {height}   {encoding}   {frames/seconds:F1} FPS   {mbps:F2} Mbps\nDecode {decode:F2} ms/update    Draw {render:F2} ms/frame";
        frames=renderTicks=0;
        return text;
    }
}

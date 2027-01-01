using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;

internal sealed class FrameBuffer(int width,int height)
{
    internal int Width=>width;
    internal int Height=>height;
    // Only RFB needs a persistent working image for partial updates and CopyRect.
    // The decoder thread owns it. HEVC publishes complete frames directly to ready.
    int[]? working;
    int[] WorkingImage=>working??=new int[ready.Length];
    readonly int[] ready=new int[width*height];
    readonly Int32Rect[] pending=new Int32Rect[24];
    int pendingCount;
    readonly object gate=new();
    readonly Int32Rect[] regions=new Int32Rect[24];
    int regionCount;
    long received, decodeTicks, renderTicks, updates, frames;
    bool gpu;
    long readyAt, queueTicks;
    internal Action? Ready {get;set;}
    long since=Stopwatch.GetTimestamp();
    volatile string encoding="Waiting";

    internal void Check(int x,int y,int w,int h)
    {
        if(x<0 || y<0 || w<=0 || h<=0 || x>width-w || y>height-h)
            throw new System.IO.InvalidDataException("Screen rectangle outside desktop.");
    }

    static void Mark(Int32Rect[] regions,ref int regionCount,int x,int y,int w,int h)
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
        var pixels=WorkingImage;
        if(w==width) source[..(w*h)].CopyTo(pixels.AsSpan(y*width));
        else for(int row=0;row<h;row++)
            source.Slice(row*w,w).CopyTo(pixels.AsSpan((y+row)*width+x,w));
        Mark(pending,ref pendingCount,x,y,w,h);
    }

    internal void Copy(int x,int y,int w,int h,int sx,int sy)
    {
        Check(x,y,w,h);
        Check(sx,sy,w,h);
        var pixels=WorkingImage;
        for(int i=0;i<h;i++)
        {
            int row=sy<y ? h-1-i : i;
            Array.Copy(pixels,(sy+row)*width+sx,pixels,(y+row)*width+x,w);
        }
        Mark(pending,ref pendingCount,x,y,w,h);
    }

    internal int Pixel(int x,int y) { lock(gate) return ready[y*width+x]; }

    internal void Updated()
    {
        if(pendingCount==0) return;
        var pixels=WorkingImage;
        lock(gate)
        {
            for(int i=0;i<pendingCount;i++)
            {
                var r=pending[i];
                int offset=r.Y*width+r.X;
                if(r.Width==width) Array.Copy(pixels,offset,ready,offset,width*r.Height);
                else for(int row=0;row<r.Height;row++,offset+=width)
                    Array.Copy(pixels,offset,ready,offset,r.Width);
                Mark(regions,ref regionCount,r.X,r.Y,r.Width,r.Height);
            }
            pendingCount=0;
            readyAt=Stopwatch.GetTimestamp();
            Interlocked.Increment(ref updates);
        }
        Ready?.Invoke();
    }

    internal void PublishVideo(ReadOnlySpan<int> picture)
    {
        if(picture.Length!=ready.Length) throw new ArgumentException("Incomplete video frame.");
        lock(gate)
        {
            picture.CopyTo(ready);
            regions[0]=new(0,0,width,height);
            regionCount=1;
            readyAt=Stopwatch.GetTimestamp();
            Interlocked.Increment(ref updates);
        }
        Ready?.Invoke();
    }

    internal void GpuPresented()
    {
        // A bitmap queued before switching renderers must never cover this frame.
        gpu=true;
        lock(gate) regionCount=0;
        Interlocked.Increment(ref updates);
        frames++;
    }

    internal bool HasPendingPaint { get { lock(gate) return regionCount!=0; } }

    internal bool Present(WriteableBitmap target)
    {
        lock(gate)
        {
            if(regionCount==0 || !target.TryLock(new Duration(TimeSpan.Zero))) return false;
            long begin=Stopwatch.GetTimestamp();
            gpu=false;
            queueTicks+=begin-readyAt;
            try
            {
                for(int i=0;i<regionCount;i++)
                {
                    var r=regions[i];
                    target.WritePixels(r,ready,width*4,r.X,r.Y);
                }
            }
            finally { target.Unlock(); }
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

    internal string Sample()
    {
        double seconds=Math.Max(.001,Stopwatch.GetElapsedTime(since).TotalSeconds);
        since=Stopwatch.GetTimestamp();
        double mbps=Interlocked.Exchange(ref received,0)*8e-6/seconds;
        long count=Interlocked.Exchange(ref updates,0);
        double decode=Interlocked.Exchange(ref decodeTicks,0)*1000d/Stopwatch.Frequency/Math.Max(1,count);
        double render=renderTicks*1000d/Stopwatch.Frequency/Math.Max(1,frames);
        double delay=queueTicks*1000d/Stopwatch.Frequency/Math.Max(1,frames);
        string text=$"{width} × {height}   {encoding}   {count/seconds:F1} updates/s   {frames/seconds:F1} FPS   {mbps:F2} Mbps\n";
        text+=gpu ? $"Decode + GPU presentation {decode:F2} ms" :
            $"Decode {decode:F2} ms   Queue {delay:F2} ms   Draw {render:F2} ms";
        frames=renderTicks=queueTicks=0;
        return text;
    }
}

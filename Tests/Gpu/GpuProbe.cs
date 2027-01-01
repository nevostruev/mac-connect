using MacConnect.HP;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32 | DllImportSearchPath.AssemblyDirectory)]
static class GpuProbe
{
    const string Cuda="nvcuda.dll",Native="GpuProbe.dll";
    [DllImport(Cuda)] static extern int cuInit(uint flags);
    [DllImport(Cuda)] static extern int cuCtxCreate_v2(out nint ctx,uint flags,int device);
    [DllImport(Cuda)] static extern int cuCtxDestroy_v2(nint ctx);
    [DllImport(Cuda)] static extern int cuMemAlloc_v2(out ulong pointer,nuint bytes);
    [DllImport(Cuda)] static extern int cuMemFree_v2(ulong pointer);
    [DllImport(Cuda)] static extern int cuMemcpyHtoD_v2(ulong dest,byte[] src,nuint bytes);
    [DllImport(Cuda)] static extern int cuMemcpyDtoH_v2([Out] byte[] dest,ulong src,nuint bytes);
    [DllImport(Cuda)] static extern int cuMemcpyDtoD_v2(ulong dest,ulong src,nuint bytes);
    [DllImport(Cuda)] static extern int cuGraphicsD3D11RegisterResource(out nint handle,nint buffer,uint flags);
    [DllImport(Cuda)] static extern int cuGraphicsMapResources(uint count,ref nint handle,nint stream);
    [DllImport(Cuda)] static extern int cuGraphicsResourceGetMappedPointer_v2(out ulong ptr,out nuint size,nint handle);
    [DllImport(Cuda)] static extern int cuGraphicsUnmapResources(uint count,ref nint handle,nint stream);
    [DllImport(Cuda)] static extern int cuGraphicsUnregisterResource(nint handle);
    [DllImport(Native)] static extern int Create(int w,int h,int pitch,int full,out nint probe,out nint buffer,out nint surface);
    [DllImport(Native)] static extern int Draw(nint probe);
    [DllImport(Native)] static extern int Verify(nint probe,int[] pixels);
    [DllImport(Native)] static extern int Destroy(nint probe);

    static void Check(int status,[System.Runtime.CompilerServices.CallerArgumentExpression("status")] string? call=null)
    {
        if(status!=0) throw new InvalidOperationException($"{call} returned 0x{status:X8}");
    }

    internal static void Run()
    {
        var thread=new Thread(()=>{
            Check(cuInit(0));
            Check(cuCtxCreate_v2(out var context,4,0));
            try
            {
                Measure(1920,1080,false);
                Measure(3840,2160,true);
                Measure(3840,2160,false);
            }
            finally { cuCtxDestroy_v2(context); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    static void Measure(int width,int height,bool full)
    {
        int pitch=width+128;
        var bytes=new byte[3*pitch*height];
        new Random(42).NextBytes(bytes);
        nuint length=(nuint)bytes.Length;
        var pixels=new int[width*height];
        var frame=new FrameBuffer(width,height);
        var bitmap=new WriteableBitmap(width,height,96,96,PixelFormats.Bgr32,null);
        var image=new D3DImage();
        var area=new Int32Rect(0,0,width,height);
        nint probe=0,handle=0;
        Check(cuMemAlloc_v2(out var src,length));
        try
        {
            Check(cuMemcpyHtoD_v2(src,bytes,length));
            Array.Clear(bytes);
            Check(Create(width,height,pitch,full?1:0,out probe,out var buffer,out var surface));
            Check(cuGraphicsD3D11RegisterResource(out handle,buffer,0));
            image.Lock();
            try { image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,surface); }
            finally { image.Unlock(); }
            if(image.PixelWidth!=width || image.PixelHeight!=height) throw new Exception("WPF rejected the surface");

            void Baseline()
            {
                Check(cuMemcpyDtoH_v2(bytes,src,length));
                NvDecoder.ConvertPixels(bytes,pixels,width,height,pitch,full);
                frame.PublishVideo(pixels);
                if(!frame.Present(bitmap)) throw new Exception("Bitmap busy");
            }
            void Gpu()
            {
                image.Lock();
                try
                {
                    Check(cuGraphicsMapResources(1,ref handle,0));
                    try
                    {
                        Check(cuGraphicsResourceGetMappedPointer_v2(out var dst,out var size,handle));
                        if(size<length) throw new Exception("Short GPU buffer");
                        Check(cuMemcpyDtoD_v2(dst,src,length));
                    }
                    finally { Check(cuGraphicsUnmapResources(1,ref handle,0)); }
                    Check(Draw(probe));
                    image.AddDirtyRect(area);
                }
                finally { image.Unlock(); }
            }

            Baseline();
            Gpu();
            Check(Verify(probe,pixels));
            // Change all three planes and catch stale shared surfaces.
            new Random(123).NextBytes(bytes);
            Check(cuMemcpyHtoD_v2(src,bytes,length));
            Baseline();
            Gpu();
            Check(Verify(probe,pixels));
            Console.WriteLine($"PASS: {width}x{height} full={full}, every pixel matched through D3D9Ex");
            for(int i=0;i<8;i++) { Baseline(); Gpu(); }
            Sample("Bitmap",Baseline);
            Sample("D3DImage",Gpu);
            Array.Fill(bytes,(byte)128);
            for(int y=0;y<height;y++)
            {
                Array.Fill(bytes,(byte)16,y*pitch,width/2);
                Array.Fill(bytes,(byte)235,y*pitch+width/2,width/2);
            }
            Check(cuMemcpyHtoD_v2(src,bytes,length));
            Gpu();
            CheckWindow(image);
        }
        finally
        {
            image.Lock();
            try { image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,0); }
            finally { image.Unlock(); }
            if(handle!=0) cuGraphicsUnregisterResource(handle);
            if(probe!=0) Destroy(probe);
            cuMemFree_v2(src);
        }
    }

    static void CheckWindow(D3DImage image)
    {
        var w=new MainWindow();
        w.SharedClipboard.IsChecked=false;
        var mode=DisplayMode.Fit(image.PixelWidth,image.PixelHeight,100);
        var display=new DynamicDisplay(mode);
        using var session=new HighPerformanceSession(display);
        w.StartDisplay(session,new FrameBuffer(4,4),new Computer("Probe","localhost",5900));
        w.Screen.Source=image;
        void Layout(int width,int height)
        {
            var size=new Size(width,height+44);
            w.Desktop.Measure(size);
            w.Desktop.Arrange(new Rect(size));
            w.Desktop.UpdateLayout();
        }
        Layout(960,540);
        display.ResizeSent(mode);
        w.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
        Layout(640,360);
        if(w.Screen.Source!=image || w.Screen.Effect is not System.Windows.Media.Effects.BlurEffect ||
           w.ResolutionBadge.Effect!=null || w.ResolutionBadge.Visibility!=Visibility.Visible)
            throw new Exception("D3DImage resize overlay");
        int[] Edge()
        {
            var target=new RenderTargetBitmap(640,404,96,96,PixelFormats.Pbgra32);
            target.Render(w.Desktop);
            int[] row=new int[6];
            target.CopyPixels(new Int32Rect(317,210,6,1),row,24,0);
            return row.Select(pixel=>pixel & 255).ToArray();
        }
        var blurred=Edge();
        display.Presented(mode);
        w.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Background);
        var sharp=Edge();
        if(sharp[0]>24 || sharp[5]<225 || blurred[0]<=sharp[0]+20 || blurred[5]>=sharp[5]-20)
            throw new Exception("Unexpected offscreen contrast during resize");
        Console.WriteLine("PASS: D3DImage resize, separate badge, rendered blur and restored contrast");
        if(w.Screen.Effect!=null || w.Screen.Source!=image) throw new Exception("D3DImage restore");
        w.Screen.Source=null;
        w.EndDisplay();
        w.Close();
    }

    static void Sample(string label,Action draw)
    {
        var times=new double[100];
        using var process=Process.GetCurrentProcess();
        var cpu=process.TotalProcessorTime;
        for(int i=0;i<times.Length;i++)
        {
            long start=Stopwatch.GetTimestamp();
            draw();
            times[i]=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        double cost=(process.TotalProcessorTime-cpu).TotalMilliseconds/times.Length;
        Array.Sort(times);
        Console.WriteLine($"{label} median {times[49]:F3} ms, p95 {times[94]:F3} ms, process CPU {cost:F3} ms/frame");
    }
}

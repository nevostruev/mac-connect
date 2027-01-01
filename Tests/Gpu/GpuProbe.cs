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
    const string Cuda="nvcuda.dll";
    [DllImport(Cuda)] static extern int cuInit(uint flags);
    [DllImport(Cuda)] static extern int cuCtxCreate_v2(out nint ctx,uint flags,int device);
    [DllImport(Cuda)] static extern int cuCtxDestroy_v2(nint ctx);
    [DllImport(Cuda)] static extern int cuMemAlloc_v2(out ulong pointer,nuint bytes);
    [DllImport(Cuda)] static extern int cuMemFree_v2(ulong pointer);
    [DllImport(Cuda)] static extern int cuMemcpyHtoD_v2(ulong dest,byte[] src,nuint bytes);
    [DllImport(Cuda)] static extern int cuMemcpyDtoH_v2([Out] byte[] dest,ulong src,nuint bytes);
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
            CheckHandoff();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    static void CheckHandoff()
    {
        var w=new MainWindow();
        w.SharedClipboard.IsChecked=false;
        using var hp=new HighPerformanceSession(new DynamicDisplay(DisplayMode.Fit(1280,720,100)));
        var frame=new FrameBuffer(640,360);
        w.StartDisplay(hp,frame,new Computer("Test","localhost",5900));
        var dispatcher=w.Dispatcher;
        var pump=new System.Windows.Threading.DispatcherFrame();
        var worker=Task.Run(()=>{
            Check(cuInit(0));
            Check(cuCtxCreate_v2(out var context,4,0));
            try
            {
                using var presenter=new GpuPresenter(hp.Renderer);
                var data=new byte[1280*720*3];
                Array.Fill(data,(byte)128);
                Check(cuMemAlloc_v2(out var src,(nuint)data.Length));
                try
                {
                    Check(cuMemcpyHtoD_v2(src,data,(nuint)data.Length));
                    foreach(var width in new[]{640,1280})
                    {
                        int height=width*9/16;
                        if(width!=frame.Width)
                        {
                            frame=new FrameBuffer(width,height);
                            hp.LayoutChanged!(width,height,frame,false,0);
                        }
                        dispatcher.Invoke(()=>w.SelectRenderer(hp,true));
                        for(int i=0;i<4;i++)
                            if(!presenter.TryPresent(src,width,height,width,false))
                                throw new Exception("GPU handoff failed");
                        dispatcher.Invoke(()=>{
                            if(w.Screen.Source is not D3DImage image || image.PixelWidth!=width)
                                throw new Exception("GPU frame missing");
                            w.SelectRenderer(hp,false);
                        });
                        if(presenter.TryPresent(src,width,height,width,false)) throw new Exception("GPU still selected");
                        frame.PublishVideo(new int[width*height]);
                        dispatcher.Invoke(()=>{
                            if(w.Screen.Source is not WriteableBitmap b || b.PixelWidth!=width)
                                throw new Exception("Bitmap switch failed");
                        },System.Windows.Threading.DispatcherPriority.Background);
                    }
                }
                finally { cuMemFree_v2(src); }
            }
            finally { cuCtxDestroy_v2(context); }
        });
        worker.ContinueWith(_=>dispatcher.InvokeAsync(()=>pump.Continue=false),TaskScheduler.Default);
        System.Windows.Threading.Dispatcher.PushFrame(pump);
        worker.GetAwaiter().GetResult();
        w.EndDisplay();
        w.Close();
        Console.WriteLine("PASS: cross-thread GPU and Bitmap switching with a new stream size");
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
        var choice=new RendererChoice{UseGpu=true};
        using var presenter=new GpuPresenter(choice);
        string? failure=null;
        choice.Failed=reason=>failure=reason;
        choice.Present=surface=>{
            image.Lock();
            try
            {
                image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,surface);
                image.AddDirtyRect(new Int32Rect(0,0,width,height));
            }
            finally { image.Unlock(); }
        };
        Check(cuMemAlloc_v2(out var src,length));
        try
        {
            Check(cuMemcpyHtoD_v2(src,bytes,length));
            Array.Clear(bytes);
            void Baseline()
            {
                Check(cuMemcpyDtoH_v2(bytes,src,length));
                NvDecoder.ConvertPixels(bytes,pixels,width,height,pitch,full);
                frame.PublishVideo(pixels);
                if(!frame.Present(bitmap)) throw new Exception("Bitmap busy");
            }
            void Gpu()
            {
                if(!presenter.TryPresent(src,width,height,pitch,full)) throw new Exception(failure);
            }
            void Verify()
            {
                var target=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen()) dc.DrawImage(image,new Rect(0,0,width,height));
                target.Render(visual);
                var actual=new int[pixels.Length];
                target.CopyPixels(actual,width*4,0);
                for(int i=0;i<actual.Length;i++)
                    if(actual[i]!=(pixels[i] | unchecked((int)0xff000000)))
                        throw new Exception($"GPU mismatch pixel {i}: {actual[i]:X8} vs {pixels[i]:X8}");
            }

            Baseline();
            Gpu();
            Verify();
            // Change all three planes and catch stale shared surfaces.
            new Random(123).NextBytes(bytes);
            Check(cuMemcpyHtoD_v2(src,bytes,length));
            Baseline();
            Gpu();
            Verify();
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
            choice.UseGpu=false;
            if(presenter.TryPresent(src,width,height,pitch,full)) throw new Exception("Bitmap selection ignored");
            choice.UseGpu=true;
            Gpu();
        }
        finally
        {
            image.Lock();
            try { image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,0); }
            finally { image.Unlock(); }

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

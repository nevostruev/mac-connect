using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

public partial class MainWindow
{
    D3DImage? gpuImage;

    void SetupRenderer(Session owner)
    {
        VideoRenderer.Visibility=owner.HighPerformance ? Visibility.Visible : Visibility.Collapsed;
        if(owner is not HighPerformanceSession hp) return;
        hp.Renderer.Present=surface=>Dispatcher.Invoke(()=>PresentSurface(hp,surface),DispatcherPriority.Input);
        hp.Renderer.Failed=reason=>Dispatcher.InvokeAsync(()=>{
            if(session!=owner) return;
            SelectRenderer(hp,false);
            ShowNotice("GPU Native unavailable. Using Bitmap.");
            VideoRenderer.ToolTip=reason;
        });
        SelectRenderer(hp,Preferences.Read(Preference.GpuRenderer)==1);
    }

    void SetRenderer(object sender,RoutedEventArgs e)
    {
        if(session is not HighPerformanceSession hp) return;
        bool gpu=sender==GpuRenderer;
        SelectRenderer(hp,gpu);
        SavePreference(Preference.GpuRenderer,gpu ? 1 : 0);
    }

    internal void SelectRenderer(HighPerformanceSession hp,bool gpu)
    {
        VideoRenderer.ToolTip=null;
        BitmapRenderer.IsChecked=!gpu;
        GpuRenderer.IsChecked=gpu;
        hp.Renderer.UseGpu=gpu;
    }

    void PresentSurface(HighPerformanceSession hp,nint surface)
    {
        if(session!=hp || framebuffer==null) return;
        var image=gpuImage??=new D3DImage();
        image.Lock();
        try
        {
            if(!image.IsFrontBufferAvailable) throw new InvalidOperationException("WPF front buffer unavailable.");
            image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,surface);
            if(image.PixelWidth!=framebuffer.Width || image.PixelHeight!=framebuffer.Height)
                throw new InvalidOperationException("WPF rejected the GPU surface.");
            image.AddDirtyRect(new Int32Rect(0,0,image.PixelWidth,image.PixelHeight));
        }
        finally { image.Unlock(); }
        if(Screen.Source!=image) Screen.Source=image;
        framebuffer.GpuPresented();
        hasFrame=true;
    }

    void ReleaseSurface()
    {
        if(gpuImage==null) return;
        gpuImage.Lock();
        try { gpuImage.SetBackBuffer(D3DResourceType.IDirect3DSurface9,IntPtr.Zero); }
        finally { gpuImage.Unlock(); }
        gpuImage=null;
    }
}

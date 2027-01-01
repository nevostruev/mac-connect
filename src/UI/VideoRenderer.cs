using System.Windows;
using System.Windows.Interop;

public partial class MainWindow
{
    D3DImage? gpuImage;

    void PresentSurface(HighPerformanceSession hp,nint surface)
    {
        if(session!=hp || framebuffer==null) return;
        var image=gpuImage??=new D3DImage();
        image.Lock();
        try
        {
            // The front buffer can disappear while Windows is locked.
            if(!image.IsFrontBufferAvailable) return;
            image.SetBackBuffer(D3DResourceType.IDirect3DSurface9,surface);
            if(image.PixelWidth!=framebuffer.Width || image.PixelHeight!=framebuffer.Height)
                throw new InvalidOperationException("WPF rejected the GPU surface.");
            image.AddDirtyRect(new Int32Rect(0,0,image.PixelWidth,image.PixelHeight));
        }
        finally { image.Unlock(); }
        if(Screen.Source!=image) Screen.Source=image;
        framebuffer.GpuPresented();
        FramePresented();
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

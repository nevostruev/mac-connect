using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public WindowRect Bounds,Work;
        public int Flags;
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out WindowRect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,int flags);

    Rect loginBounds;
    WindowState loginState;
    bool fitOnRestore;

    SessionSize Geometry()=>new(bitmap!.PixelWidth,bitmap.PixelHeight,
        (int)Math.Round(Toolbar.Height*VisualTreeHelper.GetDpi(this).DpiScaleY));

    int MinimumPixels()=> (int)Math.Ceiling(MinWidth*VisualTreeHelper.GetDpi(this).DpiScaleX);

    void BeginSizing()
    {
        loginState=WindowState;
        loginBounds=RestoreBounds;
        MinWidth=440;
        MinHeight=100;
    }

    void RestoreLogin()
    {
        fitOnRestore=false;
        MinWidth=720;
        MinHeight=470;
        if(loginBounds.IsEmpty) return;
        WindowState=WindowState.Normal;
        Left=loginBounds.Left;
        Top=loginBounds.Top;
        Width=loginBounds.Width;
        Height=loginBounds.Height;
        WindowState=loginState;
    }

    void FitWindowToMac(object sender,RoutedEventArgs e)
    {
        if(fullscreen) ToggleFull(sender,e);
        WindowState=WindowState.Normal;
        FitSession();
        Screen.Focus();
    }

    void FitSession()
    {
        if(framebuffer==null || bitmap==null) return;
        fitOnRestore=fullscreen || WindowState!=WindowState.Normal;
        if(fitOnRestore) return;
        var hwnd=new WindowInteropHelper(this).Handle;
        var monitor=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(hwnd==IntPtr.Zero || !GetWindowRect(hwnd,out var current) ||
           !GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor)) return;
        var r=Geometry().Fit(monitor.Work,current,MinimumPixels());
        SetWindowPos(hwnd,IntPtr.Zero,r.Left,r.Top,r.Width,r.Height,0x14);
    }

    IntPtr SizingHook(IntPtr hwnd,int message,IntPtr edge,IntPtr data,ref bool handled)
    {
        const int WM_SIZING=0x214;
        if(message!=WM_SIZING || framebuffer==null || fullscreen || WindowState!=WindowState.Normal)
            return IntPtr.Zero;
        var rect=Marshal.PtrToStructure<WindowRect>(data);
        var adjusted=Geometry().Drag(rect,(int)edge,MinimumPixels());
        Marshal.StructureToPtr(adjusted,data,false);
        handled=true;
        return new IntPtr(1);
    }
}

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

    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out WindowRect rect);

    Rect loginBounds;
    WindowState loginState;
    bool fitOnRestore;
    WindowRect? fitted, beforeFit;
    bool restoreFullscreen,restoreMaximized;

    SessionSize Geometry(IntPtr hwnd,WindowRect outer)
    {
        // WM_SIZING and SetWindowPos use outer pixels, including the native
        // caption and resize borders. Only the client area holds the toolbar.
        if(!GetClientRect(hwnd,out var client)) client=outer;
        int toolbar=(int)Math.Round(Toolbar.Height*VisualTreeHelper.GetDpi(this).DpiScaleY);
        return new SessionSize(bitmap!.PixelWidth,bitmap.PixelHeight,
            toolbar+outer.Height-client.Height,outer.Width-client.Width);
    }

    int MinimumPixels()=> (int)Math.Ceiling(MinWidth*VisualTreeHelper.GetDpi(this).DpiScaleX);

    SavedWindow? savedWindow;
    Size beforeFullscreen;

    void SaveWindowSize()
    {
        if(savedWindow==null || framebuffer==null) return;
        var size=fullscreen ? beforeFullscreen : RestoreBounds.Size;
        if(!size.IsEmpty) savedWindow.Save(size);
    }

    Size ClampWindow(Size size)
    {
        var hwnd=new WindowInteropHelper(this).Handle;
        var monitor=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(hwnd==IntPtr.Zero || !GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor)) return size;
        var dpi=VisualTreeHelper.GetDpi(this);
        return new Size(Math.Min(size.Width,monitor.Work.Width/dpi.DpiScaleX),
            Math.Min(size.Height,monitor.Work.Height/dpi.DpiScaleY));
    }

    void RestoreSessionSize(Size? saved,bool adaptive)
    {
        if(saved is not {} size) { FitSession(); return; }
        WindowState=WindowState.Normal;
        var hwnd=new WindowInteropHelper(this).Handle;
        var monitor=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(hwnd==IntPtr.Zero || !GetWindowRect(hwnd,out var current) ||
           !GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor)) { FitSession(); return; }
        var dpi=VisualTreeHelper.GetDpi(this);
        int width=(int)Math.Round(size.Width*dpi.DpiScaleX);
        int height=(int)Math.Round(size.Height*dpi.DpiScaleY);
        WindowRect r;
        if(adaptive) r=SessionSize.Center(monitor.Work,current,width,height);
        else
        {
            var geometry=Geometry(hwnd,current);
            r=geometry.Fit(monitor.Work,current,MinimumPixels(),width);
            if(r.Width==geometry.Fit(monitor.Work,current,MinimumPixels()).Width)
            {
                FitSession();
                return;
            }
        }
        SetWindowPos(hwnd,IntPtr.Zero,r.Left,r.Top,r.Width,r.Height,0x14);
    }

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
        fitted=beforeFit=null;
        restoreFullscreen=restoreMaximized=false;
        UpdateFitState();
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

    void UpdateFitState()
    {
        bool active=!fullscreen && WindowState==WindowState.Normal && fitted is {} size &&
            GetWindowRect(new WindowInteropHelper(this).Handle,out var current) &&
            current.Width==size.Width && current.Height==size.Height;
        FitButton.IsChecked=FitWindow.IsChecked=active;
        FitButton.ToolTip=FitWindow.ToolTip=active ? "Restore previous window size" : "Fit window to Mac";
    }

    void FitWindowToMac(object sender,RoutedEventArgs e)
    {
        bool enable=sender==FitButton ? FitButton.IsChecked==true : FitWindow.IsChecked;
        if(enable)
        {
            bool wasFull=fullscreen,wasMaximized=WindowState==WindowState.Maximized;
            if(fullscreen) ToggleFull(sender,e);
            WindowState=WindowState.Normal;
            FitSession();
            restoreFullscreen=wasFull;
            restoreMaximized=!wasFull && wasMaximized;
        }
        else
        {
            fitted=null;
            if(restoreFullscreen) ToggleFull(sender,e);
            else if(restoreMaximized) WindowState=WindowState.Maximized;
            else if(beforeFit is {} r)
                SetWindowPos(new WindowInteropHelper(this).Handle,IntPtr.Zero,r.Left,r.Top,r.Width,r.Height,0x14);
            restoreFullscreen=restoreMaximized=false;
        }
        UpdateFitState();
        Screen.Focus();
    }

    void FitSession()
    {
        if(session?.Display!=null || framebuffer==null || bitmap==null) return;
        fitOnRestore=fullscreen || WindowState!=WindowState.Normal;
        if(fitOnRestore) return;
        var hwnd=new WindowInteropHelper(this).Handle;
        var monitor=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(hwnd==IntPtr.Zero || !GetWindowRect(hwnd,out var current) ||
           !GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor)) return;
        var geometry=Geometry(hwnd,current);
        var r=geometry.Fit(monitor.Work,current,MinimumPixels());
        // The initial window is the login form. Retain its width, but match
        // the remote aspect ratio when toggling back to that size.
        if(beforeFit==null)
            beforeFit=geometry.Fit(monitor.Work,current,MinimumPixels(),current.Width);
        else if(current.Width!=r.Width || current.Height!=r.Height)
            beforeFit=current;
        if(SetWindowPos(hwnd,IntPtr.Zero,r.Left,r.Top,r.Width,r.Height,0x14)) fitted=r;
        UpdateFitState();
    }

    IntPtr SizingHook(IntPtr hwnd,int message,IntPtr edge,IntPtr data,ref bool handled)
    {
        const int WM_SIZING=0x214;
        if(message!=WM_SIZING || session?.Display!=null || framebuffer==null || fullscreen || WindowState!=WindowState.Normal)
            return IntPtr.Zero;
        var rect=Marshal.PtrToStructure<WindowRect>(data);
        if(!GetWindowRect(hwnd,out var current)) return IntPtr.Zero;
        var adjusted=Geometry(hwnd,current).Drag(rect,(int)edge,MinimumPixels());
        Marshal.StructureToPtr(adjusted,data,false);
        handled=true;
        return new IntPtr(1);
    }
}

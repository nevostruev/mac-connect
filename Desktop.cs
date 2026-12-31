using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

public partial class MainWindow
{
    FrameBuffer? framebuffer;
    bool fullscreen;
    WindowState previous;
    readonly DispatcherTimer hide=new(){Interval=TimeSpan.FromMilliseconds(1100)};
    readonly DispatcherTimer sample=new(){Interval=TimeSpan.FromSeconds(1)};

    void SetupDesktop()
    {
        foreach(var button in new[]{Keys,More})
        {
            button.Click+=(_,_)=>{
                button.ContextMenu.PlacementTarget=button;
                button.ContextMenu.Placement=PlacementMode.Bottom;
                button.ContextMenu.IsOpen=true;
            };
            button.ContextMenu.Closed+=(_,_)=>{ Screen.Focus(); ScheduleHide(); };
        }
        Toolbar.MouseLeftButtonDown+=(_,e)=>{
            if(fullscreen) return;
            if(e.ClickCount==2) MaximizeWindow();
            else if(e.LeftButton==MouseButtonState.Pressed) DragMove();
        };
        Minimize.Click+=(_,_)=>WindowState=WindowState.Minimized;
        Maximize.Click+=(_,_)=>MaximizeWindow();
        CloseApp.Click+=(_,_)=>Close();
        StateChanged+=(_,_)=>{
            if(fitOnRestore && WindowState==WindowState.Normal) Dispatcher.InvokeAsync(FitSession);
            Maximize.Content=WindowState==WindowState.Maximized ? "\uE923" : "\uE922";
            Maximize.ToolTip=WindowState==WindowState.Maximized ? "Restore" : "Maximize";
        };
        Reveal.MouseEnter+=(_,_)=>{ Toolbar.Visibility=Visibility.Visible; ScheduleHide(); };
        Toolbar.MouseLeave+=(_,_)=>ScheduleHide();
        hide.Tick+=(_,_)=>{
            hide.Stop();
            if(fullscreen && !Toolbar.IsMouseOver && !Keys.ContextMenu.IsOpen && !More.ContextMenu.IsOpen)
                Toolbar.Visibility=Visibility.Collapsed;
        };
        sample.Tick+=(_,_)=>{
            var text=framebuffer?.Sample();
            if(ShowStats.IsChecked) Numbers.Text=text+session?.RoundTrip()+$"   WPF tier {RenderCapability.Tier>>16}";
            if(++noticeAge>4) ResizeResult.Text="";
        };
        SourceInitialized+=(_,_)=>System.Windows.Interop.HwndSource.FromHwnd(
            new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(SizingHook);
        DpiChanged+=(_,_)=>Dispatcher.InvokeAsync(FitSession);
        PreviewKeyDown+=(_,e)=>{
            if(framebuffer==null) return;
            if(e.Key==Key.F11)
            {
                e.Handled=true;
                if(!e.IsRepeat) ToggleFull(this,e);
            }
            else if(e.Key==Key.F12 && Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
            {
                e.Handled=true;
                if(!e.IsRepeat) ToggleStats(this,e);
            }
        };
    }

    void MaximizeWindow()=>WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void ScheduleHide()
    {
        hide.Stop();
        if(fullscreen) hide.Start();
    }

    void ToggleFull(object sender,RoutedEventArgs e)
    {
        fullscreen=!fullscreen;
        if(fullscreen)
        {
            previous=WindowState;
            WindowState=WindowState.Normal;
            WindowChrome.SetWindowChrome(this,null);
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            WindowState=WindowState.Maximized;
        }
        else
        {
            WindowState=WindowState.Normal;
            ResizeMode=ResizeMode.CanResize;
            WindowStyle=WindowStyle.SingleBorderWindow;
            SetChrome();
            WindowState=previous;
        }
        Toolbar.Background=fullscreen ? new SolidColorBrush(Color.FromRgb(32,36,43)) : Brushes.Transparent;
        if(fullscreen) DestinationTitle.Foreground=Brushes.White;
        else DestinationTitle.ClearValue(TextBlock.ForegroundProperty);
        Toolbar.Visibility=Visibility.Visible;
        Reveal.Visibility=fullscreen ? Visibility.Visible : Visibility.Collapsed;
        Maximize.Visibility=fullscreen ? Visibility.Collapsed : Visibility.Visible;
        Viewport.Margin=new Thickness(0,fullscreen ? 0 : 44,0,0);
        Full.Content=fullscreen ? "\uE73F" : "\uE740";
        Full.ToolTip=fullscreen ? "Exit fullscreen (F11)" : "Fullscreen (F11)";
        ScheduleHide();
        Screen.Focus();
    }

    void ToggleStats(object sender,RoutedEventArgs e)
    {
        ShowStats.IsChecked=!ShowStats.IsChecked;
        Stats.Visibility=ShowStats.IsChecked ? Visibility.Visible : Visibility.Collapsed;
    }

    int noticeAge;
    void ResizeRemote(object sender,RoutedEventArgs e)
    {
        string[] size=((string)((MenuItem)sender).Tag).Split(',');
        session?.Resize(int.Parse(size[0]),int.Parse(size[1]));
    }

    void Quality(object sender,RoutedEventArgs e)
    {
        foreach(var item in new[]{Fast,Balanced,Sharp}) item.IsChecked=item==sender;
        RenderOptions.SetBitmapScalingMode(Screen,Fast.IsChecked ? BitmapScalingMode.NearestNeighbor :
            Sharp.IsChecked ? BitmapScalingMode.HighQuality : BitmapScalingMode.Linear);
    }

    void SetChrome()=>WindowChrome.SetWindowChrome(this,new WindowChrome {
        CaptionHeight=0,ResizeBorderThickness=new Thickness(5),GlassFrameThickness=new Thickness(0),
        UseAeroCaptionButtons=false,CornerRadius=new CornerRadius(0) });

    void StartDisplay(FrameBuffer frame,Computer mac)
    {
        BeginSizing();
        framebuffer=frame;
        frame.Ready=QueuePaint;
        RemoteSize.IsEnabled=false;
        RemoteSize.Header=$"Remote resolution · {frame.Width} × {frame.Height}";
        ResizeResult.Text="";
        var owner=session!;
        owner.LayoutChanged=(w,h,next,supported,error)=>Dispatcher.Invoke(()=>{
            if(session!=owner) return;
            RemoteSize.IsEnabled=supported;
            RemoteSize.Header=$"Remote resolution · {w} × {h}";
            noticeAge=0;
            ResizeResult.Text=error switch { 0=>"",4=>" Waiting for remote display… ",_=>" Remote resolution request declined " };
            if(framebuffer==next) return;
            if(framebuffer!=null) framebuffer.Ready=null;
            framebuffer=next;
            next.Ready=QueuePaint;
            bitmap=new(w,h,96,96,PixelFormats.Bgr32,null);
            hasFrame=false;
            Screen.Source=bitmap;
            FitSession();
        });
        DestinationTitle.Text=mac.Name==mac.Host ? mac.Host : $"{mac.Name}   ·   {mac.Host}";
        if(session?.HighPerformance==true) DestinationTitle.Text+="   ·   HEVC";
        Numbers.Text="Measuring…";
        SetChrome();
        FitSession();
        sample.Start();
    }

    int queued;
    void QueuePaint()
    {
        // Coalesce bursts without blocking the receiver or queuing stale images.
        if(Interlocked.Exchange(ref queued,1)!=0) return;
        Dispatcher.InvokeAsync(()=>{
            Interlocked.Exchange(ref queued,0);
            Paint(null,EventArgs.Empty);
        },DispatcherPriority.Input);
    }

    void Paint(object? sender,EventArgs e)
    {
        CompositionTarget.Rendering-=Paint;
        if(bitmap==null || framebuffer==null) return;
        if(framebuffer.Present(bitmap)) hasFrame=true;
        else if(framebuffer.HasPendingPaint) CompositionTarget.Rendering+=Paint;
    }

    void EndDisplay()
    {
        if(framebuffer==null) return;
        CompositionTarget.Rendering-=Paint;
        framebuffer.Ready=null;
        sample.Stop();
        hide.Stop();
        if(fullscreen) ToggleFull(this,new RoutedEventArgs());
        WindowChrome.SetWindowChrome(this,null);
        Paint(null,EventArgs.Empty);
        CompositionTarget.Rendering-=Paint;
        framebuffer=null;
        RestoreLogin();
    }
}

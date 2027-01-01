using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

public partial class MainWindow
{
    FrameBuffer? framebuffer;
    DesktopSharpen? sharpen;
    int sharpenLevel;
    readonly BlurEffect resizeBlur=new(){Radius=10,RenderingBias=RenderingBias.Performance};
    bool fullscreen;
    WindowState previous;
    readonly DispatcherTimer hide=new(){Interval=TimeSpan.FromMilliseconds(1100)};
    readonly DispatcherTimer sample=new(){Interval=TimeSpan.FromSeconds(1)};

    void SetupDesktop()
    {
        Sharpness.IsEnabled=RenderCapability.IsPixelShaderVersionSupported(2,0);
        LoadPreferences();

        Viewport.SizeChanged+=(_,_)=>ScheduleResize();
        resizeDelay.Tick+=(_,_)=>{
            resizeDelay.Stop();
            if(session?.Display is {} display && WindowState!=WindowState.Minimized &&
               Viewport.ActualWidth>0 && Viewport.ActualHeight>0)
                display.Requested=ViewportMode();
        };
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
        StateChanged+=(_,_)=>{
            UpdateFitState();
            ScheduleResize();
            if(fitOnRestore && WindowState==WindowState.Normal) Dispatcher.InvokeAsync(FitSession);
        };
        SizeChanged+=(_,_)=>UpdateFitState();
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
        DpiChanged+=(_,_)=>Dispatcher.InvokeAsync(()=>{ FitSession(); ScheduleResize(); });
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
                if(!e.IsRepeat) ShowStats.IsChecked=!ShowStats.IsChecked;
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
        if(!fullscreen) beforeFullscreen=RestoreBounds.Size;
        fullscreen=!fullscreen;
        if(fullscreen)
        {
            previous=WindowState;
            WindowState=WindowState.Normal;
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            WindowState=WindowState.Maximized;
        }
        else
        {
            WindowState=WindowState.Normal;
            ResizeMode=ResizeMode.CanResize;
            WindowStyle=WindowStyle.SingleBorderWindow;
            WindowState=previous;
        }
        Toolbar.Background=fullscreen ? new SolidColorBrush(Color.FromRgb(32,36,43)) : Brushes.Transparent;
        if(fullscreen) DestinationTitle.Foreground=Brushes.White;
        else DestinationTitle.ClearValue(TextBlock.ForegroundProperty);
        Toolbar.Visibility=Visibility.Visible;
        Reveal.Visibility=fullscreen ? Visibility.Visible : Visibility.Collapsed;
        Viewport.Margin=new Thickness(0,fullscreen ? 0 : 44,0,0);
        Full.Content=fullscreen ? "\uE73F" : "\uE740";
        Full.ToolTip=fullscreen ? "Exit fullscreen (F11)" : "Fullscreen (F11)";
        UpdateFitState();
        ScheduleHide();
        Screen.Focus();
    }

    void UpdateSharpening()
    {
        if(Screen.Effect==resizeBlur) return;
        if(framebuffer==null || !Sharpness.IsEnabled || sharpenLevel==0)
        {
            Screen.Effect=null;
            return;
        }
        sharpen??=new DesktopSharpen();
        sharpen.Strong=sharpenLevel==2;
        Screen.Effect=sharpen;
    }

    internal void LoadSharpenLevel(int? level)
    {
        sharpenLevel=level is 0 or 2 ? level.Value : 1;
        foreach(MenuItem item in Sharpness.Items)
            item.IsChecked=(string)item.Tag==sharpenLevel.ToString();
        UpdateSharpening();
    }

    void SetSharpenLevel(object sender,RoutedEventArgs e)
    {
        LoadSharpenLevel(int.Parse((string)((MenuItem)sender).Tag));
        SavePreference(Preference.SharpenLevel,sharpenLevel);
    }

    void StatsChanged(object sender,RoutedEventArgs e)
    {
        bool enabled=((MenuItem)sender).IsChecked;
        KeyboardStats.IsChecked=ShowStats.IsChecked=enabled;
        Stats.Visibility=enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    int noticeAge;
    void ResizeRemote(object sender,RoutedEventArgs e)
    {
        string[] size=((string)((MenuItem)sender).Tag).Split(',');
        (session as StandardSession)?.Resize(int.Parse(size[0]),int.Parse(size[1]));
    }

    readonly DispatcherTimer resizeDelay=new(){Interval=TimeSpan.FromMilliseconds(250)};
    int displayPercent=100;

    MacConnect.HP.DisplayMode ViewportMode(Size? saved=null)
    {
        var dpi=VisualTreeHelper.GetDpi(this);
        bool opening=Desktop.Visibility!=Visibility.Visible;
        var client=(FrameworkElement)Content;
        double width=opening ? client.ActualWidth : Viewport.ActualWidth;
        double height=opening ? client.ActualHeight-Toolbar.Height : Viewport.ActualHeight;
        if(saved is {} size)
        {
            var outer=ClampWindow(size);
            width=outer.Width-(ActualWidth-client.ActualWidth);
            height=outer.Height-(ActualHeight-client.ActualHeight)-Toolbar.Height;
        }
        return MacConnect.HP.DisplayMode.Fit((int)Math.Round(width*dpi.DpiScaleX),
            (int)Math.Round(height*dpi.DpiScaleY),displayPercent);
    }

    void ScheduleResize()
    {
        resizeDelay.Stop();
        if(session?.Display!=null && framebuffer!=null) resizeDelay.Start();
    }

    void ShowResolution(MacConnect.HP.DisplayMode requested,MacConnect.HP.DisplayMode? applied)
    {
        // The GPU surface is handed to WPF before the stream confirms the resize.
        Screen.Effect=applied==null ? resizeBlur : null;
        if(applied!=null) UpdateSharpening();
        var mode=applied??requested;
        ResolutionStatus.Text=applied==null ? "Resizing Mac display…" :
            applied==requested ? "Mac display resized" : "Mac selected";
        ResolutionSize.Text=$"{mode.Width} × {mode.Height}";
        ResolutionBadge.Visibility=Visibility.Visible;
        // Replacing the animation cancels any previous fade during rapid resizes.
        ResolutionBadge.BeginAnimation(OpacityProperty,applied==null ? null :
            new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(250)){BeginTime=TimeSpan.FromMilliseconds(1400)});
    }

    void UpdateScaleMenu()
    {
        foreach(MenuItem item in DisplayScale.Items)
            item.IsChecked=(string)item.Tag==displayPercent.ToString();
    }

    void SetDisplayScale(object sender,RoutedEventArgs e)
    {
        displayPercent=int.Parse((string)((MenuItem)sender).Tag);
        UpdateScaleMenu();
        ScheduleResize();
        SavePreference(Preference.DisplayScale,displayPercent);
    }

    int wheelSpeed;

    void LoadPreferences()
    {
        if(Preferences.Read(Preference.DisplayScale) is int scale &&
           DisplayScale.Items.Cast<MenuItem>().Any(item=>(string)item.Tag==scale.ToString()))
            displayPercent=scale;
        LoadSharpenLevel(Preferences.Read(Preference.SharpenLevel));
        SharedClipboard.IsChecked=Preferences.Read(Preference.SharedClipboard) is 1;
        LoadWheelSpeed(Preferences.Read(Preference.ScrollSpeed));
        UpdateScaleMenu();
    }

    void ToggleClipboard(object sender,RoutedEventArgs e)
    {
        if(session is not HighPerformanceSession owner) return;
        SavePreference(Preference.SharedClipboard,SharedClipboard.IsChecked ? 1 : 0);
        if(SharedClipboard.IsChecked) clipboard.Start(owner);
        else clipboard.Stop(unsubscribe:true);
    }

    internal void LoadWheelSpeed(int? saved)
    {
        wheelSpeed=saved is int speed && WheelSpeed.Items.Cast<MenuItem>().Any(item=>(string)item.Tag==speed.ToString())
            ? speed : 30;
        foreach(MenuItem item in WheelSpeed.Items)
        {
            item.IsCheckable=true;
            item.IsChecked=(string)item.Tag==wheelSpeed.ToString();
        }
    }

    void SetWheelSpeed(object sender,RoutedEventArgs e)
    {
        LoadWheelSpeed(int.Parse((string)((MenuItem)sender).Tag));
        SavePreference(Preference.ScrollSpeed,wheelSpeed);
    }

    void SavePreference(Preference key,int value)
    {
        if(!Preferences.Save(key,value))
            ShowNotice("Couldn’t save this setting. It will apply until you close Mac Connect.");
    }

    void ShowNotice(string message)
    {
        noticeAge=0;
        ResizeResult.Text=message;
    }

    internal void StartDisplay(Session owner,FrameBuffer frame,Computer mac,SavedWindow? saved=null)
    {
        session=owner;
        bool adaptive=owner.HighPerformance;
        if(owner is HighPerformanceSession video)
        {
            video.PresentSurface=surface=>Dispatcher.Invoke(()=>PresentSurface(video,surface),DispatcherPriority.Input);
            Screen.Source=bitmap=null;
        }
        else Screen.Source=bitmap=new(frame.Width,frame.Height,96,96,PixelFormats.Bgr32,null);
        PrepareEntrance();
        Desktop.Visibility=Visibility.Visible;
        BeginSizing();
        savedWindow=saved;
        framebuffer=frame;
        if(!adaptive) frame.Ready=QueuePaint;
        RemoteSize.IsEnabled=false;
        RemoteSize.Header=$"Remote resolution · {frame.Width} × {frame.Height}";
        ResizeResult.Text="";
        if(owner.Display is {} display)
            display.ResizeProgress=(requested,applied)=>Dispatcher.InvokeAsync(()=>{
                if(session==owner && framebuffer!=null) ShowResolution(requested,applied);
            });
        SharedClipboard.Visibility=adaptive ? Visibility.Visible : Visibility.Collapsed;
        if(owner is HighPerformanceSession hp && SharedClipboard.IsChecked) clipboard.Start(hp);
        FitButton.Visibility=FitWindow.Visibility=RemoteSize.Visibility=adaptive ? Visibility.Collapsed : Visibility.Visible;
        DisplayScale.Visibility=adaptive ? Visibility.Visible : Visibility.Collapsed;
        ScheduleResize();
        owner.LayoutChanged=(w,h,next,supported,error)=>Dispatcher.Invoke(()=>{
            if(session!=owner) return;
            RemoteSize.IsEnabled=supported;
            RemoteSize.Header=$"Remote resolution · {w} × {h}";
            noticeAge=0;
            ResizeResult.Text=error switch { 0=>"",4=>" Waiting for remote display… ",_=>" Remote resolution request declined " };
            if(framebuffer==next) return;
            if(framebuffer!=null) framebuffer.Ready=null;
            framebuffer=next;
            if(adaptive) return; // Keep the old surface until the new frame arrives.
            next.Ready=QueuePaint;
            hasFrame=false;
            Screen.Source=bitmap=new(w,h,96,96,PixelFormats.Bgr32,null);
            FitSession();
            UpdateSharpening();
        });
        DestinationTitle.Text=mac.Name==mac.Host ? mac.Host : $"{mac.Name}   ·   {mac.Host}";
        if(session?.HighPerformance==true) DestinationTitle.Text+="   ·   HEVC";
        Numbers.Text="Measuring…";
        RestoreSessionSize(saved?.Size,adaptive);
        if(CanAnimate) AnimateEntrance();
        else FinishTransition();
        UpdateSharpening();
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
        if(framebuffer.Present(bitmap)) FramePresented();
        else if(framebuffer.HasPendingPaint) CompositionTarget.Rendering+=Paint;
    }

    internal void EndDisplay()
    {
        if(framebuffer==null) return;
        CompositionTarget.Rendering-=Paint;
        SaveWindowSize();
        savedWindow=null;
        framebuffer.Ready=null;
        sample.Stop();
        clipboard.Stop();
        ResolutionBadge.Visibility=Visibility.Collapsed;
        ResolutionBadge.BeginAnimation(OpacityProperty,null);
        hide.Stop();
        if(fullscreen) ToggleFull(this,new RoutedEventArgs());
        Paint(null,EventArgs.Empty);
        CompositionTarget.Rendering-=Paint;
        framebuffer=null;
        resizeDelay.Stop();
        Screen.Effect=null;
        FinishTransition();
        ClearWaiting();
        RestoreLogin();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

public partial class MainWindow
{
    FrameBuffer? framebuffer;
    DesktopSharpen? sharpen;
    readonly BlurEffect resizeBlur=new(){Radius=10,RenderingBias=RenderingBias.Performance};
    bool clearBlurOnPaint;
    bool fullscreen;
    WindowState previous;
    readonly DispatcherTimer hide=new(){Interval=TimeSpan.FromMilliseconds(1100)};
    readonly DispatcherTimer sample=new(){Interval=TimeSpan.FromSeconds(1)};

    void SetupDesktop()
    {
        LoadPreferences();
        clipboardTimer.Tick+=(_,_)=>SendLocalClipboard();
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
        Screen.SizeChanged+=(_,_)=>UpdateSharpening();
        DpiChanged+=(_,_)=>Dispatcher.InvokeAsync(()=>{ FitSession(); ScheduleResize(); UpdateSharpening(); });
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
        if(session?.HighPerformance==true) return;
        var dpi=VisualTreeHelper.GetDpi(Screen);
        bool enlarged=bitmap!=null && framebuffer!=null &&
            Math.Round(Screen.ActualWidth*dpi.DpiScaleX)>bitmap.PixelWidth &&
            Math.Round(Screen.ActualHeight*dpi.DpiScaleY)>bitmap.PixelHeight;
        Screen.Effect=session?.HighPerformance==false && Sharpness.IsChecked && enlarged && RenderCapability.IsPixelShaderVersionSupported(2,0)
            ? (sharpen??=new DesktopSharpen()) : null;
    }

    void ToggleSharpness(object sender,RoutedEventArgs e)
    {
        UpdateSharpening();
        SavePreference(SharpnessKey,Sharpness.IsChecked ? 1 : 0);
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
        session?.Resize(int.Parse(size[0]),int.Parse(size[1]));
    }

    readonly DispatcherTimer resizeDelay=new(){Interval=TimeSpan.FromMilliseconds(250)};
    const string ScaleKey="DisplayScale";
    int displayPercent=100;

    MacConnect.HP.DisplayMode ViewportMode()
    {
        var dpi=VisualTreeHelper.GetDpi(this);
        bool opening=Desktop.Visibility!=Visibility.Visible;
        var client=(FrameworkElement)Content;
        double width=opening ? client.ActualWidth : Viewport.ActualWidth;
        double height=opening ? client.ActualHeight-Toolbar.Height : Viewport.ActualHeight;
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
        // Confirmation can reach the dispatcher ahead of the queued video paint.
        clearBlurOnPaint=applied!=null && framebuffer?.HasPendingPaint==true;
        Screen.Effect=applied==null || clearBlurOnPaint ? resizeBlur : null;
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
        SavePreference(ScaleKey,displayPercent);
    }

    const string Preferences=@"HKEY_CURRENT_USER\Software\MacConnect";
    const string SpeedKey="ScrollSpeed";
    const string SharpnessKey="Sharpness";
    const string ClipboardKey="SharedClipboard";
    int wheelSpeed=3;

    static bool PreferenceError(Exception ex) =>
        ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException;

    void LoadPreferences()
    {
        try
        {
            if(Registry.GetValue(Preferences,ScaleKey,null) is int scale &&
               DisplayScale.Items.Cast<MenuItem>().Any(item=>(string)item.Tag==scale.ToString()))
                displayPercent=scale;
            Sharpness.IsChecked=Registry.GetValue(Preferences,SharpnessKey,null) is not 0;
            SharedClipboard.IsChecked=Registry.GetValue(Preferences,ClipboardKey,null) is 1;
            if(Registry.GetValue(Preferences,SpeedKey,null) is int saved &&
               WheelSpeed.Items.Cast<MenuItem>().Any(item=>(string)item.Tag==saved.ToString()))
                wheelSpeed=saved;
        }
        catch(Exception ex) when(PreferenceError(ex)) { /* Keep the default on restricted PCs. */ }
        UpdateScaleMenu();
        UpdateWheelMenu();
    }

    void UpdateWheelMenu()
    {
        foreach(MenuItem item in WheelSpeed.Items)
        {
            item.IsCheckable=true;
            item.IsChecked=(string)item.Tag==wheelSpeed.ToString();
        }
    }

    void SetWheelSpeed(object sender,RoutedEventArgs e)
    {
        wheelSpeed=int.Parse((string)((MenuItem)sender).Tag);
        UpdateWheelMenu();
        SavePreference(SpeedKey,wheelSpeed);
    }

    void SavePreference(string key,int value)
    {
        try { Registry.SetValue(Preferences,key,value,RegistryValueKind.DWord); }
        catch(Exception ex) when(PreferenceError(ex))
        {
            noticeAge=0;
            ResizeResult.Text="Couldn’t save this setting. It will apply until you close Mac Connect.";
        }
    }

    internal void StartDisplay(Session owner,FrameBuffer frame,Computer mac)
    {
        session=owner;
        bitmap=new(frame.Width,frame.Height,96,96,PixelFormats.Bgr32,null);
        Screen.Source=bitmap;
        Login.Visibility=Visibility.Collapsed;
        Desktop.Visibility=Visibility.Visible;
        BeginSizing();
        framebuffer=frame;
        frame.Ready=QueuePaint;
        RemoteSize.IsEnabled=false;
        RemoteSize.Header=$"Remote resolution · {frame.Width} × {frame.Height}";
        ResizeResult.Text="";
        bool adaptive=owner.HighPerformance;
        if(owner.Display is {} display)
            display.ResizeProgress=(requested,applied)=>Dispatcher.InvokeAsync(()=>{
                if(session==owner && framebuffer!=null) ShowResolution(requested,applied);
            });
        SharedClipboard.Visibility=adaptive ? Visibility.Visible : Visibility.Collapsed;
        if(adaptive && SharedClipboard.IsChecked) StartClipboard(owner);
        Sharpness.Visibility=FitButton.Visibility=FitWindow.Visibility=RemoteSize.Visibility=adaptive ? Visibility.Collapsed : Visibility.Visible;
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
            next.Ready=QueuePaint;
            bitmap=new(w,h,96,96,PixelFormats.Bgr32,null);
            hasFrame=false;
            // Keep the previous picture visible until the new bitmap has pixels.
            if(!adaptive) Screen.Source=bitmap;
            FitSession();
            UpdateSharpening();
        });
        DestinationTitle.Text=mac.Name==mac.Host ? mac.Host : $"{mac.Name}   ·   {mac.Host}";
        if(session?.HighPerformance==true) DestinationTitle.Text+="   ·   HEVC";
        Numbers.Text="Measuring…";
        FitSession();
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
        if(framebuffer.Present(bitmap))
        {
            if(!hasFrame) Screen.Source=bitmap;
            hasFrame=true;
            if(clearBlurOnPaint)
            {
                clearBlurOnPaint=false;
                Screen.Effect=null;
            }
        }
        else if(framebuffer.HasPendingPaint) CompositionTarget.Rendering+=Paint;
    }

    internal void EndDisplay()
    {
        if(framebuffer==null) return;
        CompositionTarget.Rendering-=Paint;
        framebuffer.Ready=null;
        sample.Stop();
        StopClipboard();
        ResolutionBadge.Visibility=Visibility.Collapsed;
        ResolutionBadge.BeginAnimation(OpacityProperty,null);
        hide.Stop();
        if(fullscreen) ToggleFull(this,new RoutedEventArgs());
        Paint(null,EventArgs.Empty);
        CompositionTarget.Rendering-=Paint;
        framebuffer=null;
        resizeDelay.Stop();
        clearBlurOnPaint=false;
        Screen.Effect=null;
        RestoreLogin();
    }
}

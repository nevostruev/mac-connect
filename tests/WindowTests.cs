using MacConnect.HP;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Effects;
using System.Windows.Threading;

static class WindowTests
{
    internal static void Run()
    {
        Exception? failure=null;
        var thread=new Thread(()=>{
            try { CheckWindow(); }
            catch(Exception ex) { failure=ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if(!thread.Join(TimeSpan.FromSeconds(15))) throw new TimeoutException("WPF tests stalled");
        if(failure!=null) throw new Exception("WPF test failed",failure);
    }

    static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
    }

    static void CheckWindow()
    {
        var mac=new Computer("Test","office.local",5900);
        string key=SavedWindow.Id(mac,"user",true);
        Check(key==SavedWindow.Id(mac with {Host="OFFICE.local",Name="Renamed"},"user",true) &&
            key!=SavedWindow.Id(mac,"other",true) && key!=SavedWindow.Id(mac,"user",false) &&
            key!=SavedWindow.Id(mac with {Port=5901},"user",true),"session identity");
        var saved=new Size(1350,811);
        Check(SavedWindow.Decode(SavedWindow.Encode(saved))==saved && SavedWindow.Decode(-1L)==null &&
            SavedWindow.Decode("invalid")==null,"window preference");
        var work=new WindowRect{Left=-1920,Right=0,Top=0,Bottom=1080};
        var centered=SessionSize.Center(work,work,1350,811);
        Check(centered.Width==1350 && centered.Height==811 && centered.Left==-1635,"center");
        Check(SessionSize.Center(work,work,3840,2160).Equals(work),"smaller monitor");
        Console.WriteLine("PASS: per-session window identity, size round trip and work area bounds");

        var w=new MainWindow();
        var speeds=w.WheelSpeed.Items.Cast<System.Windows.Controls.MenuItem>().ToArray();
        Check(speeds.Select(item=>(string)item.Tag).SequenceEqual(new[]{"5","15","30","50","100"}),"wheel presets");
        foreach(int? savedSpeed in new int?[]{null,3,20,5,15,30,50,100})
        {
            w.LoadWheelSpeed(savedSpeed);
            var expected=savedSpeed is null or 3 or 20 ? 30 : savedSpeed;
            Check((string)speeds.Single(item=>item.IsChecked).Tag==expected.ToString(),"wheel selection");
        }
        Console.WriteLine("PASS: five scroll presets, saved selection and Medium default");
        // No Show(), network connection, preference writes or real clipboard changes.
        Check(w.VideoMode.IsSelected==AppleStream.Installed && w.StandardMode.IsSelected!=AppleStream.Installed,
            "startup connection mode");
        w.SelectDefaultMode(false);
        Check(w.StandardMode.IsSelected && !w.VideoMode.IsEnabled && w.TrustNotice.Text.Contains("unencrypted"),
            "Standard without NVIDIA libraries");
        w.SelectDefaultMode(true);
        Check(w.VideoMode.IsEnabled && w.VideoMode.IsSelected && w.TrustNotice.Text.Contains("Encrypted video"),
            "HEVC default");
        w.ConnectionMode.SelectedItem=w.StandardMode;
        Check(!w.VideoMode.IsSelected && w.TrustNotice.Text.Contains("unencrypted"),"manual Standard selection");
        Console.WriteLine("PASS: HEVC default, missing driver fallback and manual mode selection");
        var warning=new TrustWindow(mac);
        Check(warning.SkipWarning.Visibility==Visibility.Visible && warning.SkipWarning.IsChecked==false &&
            warning.Cancel.IsDefault && warning.Cancel.IsCancel && warning.CurrentKey.Visibility==Visibility.Collapsed,
            "ARD warning defaults to cancel");
        warning.Close();
        var firstUse=new TrustWindow(mac,TrustTests.Pin,false);
        Check(firstUse.SkipWarning.Visibility==Visibility.Collapsed && firstUse.Cancel.IsDefault &&
            firstUse.Trust.Visibility==Visibility.Visible && firstUse.NewKey.Text=="SHA256:"+TrustTests.Pin,
            "HEVC first use");
        firstUse.Close();
        var changed=new TrustWindow(mac,TrustTests.Pin,true,"previous");
        Check(changed.Trust.Visibility==Visibility.Collapsed && changed.Previous.Visibility==Visibility.Visible &&
            changed.SkipWarning.Visibility==Visibility.Collapsed,"changed key cannot be accepted or suppressed");
        changed.Close();
        Console.WriteLine("PASS: ARD warning, first-use confirmation and blocking identity dialog");
        w.SharedClipboard.IsChecked=false;
        var mode=DisplayMode.Fit(1280,720,100);
        var display=new DynamicDisplay(mode);
        using var owner=new HighPerformanceSession(display);
        var first=new FrameBuffer(4,4);
        w.StartDisplay(owner,first,new Computer("Test","localhost",5900));
        void Drain()=>w.Dispatcher.Invoke(()=>{},DispatcherPriority.Background);
        Drain();
        Check(w.Screen.Source==null && first.Ready==null && owner.PresentSurface!=null,"GPU only");
        var bounds=new Rect(0,0,960,540+w.Toolbar.Height);
        var card=new Rect(48,115,240,135);
        var start=MainWindow.EntranceTransform(bounds.Size,card);
        Check(Rect.Transform(bounds,start)==card,"desktop starts at selected preview");
        var center=new Point(bounds.Width/2,bounds.Height/2);
        var manual=MainWindow.EntranceTransform(bounds.Size,Rect.Empty);
        Check(manual.Transform(center)==center && manual.M11<1 && manual.M11==manual.M22,"centered manual entry");
        w.Desktop.Measure(bounds.Size);
        w.Desktop.Arrange(bounds);
        w.Desktop.UpdateLayout();
        var toolbarBottom=w.Toolbar.TranslatePoint(new Point(0,w.Toolbar.ActualHeight),w.Desktop).Y;
        var viewportTop=w.Viewport.TranslatePoint(new Point(0,0),w.Desktop).Y;
        Check(toolbarBottom==viewportTop,"toolbar and viewport must meet");
        Check(w.Screen.Focusable && w.Screen.FocusVisualStyle==null,"desktop must accept keyboard focus without drawing an outline");
        Console.WriteLine("PASS: flush toolbar edge and focusable desktop without a focus outline");
        Check(w.ClipboardButton.Visibility==Visibility.Visible && w.FitButton.Visibility==Visibility.Collapsed,"HEVC tools");
        Check(w.More.ContextMenu.Items.Contains(w.Sharpness) && w.Sharpness.Visibility==Visibility.Visible &&
            w.Sharpness.Items.Count==3,"Sharpen menu in HEVC");
        var levels=w.Sharpness.Items.Cast<System.Windows.Controls.MenuItem>().ToArray();
        foreach(int? level in new int?[]{0,1,2,99,null})
        {
            w.LoadSharpenLevel(level);
            int expected=level is 0 or 2 ? level.Value : 1;
            Check(levels[expected]==levels.Single(item=>item.IsChecked),"selected sharpening level");
        }
        Check((w.Screen.Effect is DesktopSharpen { Strong:false })==w.Sharpness.IsEnabled,"Normal default");
        w.LoadSharpenLevel(0);
        Check(w.Screen.Effect==null,"disable HEVC sharpening");
        w.LoadSharpenLevel(2);
        Check((w.Screen.Effect is DesktopSharpen { Strong:true })==w.Sharpness.IsEnabled,"enable HEVC sharpening");
        w.LoadSharpenLevel(1);
        Check((w.Screen.Effect is DesktopSharpen { Strong:false })==w.Sharpness.IsEnabled,"return to Normal");
        using(var gpu=new GpuPresenter())
        {
            try
            {
                gpu.Render(0,4,4,5,false);
                throw new Exception("Accepted unsupported GPU pitch");
            }
            catch(System.IO.InvalidDataException) { }
        }
        Console.WriteLine("PASS: GPU-only HEVC display and row alignment validation");

        w.ClipboardButton.SetCurrentValue(ToggleButton.IsCheckedProperty,true);
        Check(w.SharedClipboard.IsChecked && w.ClipboardButton.Background==SystemColors.HighlightBrush,"toolbar to menu");
        w.SharedClipboard.IsChecked=false;
        Check(w.ClipboardButton.IsChecked==false,"menu to toolbar");
        Console.WriteLine("PASS: clipboard toolbar visibility, highlight and two-way binding");

        var sync=new ClipboardSync(w.Dispatcher,message=>throw new Exception(message));
        sync.Start(owner);
        var board=owner.Pasteboard;
        Check(board.Changed!=null && board.Received!=null,"subscribed");
        board.Changed!();
        sync.Stop(unsubscribe:true);
        sync.Start(owner);
        Drain();
        Check(board.Pending==0,"queued callback from previous subscription");
        sync.Stop();
        Check(board.Changed==null && board.Received==null && sync.PreparePaste(),"unsubscribed");
        Console.WriteLine("PASS: clipboard subscription cleanup and stale notification isolation");

        var original=new System.Windows.Interop.D3DImage();
        w.Screen.Source=original;
        var target=DisplayMode.Fit(1600,900,100);
        display.ResizeSent(target);
        Drain();
        Check(w.Screen.Effect is BlurEffect && w.ResolutionBadge.Effect==null,"blur scope");
        w.LoadSharpenLevel(0);
        w.LoadSharpenLevel(2);
        Check(w.Screen.Effect is BlurEffect,"resize feedback takes priority");
        foreach(bool full in new[]{false,true})
        foreach(bool stats in new[]{false,true})
        {
            w.Viewport.Margin=new Thickness(0,full?0:44,0,0);
            w.Stats.Visibility=stats ? Visibility.Visible : Visibility.Collapsed;
            var size=new Size(full?1920:720,full?1080:470);
            w.Desktop.Measure(size);
            w.Desktop.Arrange(new Rect(size));
            w.Desktop.UpdateLayout();
            var badge=w.ResolutionBadge;
            var top=badge.TranslatePoint(new Point(badge.ActualWidth/2,0),w.Desktop);
            Check(badge.Visibility==Visibility.Visible && !badge.IsHitTestVisible &&
                Math.Abs(top.X-size.Width/2)<1 &&
                Math.Abs(top.Y-w.Toolbar.ActualHeight-12-(stats?w.Stats.ActualHeight+12:0))<1,$"badge placement stats={stats} hit={badge.IsHitTestVisible} {size} {top} {badge.Visibility} {w.Toolbar.ActualHeight} {w.Stats.ActualHeight}");
        }
        var next=new FrameBuffer(8,8);
        owner.LayoutChanged!(8,8,next,false,0);
        Check(w.Screen.Source==original,"retained desktop");
        display.Presented(target);
        Drain();
        Check((w.Screen.Effect is DesktopSharpen { Strong:true })==w.Sharpness.IsEnabled,"restore sharpening after resize");
        w.LoadSharpenLevel(0);
        display.ResizeSent(mode);
        display.Presented(target);
        Drain();
        Check(w.Screen.Effect==null,"unchanged layout");
        w.EndDisplay();
        Check(w.Waiting.Visibility==Visibility.Collapsed && w.PreviewImage.Source==null,"disconnect before first frame");
        Console.WriteLine("PASS: resize badge placement, retained image, blur and confirmation");

        using var standard=new StandardSession();
        var ard=new FrameBuffer(4,4);
        w.StartDisplay(standard,ard,new Computer("Test","localhost",5900));
        Check(w.Waiting.Visibility==Visibility.Visible,"cover blank framebuffer");
        ard.Put(0,0,4,4,new int[16]);
        ard.Updated();
        Drain();
        Check(w.Screen.Source is System.Windows.Media.Imaging.WriteableBitmap && !ard.HasPendingPaint,"ARD paint");
        Check(w.Waiting.Visibility==Visibility.Collapsed,"reveal first frame");
        foreach(var routed in new[]{System.Windows.Input.Mouse.PreviewMouseDownEvent,System.Windows.Input.Mouse.PreviewMouseUpEvent})
        {
            var side=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,
                System.Windows.Input.MouseButton.XButton1) { RoutedEvent=routed };
            w.Screen.RaiseEvent(side);
            Check(side.Handled && !w.Screen.IsMouseCaptured,"consume side buttons before pointer capture");
        }
        Check(w.ClipboardButton.Visibility==Visibility.Collapsed && w.FitButton.Visibility==Visibility.Visible,"ARD tools");
        Check(w.Sharpness.Visibility==Visibility.Visible && w.Screen.Effect==null,"Sharpen menu in Standard");
        w.LoadSharpenLevel(2);
        Check((w.Screen.Effect is DesktopSharpen { Strong:true })==w.Sharpness.IsEnabled,"enable Standard sharpening");
        Console.WriteLine("PASS: Sharpen levels in both modes and resize blur priority");
        w.Desktop.Measure(bounds.Size);
        w.Desktop.Arrange(bounds);
        void WaitForAnimation(Task done)
        {
            Check(!done.IsCompleted,"animation started");
            var pump=new DispatcherFrame();
            done.GetAwaiter().OnCompleted(()=>w.Dispatcher.InvokeAsync(()=>pump.Continue=false));
            Dispatcher.PushFrame(pump);
            done.GetAwaiter().GetResult();
        }
        var entrance=w.AnimateEntrance();
        Check(w.Lift.Visibility==Visibility.Visible && w.Lift.Background==SystemColors.ControlBrush,
            "system toolbar color during entrance");
        WaitForAnimation(entrance);
        Check(w.Desktop.RenderTransform.Value.IsIdentity && w.Desktop.Opacity==1 &&
            w.Lift.Visibility==Visibility.Collapsed && w.Login.IsHitTestVisible &&
            w.Login.Visibility==Visibility.Collapsed,"entrance cleanup");

        // Physical pixels on a second monitor at 150%, left of the original library.
        var moved=new Rect(-1800,270,1440,810);
        var destination=new Rect(176,280,240,135);
        var transform=MainWindow.ReturnTransform(moved,destination);
        var frame=new System.Windows.Controls.Border { Width=moved.Width,Height=moved.Height };
        WaitForAnimation(MainWindow.Animate(frame,transform,true));
        var landed=Rect.Transform(new Rect(moved.Size),frame.RenderTransform.Value);
        landed.Offset(moved.X,moved.Y);
        Check((landed.TopLeft-destination.TopLeft).Length<.01 &&
            (landed.BottomRight-destination.BottomRight).Length<.01,$"return to original screen coordinates {landed}");
        Check(frame.Opacity<.001,$"return fade {frame.Opacity}");
        var shifted=MainWindow.ReturnTransform(new Rect(550,320,960,540),destination);
        Check(shifted.OffsetX==-374 && shifted.OffsetY==-40,"return after moving down and right");
        Console.WriteLine("PASS: card and manual transitions, first frame, disconnect and animation cleanup");
        w.EndDisplay();
        w.Close();
    }
}

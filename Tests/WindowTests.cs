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
        // No Show(), network connection, preference writes or real clipboard changes.
        w.SharedClipboard.IsChecked=false;
        var mode=DisplayMode.Fit(1280,720,100);
        var display=new DynamicDisplay(mode);
        using var owner=new HighPerformanceSession(display);
        var first=new FrameBuffer(4,4);
        w.StartDisplay(owner,first,new Computer("Test","localhost",5900));
        void Drain()=>w.Dispatcher.Invoke(()=>{},DispatcherPriority.Background);
        first.PublishVideo(new int[16]);
        Drain();
        Check(w.ClipboardButton.Visibility==Visibility.Visible && w.FitButton.Visibility==Visibility.Collapsed,"HEVC tools");
        Check(w.VideoRenderer.Visibility==Visibility.Visible,"renderer selector");
        w.SelectRenderer(owner,true);
        Check(w.GpuRenderer.IsChecked && !w.BitmapRenderer.IsChecked && owner.Renderer.UseGpu,"GPU selection");
        using(var gpu=new GpuPresenter(owner.Renderer))
            Check(!gpu.TryPresent(0,4,4,5,false),"unsupported pitch must fall back before loading CUDA");
        Drain();
        Check(!owner.Renderer.UseGpu && w.BitmapRenderer.IsChecked && !w.GpuRenderer.IsChecked &&
            w.ResizeResult.Text.Contains("Bitmap"),"bitmap fallback");
        Console.WriteLine("PASS: live renderer selection and automatic bitmap fallback");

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

        var original=w.Screen.Source;
        var target=DisplayMode.Fit(1600,900,100);
        display.ResizeSent(target);
        Drain();
        Check(w.Screen.Effect is BlurEffect && w.ResolutionBadge.Effect==null,"blur scope");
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
        next.PublishVideo(new int[64]);
        display.Presented(target);
        Drain();
        Check(w.Screen.Source.Width==8 && w.Screen.Effect==null,"new frame");
        display.ResizeSent(mode);
        display.Presented(target);
        Drain();
        Check(w.Screen.Effect==null,"unchanged layout");
        w.EndDisplay();
        Console.WriteLine("PASS: resize badge placement, retained image, blur and first paint");

        using var standard=new StandardSession();
        w.StartDisplay(standard,new FrameBuffer(4,4),new Computer("Test","localhost",5900));
        Check(w.VideoRenderer.Visibility==Visibility.Collapsed && w.ClipboardButton.Visibility==Visibility.Collapsed && w.FitButton.Visibility==Visibility.Visible,"ARD tools");
        w.EndDisplay();
        w.Close();
    }
}

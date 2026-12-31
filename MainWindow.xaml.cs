using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text;

public partial class MainWindow : Window
{
    [STAThread]
    public static void Main() => new Application().Run(new MainWindow());

    Session? session;
    WriteableBitmap? bitmap;
    readonly HashSet<int> held = [];
    int x,y,mask;

    public MainWindow()
    {
        InitializeComponent();
        Browse.Click += async (_,_)=>await FindComputers();
        Computers.SelectionChanged += (_,_)=>{
            if(Computers.SelectedItem is not Computer computer) return;
            Host.Text=computer.Host;
            Port.Text=computer.Port.ToString();
            Password.Clear();
            Computers.Visibility=Visibility.Collapsed;
            Status.Text="Verify the destination before signing in.";
            if(User.Text.Length==0) User.Focus(); else Password.Focus();
        };
        Loaded += (_,_)=>Host.Focus();
        Closed += (_,_)=>session?.Dispose();
        Connect.Click += async (_,_)=>await Open();
        Disconnect.Click += (_,_)=>Stop();
        Deactivated += (_,_)=>Release();
        Screen.MouseMove += (_,e)=>Move(e);
        Screen.MouseDown += (_,e)=>{ Screen.CaptureMouse(); Move(e); };
        Screen.MouseUp += (_,e)=>{ Move(e); if(mask==0) Screen.ReleaseMouseCapture(); };
        Screen.MouseWheel += (_,e)=>{ Move(e); session?.Pointer(mask|(e.Delta>0?8:16),x,y); session?.Pointer(mask,x,y); };
        Screen.PreviewKeyDown += (_,e)=>KeyboardEvent(e,true);
        Screen.PreviewKeyUp += (_,e)=>KeyboardEvent(e,false);
    }

    async Task FindComputers()
    {
        Browse.IsEnabled=Connect.IsEnabled=false;
        Computers.Visibility=Visibility.Collapsed;
        Computers.ItemsSource=null;
        Status.Text="Looking for shared screens on this network…";
        try
        {
            var found=await Task.Run(Discovery.Find).WaitAsync(TimeSpan.FromSeconds(10));
            Computers.ItemsSource=found;
            Computers.Visibility=found.Count>0 ? Visibility.Visible : Visibility.Collapsed;
            Status.Text=found.Count>0 ? "Select a computer to fill in its address and port."
                : "No shared screens found. Check Screen Sharing or enter the address manually.";
        }
        catch(TimeoutException) { Status.Text="Discovery timed out. Try again or enter the address manually."; }
        catch(Exception ex) { Status.Text="Discovery failed. "+ex.GetBaseException().Message; }
        finally { Browse.IsEnabled=Connect.IsEnabled=true; }
    }

    void Stop()
    {
        Connect.IsEnabled=false; session?.Dispose();
        session=null;
    }

    async Task Open()
    {
        if(session!=null) { Stop(); return; }
        if(!int.TryParse(Port.Text,out int port) || port is <1 or >65535 ||
           string.IsNullOrWhiteSpace(Host.Text) || string.IsNullOrWhiteSpace(User.Text) || Password.Password.Length==0)
        { Status.Text="Enter a host, valid port, username and password."; return; }
        Browse.IsEnabled=false;
        Computers.Visibility=Visibility.Collapsed;
        var current = session = new Session();
        var password = Encoding.UTF8.GetBytes(Password.Password);
        Password.Clear();
        Connect.Content="Cancel";
        Connect.IsDefault=false;
        Status.Text="Connecting…";
        var host=Host.Text.Trim();
        var user=User.Text.Trim();
        try
        {
            await Task.Run(()=>current.Run(host,port,user,password,
                (w,h)=>Dispatcher.Invoke(()=>{
                    bitmap=new(w,h,96,96,PixelFormats.Bgr32,null);
                    Screen.Source=bitmap;
                    Login.Visibility=Visibility.Collapsed;
                    Desktop.Visibility=Visibility.Visible;
                    Title=host+" · Mac Connect";
                    Screen.Focus();
                }),
                (a,b,w,h,data)=>Dispatcher.Invoke(()=>bitmap!.WritePixels(new Int32Rect(a,b,w,h),data,w*4,0))));
        }
        catch(Exception ex) { Status.Text=session==null?"Disconnected":ex is System.IO.EndOfStreamException?"Mac closed the connection.":ex.Message; }
        finally
        {
            current.Dispose();
            session=null;
            held.Clear();
            mask=0;
            Screen.ReleaseMouseCapture();
            Screen.Source=bitmap=null;
            Desktop.Visibility=Visibility.Collapsed;
            Login.Visibility=Visibility.Visible;
            Title="Mac Connect";
            Connect.Content="Connect";
            Browse.IsEnabled=Connect.IsEnabled=true; Connect.IsDefault=true;
            Password.Focus();
        }
    }

    void Move(MouseEventArgs e)
    {
        if(bitmap==null || Screen.ActualWidth<=0 || Screen.ActualHeight<=0) return;
        var p=e.GetPosition(Screen);
        x=Math.Clamp((int)(p.X*bitmap.PixelWidth/Screen.ActualWidth),0,bitmap.PixelWidth-1);
        y=Math.Clamp((int)(p.Y*bitmap.PixelHeight/Screen.ActualHeight),0,bitmap.PixelHeight-1);
        mask=(int)e.LeftButton | ((int)e.MiddleButton<<1) | ((int)e.RightButton<<2);
        session?.Pointer(mask,x,y);
    }

    void Release()
    {
        foreach(int k in held) session?.KeyEvent(k,false);
        held.Clear();
        if(mask!=0) session?.Pointer(0,x,y);
        mask=0;
        Screen.ReleaseMouseCapture();
    }

    void KeyboardEvent(KeyEventArgs e,bool down)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        int symbol=key switch
        {
            >=Key.A and <=Key.Z => 'a'+(key-Key.A),
            >=Key.D0 and <=Key.D9 => '0'+(key-Key.D0),
            >=Key.NumPad0 and <=Key.NumPad9 => '0'+(key-Key.NumPad0),
            >=Key.F1 and <=Key.F12 => 0xffbe+(key-Key.F1),
            Key.LeftCtrl=>0xffe7, Key.RightCtrl=>0xffe4, Key.LeftAlt=>0xffe9, Key.RightAlt=>0xffea,
            Key.LeftShift=>0xffe1, Key.RightShift=>0xffe2,
            Key.Enter=>0xff0d, Key.Back=>0xff08, Key.Tab=>0xff09, Key.Escape=>0xff1b,
            Key.Delete=>0xffff, Key.Space=>32, Key.Home=>0xff50, Key.End=>0xff57,
            Key.PageUp=>0xff55, Key.PageDown=>0xff56,
            Key.Left=>0xff51, Key.Up=>0xff52, Key.Right=>0xff53, Key.Down=>0xff54,
            Key.OemMinus=>'-', Key.OemPlus=>'=', Key.OemComma=>',', Key.OemPeriod=>'.',
            Key.Oem1=>';', Key.Oem2=>'/', Key.Oem3=>96, Key.Oem4=>'[', Key.Oem5=>92, Key.Oem6=>']', Key.Oem7=>39,
            _=>0
        };
        if(symbol==0) return;
        e.Handled=true;
        if(down) held.Add(symbol);
        else if(!held.Remove(symbol)) return;
        session?.KeyEvent(symbol,down);
    }
}



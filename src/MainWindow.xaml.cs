using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text;

public partial class MainWindow : Window
{
    [STAThread]
    public static void Main() => SingleInstance.Run(()=>new MainWindow());

    Session? session;
    readonly ClipboardSync clipboard;
    WriteableBitmap? bitmap;
    readonly Dictionary<Key,int> held = [];
    int x,y,mask;

    public MainWindow()
    {
        InitializeComponent();
        clipboard=new(Dispatcher,ShowNotice);
        string standardNotice=TrustNotice.Text;
        ConnectionMode.SelectionChanged+=(_,_)=>TrustNotice.Text=VideoMode.IsSelected
            ? "Encrypted video and input. Verify the fingerprint on first use. The Mac display may go blank and windows may move."
            : standardNotice;
        SelectDefaultMode(MacConnect.HP.AppleStream.Installed);
        SetupLibrary();
        SetupDesktop();
        Closing += (_,_)=>{ SaveWindowSize(); Paint(null,EventArgs.Empty); SavePreview(); };
        Closed += (_,_)=>session?.Dispose();
        Connect.Click += async (_,_)=>await Open();
        Disconnect.Click += (_,_)=>Stop();
        Deactivated += (_,_)=>Release();
        Screen.MouseMove += (_,e)=>Move(e);
        Screen.PreviewMouseDown += NavigationButton;
        Screen.PreviewMouseUp += NavigationButton;
        Screen.MouseDown += (_,e)=>{ Screen.CaptureMouse(); Move(e); };
        Screen.MouseUp += (_,e)=>{ Move(e); if(mask==0) Screen.ReleaseMouseCapture(); };
        Screen.MouseWheel += (_,e)=>{
            Move(e);
            session?.Scroll(e.Delta,wheelSpeed,mask,x,y);
            e.Handled=true;
        };
        Screen.PreviewKeyDown += (_,e)=>KeyboardEvent(e,true);
        Screen.PreviewKeyUp += (_,e)=>KeyboardEvent(e,false);
    }

    internal void SelectDefaultMode(bool hevcAvailable)
    {
        VideoMode.IsEnabled=hevcAvailable;
        ConnectionMode.SelectedItem=hevcAvailable ? VideoMode : StandardMode;
    }

    void Stop()
    {
        clipboard.Stop();
        Connect.IsEnabled=false; session?.Dispose();
        session=null;
    }

    async Task Open()
    {
        if(session!=null) { Stop(); return; }
        if(!int.TryParse(Port.Text,out int port) || port is <1 or >65535 ||
           string.IsNullOrWhiteSpace(Host.Text) || string.IsNullOrWhiteSpace(User.Text))
        { Status.Text="Enter a host, valid port and username."; return; }
        var account=Account();
        var typed=Password.Password.Length>0;
        bool remember=Remember.IsChecked==true;
        if(!typed && (account==null || !remember))
        { Status.Text="Enter a password."; Password.Focus(); return; }
        var mac=Destination(port);
        bool adaptive=VideoMode.IsSelected;
        if(!adaptive && Preferences.Read(Preference.SkipArdWarning)!=1)
        {
            var warning=new TrustWindow(mac){Owner=this};
            if(warning.ShowDialog()!=true) return;
            if(warning.SkipWarning.IsChecked==true && !Preferences.Save(Preference.SkipArdWarning,1))
                MessageBox.Show(this,"Couldn’t save the preference. This warning will appear again.","Mac Connect");
        }
        byte[]? password=typed ? Encoding.UTF8.GetBytes(Password.Password) : null;
        var pending=typed && remember ? password!.ToArray() : null;
        var saved=SavedWindow.Load(mac,User.Text.Trim(),adaptive);
        string? saveError=null;
        Library.IsEnabled=Fields.IsEnabled=false;
        Session current=session=adaptive ? new HighPerformanceSession(new(ViewportMode(saved.Size))) {
            SavedFingerprint=account?.Fingerprint,
            ConfirmFirstUse=pin=>Dispatcher.Invoke(()=>session!=null && IsVisible &&
                new TrustWindow(mac,pin,remember){Owner=this}.ShowDialog()==true)
        } : new StandardSession();
        using var cursors=new MacConnect.HP.CursorCache();
        current.CursorChanged=(id,image)=>Dispatcher.InvokeAsync(()=>{
            if(current==session) Screen.Cursor=cursors.Select(id,image);
        });
        Password.Clear();
        Connect.Content="Cancel";
        Connect.IsDefault=false;
        Status.Text="Connecting…";
        var host=Host.Text.Trim();
        var user=User.Text.Trim();
        try
        {
            // Let WPF paint the card and Cancel button before the credential lookup.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            if(current!=session) { Status.Text="Disconnected"; return; }
            if(password==null)
            {
                try { password=await Task.Run(()=>Vault.Read(account!)); }
                catch(Exception ex) { Status.Text=ex.Message; return; }
                if(current!=session) { Status.Text="Disconnected"; return; }
            }
            await Task.Run(()=>current.Run(host,port,user,password,
                (w,h,frame)=>Dispatcher.Invoke(()=>{
                    if(current!=session) return;
                    string? pin=(current as HighPerformanceSession)?.AcceptedFingerprint;
                    if(remember)
                    {
                        try
                        {
                            if(pending!=null)
                            {
                                account??=Vault.Create(mac,user);
                                if(pin!=null) account=account with {Fingerprint=pin};
                                Vault.Save(account,pending);
                            }
                            else if(account is {Fingerprint:null} && pin!=null)
                                account=Vault.Pin(account,pin);
                        }
                        catch(Exception ex)
                        {
                            account=null;
                            saveError="Could not save account or fingerprint. "+ex.Message;
                            MessageBox.Show(this,saveError,"Mac Connect",MessageBoxButton.OK,MessageBoxImage.Warning);
                        }
                        finally { if(pending!=null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(pending); }
                    }
                    previewAccount=remember ? account : null;
                    StartDisplay(current,frame,mac,saved);
                    Screen.Focus();
                })));
            Status.Text="Disconnected";
        }
        catch(MacConnect.HP.HostKeyChanged ex)
        {
            Status.Text=ex.Message;
            if(current==session && IsVisible)
                new TrustWindow(mac,ex.Received,remember,ex.Expected){Owner=this}.ShowDialog();
        }
        catch(OperationCanceledException ex) { Status.Text=session==null ? "Disconnected" : ex.Message; }
        catch(Exception ex)
        {
            var reason=ex is System.IO.EndOfStreamException ? "Mac closed the connection." : ex.Message;
            if(current.HighPerformance && ex is not MacConnect.HP.MediaPortBusyException && !reason.Contains("Standard"))
                reason+=" Try Standard (ARD) for compatibility.";
            Status.Text=session==null ? "Disconnected" : reason;
        }
        finally
        {
            if(password!=null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(password);
            if(pending!=null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(pending);
            var from=framebuffer!=null && hasFrame && CanAnimate
                ? ScreenBounds(Desktop,new Rect(Desktop.RenderSize)) : Rect.Empty;
            double bar=from.IsEmpty ? 0 : Viewport.PointToScreen(new Point()).Y-from.Top;
            EndDisplay();
            SavePreview();
            current.Dispose();
            session=null;
            held.Clear();
            mask=0;
            Screen.ReleaseMouseCapture();
            Screen.Cursor=null;
            if(from.Width>0 && from.Height>0 && CanAnimate)
            {
                Connect.IsEnabled=false;
                await AnimateReturn(from,bar);
            }
            Screen.Source=bitmap=null;
            ReleaseSurface();
            Desktop.Visibility=Visibility.Collapsed;
            Login.Visibility=Visibility.Visible;
            Connect.Content="Connect";
            Library.IsEnabled=Fields.IsEnabled=Connect.IsEnabled=true;
            RefreshCards();
            if(saveError!=null) Status.Text=saveError; Connect.IsDefault=true;
            Password.Focus();
        }
    }

    void NavigationButton(object sender,MouseButtonEventArgs e)
    {
        if(session==null || framebuffer==null) return;
        // A drag can deliver buttons to the captured screen even outside its bounds.
        if(Screen.IsMouseCaptured && !new Rect(Screen.RenderSize).Contains(e.GetPosition(Screen))) return;
        e.Handled=HandleNavigation(e.ChangedButton,e.RoutedEvent==Mouse.PreviewMouseDownEvent,held.Values,session.KeyEvent);
    }

    internal static bool HandleNavigation(MouseButton button,bool down,IEnumerable<int> held,Action<int,bool> send)
    {
        if(button is not (MouseButton.XButton1 or MouseButton.XButton2)) return false;
        // Consume both edges, but send one complete shortcut on press.
        const int command=0xffe7;
        int bracket=button==MouseButton.XButton1 ? '[' : ']';
        if(!down || held.Contains(bracket)) return true;
        bool pressCommand=!held.Contains(command);
        if(pressCommand) send(command,true);
        send(bracket,true);
        send(bracket,false);
        if(pressCommand) send(command,false);
        return true;
    }

    void Move(MouseEventArgs e)
    {
        if(framebuffer==null || Screen.ActualWidth<=0 || Screen.ActualHeight<=0) return;
        var p=e.GetPosition(Screen);
        var layout=session?.Display?.Actual;
        int width=layout?.Width ?? framebuffer.Width, height=layout?.Height ?? framebuffer.Height;
        x=Math.Clamp((int)(p.X*width/Screen.ActualWidth),0,width-1);
        y=Math.Clamp((int)(p.Y*height/Screen.ActualHeight),0,height-1);
        mask=(int)e.LeftButton | ((int)e.MiddleButton<<1) | ((int)e.RightButton<<2);
        session?.Pointer(mask,x,y);
    }

    void Release()
    {
        foreach(int k in held.Values) session?.KeyEvent(k,false);
        held.Clear();
        if(mask!=0) session?.Pointer(0,x,y);
        mask=0;
        Screen.ReleaseMouseCapture();
    }

    void KeyboardEvent(KeyEventArgs e,bool down)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(down && key==Key.V && Keyboard.IsKeyDown(Key.LeftCtrl) && !clipboard.PreparePaste())
        {
            e.Handled=true;
            return;
        }
        if(session!=null)
            e.Handled=HandleKey(key,down,(Keyboard.Modifiers&ModifierKeys.Shift)!=0,
                Keyboard.IsKeyToggled(Key.CapsLock),held,session.KeyEvent);
    }

    internal static bool HandleKey(Key key,bool down,bool shift,bool caps,Dictionary<Key,int> pressed,Action<int,bool> send)
    {
        // RFB uses the resulting character as the keysym, even with Shift down.
        // Match key-up to the original symbol if the modifiers changed first.
        if(!down)
        {
            if(!pressed.Remove(key,out int original)) return false;
            send(original,false);
            return true;
        }
        int symbol=key switch
        {
            >=Key.A and <=Key.Z => ((shift^caps) ? 'A' : 'a')+(key-Key.A),
            >=Key.D0 and <=Key.D9 => (shift ? ")!@#$%^&*(" : "0123456789")[key-Key.D0],
            >=Key.NumPad0 and <=Key.NumPad9 => '0'+(key-Key.NumPad0),
            >=Key.F1 and <=Key.F12 => 0xffbe+(key-Key.F1),
            Key.LeftCtrl=>0xffe7, Key.RightCtrl=>0xffe4, Key.LeftAlt=>0xffe9, Key.RightAlt=>0xffea,
            Key.LeftShift=>0xffe1, Key.RightShift=>0xffe2,
            Key.Enter=>0xff0d, Key.Back=>0xff08, Key.Tab=>0xff09, Key.Escape=>0xff1b,
            Key.Delete=>0xffff, Key.Space=>32, Key.Home=>0xff50, Key.End=>0xff57,
            Key.PageUp=>0xff55, Key.PageDown=>0xff56,
            Key.Left=>0xff51, Key.Up=>0xff52, Key.Right=>0xff53, Key.Down=>0xff54,
            Key.OemMinus=>shift ? '_' : '-', Key.OemPlus=>shift ? '+' : '=',
            Key.OemComma=>shift ? '<' : ',', Key.OemPeriod=>shift ? '>' : '.',
            Key.Oem1=>shift ? ':' : ';', Key.Oem2=>shift ? '?' : '/', Key.Oem3=>shift ? '~' : 96,
            Key.Oem4=>shift ? '{' : '[', Key.Oem5=>shift ? '|' : '\\', Key.Oem6=>shift ? '}' : ']',
            Key.Oem7=>shift ? '"' : '\'',
            _=>0
        };
        if(symbol==0) return false;
        // Auto-repeat can switch case while the physical key stays down.
        if(pressed.TryGetValue(key,out var previous) && previous!=symbol) send(previous,false);
        pressed[key]=symbol;
        send(symbol,true);
        return true;
    }
}

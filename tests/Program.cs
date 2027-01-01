using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Numerics;
using System.Windows.Input;

if(args.FirstOrDefault()=="--gpu")
{
    GpuProbe.Run();
    return;
}

if(args.FirstOrDefault()=="--single-instance")
{
    InstanceTests.Run(args);
    return;
}

WindowTests.Run();
CursorTests.Run();
SharpenTests.Run();
ClipboardTests.Run();
VideoTests.Run();
await InputQueueTests.Run();
await ControlTests.Run();
await TrustTests.Run();
using var listener=new TcpListener(IPAddress.Loopback,0);
listener.Start();
using var client=new StandardSession();
var password="test"u8.ToArray();
FrameBuffer? desktop=null;
bool benchmark=args.Contains("--bench");
var run=client.Run("127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port,"demo",password,
    (w,h,frame)=>desktop=frame);
using var peer=await listener.AcceptTcpClientAsync();
var s=peer.GetStream();
s.ReadTimeout=5000;
byte[] Read(int n) { var bytes=new byte[n]; s.ReadExactly(bytes); return bytes; }
void Check(bool ok) { if(!ok) throw new Exception("Protocol mismatch"); }
s.Write("RFB 003.889\n"u8);
Check(Read(12).AsSpan().SequenceEqual("RFB 003.008\n"u8));
s.Write([3,1,2,30]);
Check(s.ReadByte()==30);
s.Write([0,2,0,66]);
var prime=(BigInteger.One<<521)-1;
s.Write(prime.ToByteArray(true,true));
var serverKey=new byte[66];
serverKey[^1]=8;
s.Write(serverKey);
var encrypted=Read(128);
var pub=new BigInteger(Read(66),true,true);
var shared=BigInteger.ModPow(pub,3,prime).ToByteArray(true,true);
using var aes=Aes.Create();
aes.Key=MD5.HashData(new byte[66-shared.Length].Concat(shared).ToArray());
var clear=aes.DecryptEcb(encrypted,PaddingMode.None);
Check(clear.AsSpan().StartsWith("demo\0"u8) && clear.AsSpan(64).StartsWith("test\0"u8));
s.Write(new byte[4]);
Check(s.ReadByte()==1 && password.All(b=>b==0));
if(benchmark) s.Write([5,0,2,208]); else s.Write([0,2,0,1]);
s.Write(new byte[20]);
Read(20);
Check(Read(28).SequenceEqual(new byte[]{2,0,0,6,0,0,0,1,0,0,0,16,0,0,0,5,0,0,0,0,255,255,254,204,255,255,255,33}));
if(benchmark)
{
    Read(10);
    var message=new byte[16+1280*720*4];
    new byte[]{0,0,0,1,0,0,0,0,5,0,2,208}.CopyTo(message,0);
    for(int i=0;i<5;i++) { s.Write(message); Read(10); }
    var bytes=GC.GetTotalAllocatedBytes(true);
    var timer=System.Diagnostics.Stopwatch.StartNew();
    for(int i=0;i<100;i++) { s.Write(message); Read(10); }
    Console.WriteLine($"100 raw 720p updates (loopback, no WPF): {timer.ElapsedMilliseconds} ms, {(GC.GetTotalAllocatedBytes(true)-bytes)/1000000.0:F2} MB allocated");
    client.Dispose();
    return;
}
Check(Read(10).SequenceEqual(new byte[]{3,0,0,0,0,0,0,2,0,1}));
s.Write([0,0,0,2,0,1,0,0,0,1,0,1,0,0,0,0,1,2,3,0]);
// The next request must arrive before we supply rectangle two.
Check(Read(10)[1]==1 && desktop!.Pixel(1,0)==0);
s.Write([0,0,0,0,0,1,0,1,0,0,0,0,4,5,6,0]);
Check(SpinWait.SpinUntil(()=>desktop!.Pixel(1,0)==0x30201,2000));
Check(desktop!.Pixel(0,0)==0x60504);
Console.WriteLine("PASS: pipelined request and complete update publication");
Console.WriteLine("TCP diagnostics"+client.RoundTrip());
s.Write([0,0,0,1,0,0,0,0,0,2,0,1,255,255,254,204,1,0,0,0,0,0,0,7,0,0,0,0,0,2,0,1,0,0,0,0]);
Read(10);
client.Resize(1280,720);
Check(Read(24).SequenceEqual(new byte[]{251,0,5,0,2,208,1,0,0,0,0,7,0,0,0,0,5,0,2,208,0,0,0,0}));
client.Pointer(1,1,0);
client.KeyEvent(97,true);
Check(Read(14).SequenceEqual(new byte[]{5,1,0,1,0,0,4,1,0,0,0,0,0,97}));
for(int i=0;i<100;i++) client.Pointer(1,i%2,0);
client.Pointer(0,0,0);
client.Pointer(8,0,0);
client.Pointer(8,0,0);
client.KeyEvent(97,false);
byte[] lastMove;
do { lastMove=Read(6); } while(lastMove[1]==1 && lastMove[3]==0);
while(lastMove[1]==1)
{
    var nextMove=Read(6);
    if(nextMove[1]==0) Check(lastMove[3]==1);
    lastMove=nextMove;
}
Check(lastMove[1]==0 && Read(6)[1]==8 && Read(6)[1]==8 && Read(8)[1]==0);
Console.WriteLine("PASS: drag endpoint, release, wheel and key ordering");
client.Scroll(120,3,1,1,0);
client.Scroll(-240,2,1,1,0);
client.Scroll(20,3,1,1,0);
client.Scroll(20,3,1,1,0);
client.Scroll(30,3,1,1,0);
client.Scroll(-40,3,1,1,0);
client.KeyEvent(98,true);
foreach(byte button in new byte[]{9,9,9,17,17,17,17,9,17})
    Check(Read(12).SequenceEqual(new byte[]{5,button,0,1,0,0,5,1,0,1,0,0}));
Check(Read(8)[0]==4);
Console.WriteLine("PASS: wheel speed, combined notches, fractional movement, reversal and held button");
foreach(int speed in new[]{5,15,30,50,100})
{
    client.Scroll(-240,speed,4,1,0);
    client.KeyEvent(98,false);
    for(int tick=0;tick<speed*2;tick++)
        Check(Read(12).SequenceEqual(new byte[]{5,20,0,1,0,0,5,4,0,1,0,0}));
    Check(Read(8)[0]==4);
}
client.Scroll(180,100,0,1,0);
client.KeyEvent(98,true);
for(int tick=0;tick<150;tick++)
    Check(Read(12).SequenceEqual(new byte[]{5,8,0,1,0,0,5,0,0,1,0,0}));
Check(Read(8)[0]==4);
Console.WriteLine("PASS: 5x through 100x wheel batches preserve partial batches, clicks and key ordering");
var heldKeys=new HashSet<int>();
void SideClick(MouseButton button)
{
    Check(MainWindow.HandleNavigation(button,true,heldKeys,client.KeyEvent));
    Check(MainWindow.HandleNavigation(button,false,heldKeys,client.KeyEvent));
}
void ExpectKey(int symbol,bool down)
{
    var packet=Read(8);
    Check(packet.SequenceEqual(new byte[]{4,(byte)(down?1:0),0,0,0,0,(byte)(symbol>>8),(byte)symbol}));
    HighPerformanceSession.MapAppleInput(packet);
    Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(4))==
        (symbol==0xffe7 ? 0xffe9 : symbol));
}
foreach(var button in new[]{MouseButton.Left,MouseButton.Middle,MouseButton.Right})
    Check(!MainWindow.HandleNavigation(button,true,heldKeys,client.KeyEvent));
foreach(var (button,bracket) in new[]{(MouseButton.XButton1,'['),(MouseButton.XButton2,']')})
{
    SideClick(button);
    ExpectKey(0xffe7,true);
    ExpectKey(bracket,true);
    ExpectKey(bracket,false);
    ExpectKey(0xffe7,false);
}
heldKeys.Add(0xffe7);
SideClick(MouseButton.XButton1);
heldKeys.Add(']');
SideClick(MouseButton.XButton2);
client.KeyEvent(98,false);
ExpectKey('[',true);
ExpectKey('[',false);
ExpectKey(98,false);
Console.WriteLine("PASS: side buttons navigate once, preserve held keys and map Command in both modes");
var pressed=new Dictionary<Key,int>();
void TypeKey(Key key,bool down,bool shift,bool caps=false) =>
    Check(MainWindow.HandleKey(key,down,shift,caps,pressed,client.KeyEvent));
foreach(var (modifier,code) in new[]{(Key.LeftShift,0xffe1),(Key.RightShift,0xffe2)})
{
    TypeKey(modifier,true,true);
    ExpectKey(code,true);
    Key[] keys=[Key.A,Key.Z,Key.D0,Key.D1,Key.D2,Key.D3,Key.D4,Key.D5,Key.D6,Key.D7,Key.D8,Key.D9,
        Key.OemMinus,Key.OemPlus,Key.OemComma,Key.OemPeriod,Key.Oem1,Key.Oem2,Key.Oem3,Key.Oem4,Key.Oem5,Key.Oem6,Key.Oem7];
    const string shifted="AZ)!@#$%^&*(_+<>:?~{|}\"";
    for(int i=0;i<keys.Length;i++)
    {
        TypeKey(keys[i],true,true);
        TypeKey(keys[i],false,true);
        ExpectKey(shifted[i],true);
        ExpectKey(shifted[i],false);
    }
    TypeKey(Key.Left,true,true);
    TypeKey(Key.Left,false,true);
    ExpectKey(0xff51,true);
    ExpectKey(0xff51,false);
    TypeKey(Key.B,true,true);
    TypeKey(modifier,false,false);
    TypeKey(Key.B,false,false);
    ExpectKey('B',true);
    ExpectKey(code,false);
    ExpectKey('B',false);
}
TypeKey(Key.A,true,false);
TypeKey(Key.A,true,true);
TypeKey(Key.A,false,false);
ExpectKey('a',true);
ExpectKey('a',false);
ExpectKey('A',true);
ExpectKey('A',false);
TypeKey(Key.Z,true,true,true);
TypeKey(Key.Z,false,false,true);
ExpectKey('z',true);
ExpectKey('z',false);
Check(pressed.Count==0);
Console.WriteLine("PASS: both Shift keys, US symbols, selection, early release, repeat and Caps Lock");
s.Write([0,0,0,1,0,2,0,0,0,1,0,1,0,0,0,0]);
try { await run.WaitAsync(TimeSpan.FromSeconds(5)); throw new Exception("Accepted invalid rectangle"); }
catch(InvalidDataException) { Console.WriteLine("PASS: ARD, raw frame, input, bounds rejection"); }

var query=Discovery.Question("_rfb._tcp.local",12);
query[2]=132;
query[7]=3;
byte[] response=[..query,
    192,12,0,12,0,1,0,0,0,60,0,6,3,77,97,99,192,12,
    192,45,0,33,0,1,0,0,0,60,0,12,0,0,0,0,23,13,3,109,97,99,192,22,
    192,69,0,1,0,1,0,0,0,60,0,4,192,0,2,1];
Check(Discovery.Resolve(Discovery.Parse(response)).Single()==new Computer("Mac","192.0.2.1",5901,"mac.local"));
Check(!Discovery.Resolve([]).Any());
response[33]=192; response[34]=33;
try { Discovery.Parse(response); throw new Exception("Accepted DNS cycle"); }
catch(InvalidDataException) {}
Console.WriteLine("PASS: compressed Bonjour reply, empty results, cycle rejection");
if(args.Contains("--discover")) Console.WriteLine($"Bonjour results: {(await Discovery.Find()).Count}");

var machine=new Computer("Test Mac","192.0.2.1",5901,"mac.local");
var account=Vault.Create(machine,"test");
Check(account.Matches(machine with {Name="Renamed"}));
Check(!account.Matches(machine with {Host="192.0.2.2"}));
Check(!account.Matches(machine with {Port=5900}));
Check(!account.Matches(machine with {ServiceHost="other.local"}));
if(args.Contains("--vault"))
{
    var second=Vault.Create(machine,"second");
    try
    {
        Vault.Save(account,"sample"u8.ToArray());
        Vault.Save(second,"sample2"u8.ToArray());
        Check(Vault.List().Contains(account) && Vault.List().Contains(second));
        var pinned=Vault.Pin(account,TrustTests.Pin);
        Check(pinned.Target==account.Target && Vault.List().Contains(pinned));
        Check(Vault.Read(pinned).AsSpan().SequenceEqual("sample"u8));
        Check(!Vault.List().Contains(account) && Vault.List().Contains(second));
        account=pinned;
        Vault.Save(account,"updated"u8.ToArray());
        Check(Vault.List().Contains(pinned));
        Check(Vault.Read(account).AsSpan().SequenceEqual("updated"u8));
        Check(Vault.Read(second).AsSpan().SequenceEqual("sample2"u8));
    }
    finally { Vault.Forget(account); Vault.Forget(second); }
    Check(!Vault.List().Contains(account) && !Vault.List().Contains(second));
    Console.WriteLine("PASS: Credential Manager save, enumerate, update, isolate and forget");
}

Check(Vault.Create(machine,"test").Target!=account.Target);
Exception? failure=null;
var previewTest=new Thread(()=>{
    try
    {
        var target=new System.Windows.Media.Imaging.WriteableBitmap(1920,1080,96,96,System.Windows.Media.PixelFormats.Bgr32,null);
        var display=new FrameBuffer(1920,1080);
        int notifications=0;
        display.Ready=()=>notifications++;
        display.Put(0,0,1,1,[11]);
        Check(notifications==0);
        display.Updated();
        display.Put(0,0,1,1,[22]);
        Check(display.Present(target));
        var probe=new int[1];
        target.CopyPixels(new System.Windows.Int32Rect(0,0,1,1),probe,4,0);
        Check(probe[0]==11 && !display.Present(target));
        display.Copy(1,0,1,1,0,0);
        display.Updated();
        Check(display.Present(target) && display.Pixel(1,0)==22 && notifications==2);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<100;i++)
        {
            display.Put(1,1,1,1,[42]);
            display.Put(1919,1079,1,1,[77]);
            display.Updated();
            Check(display.Present(target));
        }
        Console.WriteLine($"100 sparse 1080p bitmap updates: {clock.ElapsedMilliseconds} ms");
        var pixel=new int[1];
        target.CopyPixels(new System.Windows.Int32Rect(1919,1079,1,1),pixel,4,0);
        Check(pixel[0]==77 && !display.Present(target));
        var pixels=new byte[480*270*4];
        new Random(42).NextBytes(pixels);
        var source=System.Windows.Media.Imaging.BitmapSource.Create(480,270,96,96,
            System.Windows.Media.PixelFormats.Bgr32,null,pixels,480*4);
        Check(PreviewCache.Load(account)==null);
        PreviewCache.Save(account,source);
        using(var png=File.OpenRead(PreviewCache.FileName(account)))
        {
            var stored=System.Windows.Media.Imaging.BitmapFrame.Create(png);
            Check(stored is {PixelWidth:240,PixelHeight:135});
        }
        Check(PreviewCache.Load(account) is {PixelWidth:240,PixelHeight:135});
        PreviewCache.Remove(account);
        Check(PreviewCache.Load(account)==null);
    }
    catch(Exception ex) { failure=ex; }
    finally { PreviewCache.Remove(account); }
});
previewTest.SetApartmentState(ApartmentState.STA);
previewTest.Start();
previewTest.Join();
if(failure!=null) throw failure;
Console.WriteLine("PASS: random IDs, preview scaling, reload and missing file");


DecoderTests.Run();
var geometry=new SessionSize(1920,1080,66);
var work=new WindowRect{Left=-2560,Top=0,Right=0,Bottom=1400};
var fit=geometry.Fit(work,new WindowRect{Left=-1400,Top=800,Right=-200,Bottom=1200},660);
Check(fit.Width==1920 && fit.Height==1146 && fit.Bottom<=1400 && fit.Right<=0);
var small=geometry.Fit(new WindowRect{Right=1366,Bottom=768},default,660);
Check(small.Height==768 && small.Width==1248);
foreach(int edge in Enumerable.Range(1,8))
{
    var resized=geometry.Drag(fit,edge,660);
    Check(resized.Width==1920 && resized.Height==1146);
    var r=geometry.Drag(new WindowRect{Left=100,Top=10,Right=1150,Bottom=900},edge,660);
    Check(Math.Abs((r.Height-66)-r.Width*9.0/16)<=0.51);
    Check(edge is 1 or 4 or 7 ? r.Right==1150 : r.Left==100);
    Check(edge is 3 or 4 or 5 ? r.Bottom==900 : r.Top==10);
}
Console.WriteLine("PASS: native fit, small display, negative monitor coordinates and all resize edges");

// At 150% scaling the measured native frame adds 22 horizontal pixels
// and 56 vertical pixels in addition to the 66-pixel session toolbar.
var native=new SessionSize(1280,720,122,22);
var framed=native.Fit(work,fit,660);
Check(framed.Width==1302 && framed.Height==842);
var prior=native.Fit(work,fit,660,1500);
Check(prior.Width==1500 && prior.Height==953);
Check(native.Fit(work,fit,660,400).Width==660);
var constrained=native.Fit(new WindowRect{Right=1200,Bottom=662},default,660);
Check(constrained.Width==982 && constrained.Height==662);
foreach(int edge in Enumerable.Range(1,8))
{
    var resized=native.Drag(new WindowRect{Right=1100,Bottom=640},edge,660);
    Check(Math.Abs(resized.Height-122-(resized.Width-22)*9.0/16)<=0.51);
}
Console.WriteLine("PASS: native title bar and border sizing for fit and all resize edges");

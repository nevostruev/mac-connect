using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Numerics;

using var listener=new TcpListener(IPAddress.Loopback,0);
listener.Start();
using var client=new Session();
var password="test"u8.ToArray();
bool started=false, drawn=false;
var run=client.Run("127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port,"demo",password,
    (w,h)=>started=w==2 && h==1,
    (x,y,w,h,data)=>drawn=x==1 && y==0 && w==1 && h==1 && data.SequenceEqual(new byte[]{1,2,3,0}));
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
s.Write([0,2,0,1]);
s.Write(new byte[20]);
Read(28);
Check(Read(10).SequenceEqual(new byte[]{3,0,0,0,0,0,0,2,0,1}));
s.Write([0,0,0,1,0,1,0,0,0,1,0,1,0,0,0,0,1,2,3,0]);
Check(Read(10)[1]==1 && started && drawn);
client.Pointer(1,1,0);
client.KeyEvent(97,true);
Check(Read(14).SequenceEqual(new byte[]{5,1,0,1,0,0,4,1,0,0,0,0,0,97}));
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
        Vault.Save(account,"updated"u8.ToArray());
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

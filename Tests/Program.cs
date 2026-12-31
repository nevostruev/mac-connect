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

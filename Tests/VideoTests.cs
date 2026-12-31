using MacConnect.HP;
using System.Net;
using System.Net.Sockets;
using static System.Buffers.Binary.BinaryPrimitives;

static class VideoTests
{
    static void Check(bool condition)
    {
        if(!condition) throw new InvalidOperationException("Video check failed.");
    }

    static void MediaPorts()
    {
        var loopback=IPAddress.Loopback;
        using var control=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
        using var holder=new UdpClient(new IPEndPoint(loopback,0));
        int port=((IPEndPoint)holder.Client.LocalEndPoint!).Port;
        try
        {
            using var unexpected=AppleStream.Bind(loopback,loopback,port,control);
            throw new InvalidOperationException("A busy port was reused.");
        }
        catch(MediaPortBusyException ex) { Check(ex.Message.Contains($"UDP port {port}")); }

        var release=Task.Run(async ()=>{ await Task.Delay(250); holder.Dispose(); });
        using(var recovered=AppleStream.Bind(loopback,loopback,port,control))
            Check(((IPEndPoint)recovered.Client.LocalEndPoint!).Port==port);
        release.GetAwaiter().GetResult();
        using var next=AppleStream.Bind(loopback,loopback,port,control);
        control.Dispose();
        try
        {
            using var cancelled=AppleStream.Bind(loopback,loopback,port,control);
            throw new InvalidOperationException("Cancelled connection retried.");
        }
        catch(ObjectDisposedException) {}
        Console.WriteLine("PASS: busy UDP port, delayed release, immediate reconnect and cancellation");
    }

    public static void Run()
    {
        MediaPorts();
        using var offer=new MediaOffer();
        byte[] message=offer.Build();
        int audio=ReadUInt16BigEndian(message.AsSpan(10));
        int video=ReadUInt16BigEndian(message.AsSpan(12));
        Check(message.Length==ReadUInt16BigEndian(message.AsSpan(2))+4);
        Check(message.Length==220+audio+video);
        Check(message.AsSpan(128).StartsWith("bplist00"u8));
        Check(message.AsSpan(220+audio).StartsWith("bplist00"u8));

        using var sender=new SecureMedia(offer.VideoIn);
        using var receiver=new SecureMedia(offer.VideoIn);
        byte[] plain=[128,100,255,255,0,0,0,1,0,0,0,2,11,12,13];
        var first=sender.ProtectRtp(plain);
        var bad=first.ToArray();
        bad[12]^=1;
        Check(receiver.Open(bad,out _)==0);
        var replay=first.ToArray();
        Check(receiver.Open(first,out long index)==12 && index==65535);
        Check(first.AsSpan(0,plain.Length).SequenceEqual(plain));
        Check(receiver.Open(replay,out _)==0);
        plain[2]=plain[3]=0;
        Check(receiver.Open(sender.ProtectRtp(plain,1),out index)==12 && index==65536);

        List<byte[]> frames=[];
        var hevc=new HevcPackets((data,size,_)=>frames.Add(data[..size]));
        var order=new PacketOrder(hevc);
        order.Push([96,1,0,3,64,1,10],1,1,false,0);
        order.Push([98,1,84,12],3,1,true,1);
        Check(frames.Count==0);
        order.Push([98,1,148,11],2,1,false,2);
        Check(frames.Single().SequenceEqual(new byte[]{0,0,0,1,64,1,10,0,0,0,1,40,1,11,12}));
        order.Push([2,1,13],5,2,true,3);
        order.Flush(20);
        order.Push([2,1,14],6,3,true,21);
        Check(hevc.Waiting && frames.Count==1);
        order.Push([40,1,15],7,4,true,22);
        Check(!hevc.Waiting && frames.Count==2);

        var buffer=new FrameBuffer(2,1);
        int[] pixels=[1,2];
        buffer.PublishVideo(pixels);
        pixels[1]=3;
        Check(buffer.Pixel(1,0)==2);
        buffer.PublishVideo(pixels);
        Check(buffer.Pixel(1,0)==3);
        byte[] pointer=[5,12,0,0,0,0];
        Session.MapAppleInput(pointer);
        Check(pointer[1]==10);
        byte[] key=[4,1,0,0,0,0,255,231];
        Session.MapAppleInput(key);
        Check(key[7]==233);
        Console.WriteLine("PASS: Apple offer, media authentication, replay, rollover, HEVC order and recovery, frame publication and input mapping");
    }
}

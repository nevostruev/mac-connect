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

    static void VirtualDisplay()
    {
        var mode=DisplayMode.Fit(1800,1200,150);
        Check(mode==new DisplayMode(1200,800,2400,1600));
        Check(DisplayMode.Fit(3840,2160,200)==new DisplayMode(1920,1080,3840,2160));
        Check(DisplayMode.Fit(3840,2160,150)==new DisplayMode(2560,1440,2560,1440));
        Check(DisplayMode.Fit(5120,2880,100)==new DisplayMode(3840,2160,3840,2160));
        Check(DisplayMode.Fit(120,80,100)==new DisplayMode(960,640,960,640));
        Check(DisplayMode.Fit(1440,900,200)==new DisplayMode(960,600,1920,1200));
        var packet=mode.Configuration();
        Check(packet[0]==29 && ReadUInt16BigEndian(packet.AsSpan(2))==packet.Length-4);
        var d=packet.AsSpan(12);
        Check(ReadUInt16BigEndian(d)==d.Length && d[0x7d]==1 && d[0x81]==4 && d[0x9b]==1);
        Check(ReadInt32BigEndian(d[0x9c..])==2400 && ReadInt32BigEndian(d[0xa4..])==1200);

        using var cursor=new AppleCursor((_,_)=>{},32);
        byte[] msg=[0,0,0,1,..new byte[8],0,0,4,81,0,10,0,5,4,176,3,32,9,96,6,64];
        DisplayMode? actual=null;
        cursor.Update(msg.AsSpan(0,msg.Length-1),m=>actual=m);
        Check(actual==null);
        Check(cursor.Update(msg,m=>actual=m) && actual==mode);
        var display=new DynamicDisplay(mode);
        var updates=new List<(DisplayMode,DisplayMode?)>();
        display.ResizeProgress=(requested,shown)=>updates.Add((requested,shown));
        display.Presented(mode);
        Check(updates.Count==0);
        var next=DisplayMode.Fit(1600,900,100);
        display.ResizeSent(next);
        Check(updates.Count==1 && updates[0]==(next,null) && display.Actual==mode);
        display.Presented(next);
        display.Presented(next);
        Check(updates.Count==2 && updates[1]==(next,next) && display.Actual==next);
        display.ResizeSent(mode);
        display.Presented(next);
        Check(updates.Count==4 && updates[3]==(mode,next));
        Console.WriteLine("PASS: resize feedback starts on send and reports the confirmed Mac size once");
        Console.WriteLine("PASS: virtual display scaling, configuration and Mac layout");
    }

    public static void Run()
    {
        VirtualDisplay();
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

        // Include the first publication so a deferred second full image also fails.
        var image=new int[1024*512];
        long before=GC.GetAllocatedBytesForCurrentThread();
        var videoFrame=new FrameBuffer(1024,512);
        videoFrame.PublishVideo(image);
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Check(bytes<image.Length*sizeof(int)+65536);
        Console.WriteLine($"PASS: HEVC frame storage uses one image ({bytes} bytes at 1024 × 512)");

        var buffer=new FrameBuffer(2,1);
        int[] pixels=[1,2];
        buffer.PublishVideo(pixels);
        pixels[1]=3;
        Check(buffer.Pixel(1,0)==2);
        buffer.PublishVideo(pixels);
        Check(buffer.Pixel(1,0)==3);
        byte[] pointer=[5,12,0,0,0,0];
        HighPerformanceSession.MapAppleInput(pointer);
        Check(pointer[1]==10);
        byte[] key=[4,1,0,0,0,0,255,231];
        HighPerformanceSession.MapAppleInput(key);
        Check(key[7]==233);
        Console.WriteLine("PASS: Apple offer, media authentication, replay, rollover, HEVC order and recovery, frame publication and input mapping");
    }
}

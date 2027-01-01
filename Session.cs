using MacConnect.HP;
using System.IO;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using static System.Buffers.Binary.BinaryPrimitives;

sealed class Session : IDisposable
{
    internal Action<uint,byte[]?>? CursorChanged {get;set;}
    public DynamicDisplay? Display { get; init; }
    public bool HighPerformance => Display!=null;
    internal readonly AppleClipboard Pasteboard=new();
    internal void SendClipboard(byte[] packet)
    {
        if(HighPerformance) Send(packet);
    }
    readonly TcpClient socket = new() { NoDelay = true };
    readonly record struct Outbound(byte[] Data,int WheelTicks);
    readonly Channel<Outbound> queue = Channel.CreateBounded<Outbound>(1024);
    NetworkStream stream = null!;
    int width, height;

    public void Dispose()
    {
        queue.Writer.TryComplete();
        socket.Dispose();
    }

    async Task<byte[]> Read(int size)
    {
        byte[] data = new byte[size];
        await stream.ReadExactlyAsync(data);
        return data;
    }

    async Task Skip(int size)
    {
        if (size < 0 || size > 4194304) throw new InvalidDataException("Invalid message length.");
        await Read(size);
    }

    static BigInteger Number(byte[] bytes) => new(bytes, true, true);
    static byte[] Fixed(BigInteger value, int length)
    {
        var result = new byte[length];
        value.TryWriteBytes(result.AsSpan(length - value.GetByteCount(true)), out _, true, true);
        return result;
    }

    async Task Login(string user, byte[] password)
    {
        if (Encoding.ASCII.GetString(await Read(12)) is not ("RFB 003.889\n" or "RFB 003.008\n"))
            throw new InvalidDataException("Expected macOS Screen Sharing or RFB 3.8.");
        await stream.WriteAsync("RFB 003.008\n"u8.ToArray());
        var methods = await Read((await Read(1))[0]);
        if (!methods.Contains((byte)30)) throw new IOException("Mac account authentication unavailable. Check Screen Sharing.");
        await stream.WriteAsync(new byte[]{30});
        int generator = ReadUInt16BigEndian(await Read(2));
        int size = ReadUInt16BigEndian(await Read(2));
        if (size is < 64 or > 512) throw new InvalidDataException("Invalid ARD key size.");
        var modulus = Number(await Read(size));
        var peer = Number(await Read(size));
        if (modulus.GetBitLength() < size*8-7 || modulus.IsEven || generator < 2 || peer < 2 || peer >= modulus-1)
            throw new InvalidDataException("Invalid ARD parameters.");
        var secret = Number(RandomNumberGenerator.GetBytes(32)) + 2;
        var pub = Fixed(BigInteger.ModPow(generator, secret, modulus), size);
        var shared = Fixed(BigInteger.ModPow(peer, secret, modulus), size);
        var credentials = RandomNumberGenerator.GetBytes(128);
        try
        {
            if (Encoding.UTF8.GetByteCount(user)>63 || password.Length>63)
                throw new ArgumentException("Mac username and password must each fit in 63 UTF-8 bytes.");
            credentials[Encoding.UTF8.GetBytes(user, credentials)] = 0;
            password.CopyTo(credentials,64);
            credentials[64+password.Length] = 0;
            // Legacy ARD type 30 specifies MD5 and AES-ECB for this credential block.
            using var aes = Aes.Create();
            aes.Key = MD5.HashData(shared);
            await stream.WriteAsync(aes.EncryptEcb(credentials, PaddingMode.None));
            await stream.WriteAsync(pub);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(shared);
            CryptographicOperations.ZeroMemory(credentials);
        }
        if (ReadInt32BigEndian(await Read(4)) != 0) throw new IOException("Sign-in rejected. Check account and sharing permissions.");
    }

    public async Task Run(string host, int port, string user, byte[] password,
        Action<int,int,FrameBuffer> start)
    {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        using (timeout.Token.Register(Dispose))
        {
            try
            {
                await socket.ConnectAsync(host,port);
                stream = socket.GetStream();
                if(HighPerformance)
                {
                    using var control=new AppleControl(stream);
                    var input=WriteLoop(control);
                    try
                    {
                        AppleStream.Run(socket,control,user,password,Display,Pasteboard,(w,h,frame)=>{
                            timeout.CancelAfter(Timeout.Infinite);
                            start(w,h,frame);
                        },(w,h,frame)=>LayoutChanged?.Invoke(w,h,frame,false,0),
                            (id,image)=>CursorChanged?.Invoke(id,image));
                    }
                    finally { Dispose(); await input; }
                    return;
                }
                await Login(user,password);
            }
            finally { CryptographicOperations.ZeroMemory(password); }
            await stream.WriteAsync(new byte[]{1});
            var info = await Read(24);
            width = ReadUInt16BigEndian(info);
            height = ReadUInt16BigEndian(info.AsSpan(2));
            if (width* (long)height is 0 or > 33554432) throw new IOException("Unsupported display size.");
            await Skip(ReadInt32BigEndian(info.AsSpan(20)));
            // Little-endian BGRX, prefer CopyRect and lossless compression.
            await stream.WriteAsync(new byte[]{0,0,0,0,32,24,0,1,0,255,0,255,0,255,16,8,0,0,0,0,
                2,0,0,6,0,0,0,1,0,0,0,16,0,0,0,5,0,0,0,0,255,255,254,204,255,255,255,33});
        }
        var frame=new FrameBuffer(width,height);
        start(width,height,frame);
        using var decoder=new RfbDecoder(stream,frame);
        decoder.RequestNext=Request;
        decoder.LayoutChanged=(w,h,next,display,error)=>{
            width=w;
            height=h;
            screen=display;
            LayoutChanged?.Invoke(w,h,next,display!=null,error);
        };
        var writer = WriteLoop();
        try
        {
            Request(false);
            while(true) decoder.Update();
        }
        finally { Dispose(); await writer; }
    }

    volatile RemoteScreen? screen;
    internal Action<int,int,FrameBuffer,bool,int>? LayoutChanged {get;set;}

    internal string RoundTrip()
    {
        try
        {
            // Windows SIO_TCP_INFO, version 0. RttUs is at offset 20.
            byte[] result=new byte[128];
            if(socket.Client?.IOControl(unchecked((int)0xD8000027),new byte[4],result)>=24)
                return $"   RTT {ReadUInt32LittleEndian(result.AsSpan(20))/1000d:F1} ms";
        }
        catch(Exception ex) when(ex is SocketException or ObjectDisposedException or NotSupportedException) {}
        return "";
    }

    internal void Resize(int w,int h)
    {
        var current=screen;
        if(current==null) return;
        var message=new byte[24];
        message[0]=251;
        message[6]=1;
        WriteUInt16BigEndian(message.AsSpan(2),(ushort)w);
        WriteUInt16BigEndian(message.AsSpan(4),(ushort)h);
        WriteInt32BigEndian(message.AsSpan(8),current.Id);
        message.AsSpan(2,4).CopyTo(message.AsSpan(16));
        WriteInt32BigEndian(message.AsSpan(20),current.Flags);
        Send(message);
    }

    async Task WriteLoop(AppleControl? control=null)
    {
        int buttons=0;
        try
        {
            await foreach(var (message,ticks) in queue.Reader.ReadAllAsync())
            {
                // One queue entry per wheel event, even for a fast multi-notch spin.
                if(ticks>0)
                {
                    buttons=message[1]&7;
                    if(control!=null) MapAppleInput(message);
                    var release=message.ToArray();
                    release[1]&=7;
                    for(int i=0;i<ticks;i++)
                    {
                        if(control!=null) { control.Send(message); control.Send(release); }
                        else { await stream.WriteAsync(message); await stream.WriteAsync(release); }
                    }
                    continue;
                }
                var outgoing=message;
                if(message[0]==5)
                {
                    // Preserve the initial press/release position and wheel ticks.
                    // Only collapse queued motion with unchanged button state.
                    if(message[1]==buttons && buttons<8)
                    {
                        while(queue.Reader.TryPeek(out var next) && next.Data[0]==5 &&
                              next.Data[1]==buttons && queue.Reader.TryRead(out var move))
                            outgoing=move.Data;
                    }
                    buttons=message[1];
                }
                if(control==null) await stream.WriteAsync(outgoing);
                else
                {
                    MapAppleInput(outgoing);
                    control.Send(outgoing);
                }
            }
        }
        finally { Dispose(); }
    }

    // Apple 3.889 swaps middle/right buttons and the Meta/Alt modifiers.
    internal static void MapAppleInput(Span<byte> message)
    {
        if(message[0]==5)
        {
            int mask=message[1];
            message[1]=(byte)((mask&~6)|((mask&2)<<1)|((mask&4)>>1));
        }
        else if(message[0]==4)
        {
            int key=ReadInt32BigEndian(message[4..]);
            if(key is >=0xffe7 and <=0xffea)
                WriteInt32BigEndian(message[4..],key<0xffe9 ? key+2 : key-2);
        }
    }

    void Send(byte[] data,int ticks=0) { if(!queue.Writer.TryWrite(new(data,ticks))) Dispose(); }
    void Request(bool incremental) => Send([3,(byte)(incremental?1:0),0,0,0,0,
        (byte)(width>>8),(byte)width,(byte)(height>>8),(byte)height]);
    public void Pointer(int mask,int x,int y) => Send([5,(byte)mask,(byte)(x>>8),(byte)x,(byte)(y>>8),(byte)y]);
    int wheelRemainder;
    public void Scroll(int delta,int speed,int mask,int x,int y)
    {
        // Windows reports 120 units per notch. Keep fractional motion from
        // precision wheels, but don't let it delay a change of direction.
        if(delta==0) return;
        if(Math.Sign(delta)!=Math.Sign(wheelRemainder)) wheelRemainder=0;
        int units=wheelRemainder+Math.Clamp(delta,-1200,1200)*Math.Clamp(speed,1,30);
        wheelRemainder=units%120;
        int button=units>0 ? 8 : 16;
        int ticks=Math.Abs(units/120);
        if(ticks>0) Send([5,(byte)(mask|button),(byte)(x>>8),(byte)x,(byte)(y>>8),(byte)y],ticks);
    }
    public void KeyEvent(int key,bool down) => Send([4,(byte)(down?1:0),0,0,0,0,(byte)(key>>8),(byte)key]);
}

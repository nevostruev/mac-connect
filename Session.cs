using System.IO;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using static System.Buffers.Binary.BinaryPrimitives;

sealed class Session : IDisposable
{
    readonly TcpClient socket = new() { NoDelay = true };
    readonly Channel<byte[]> queue = Channel.CreateBounded<byte[]>(1024);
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
        Action<int,int> start, Action<int,int,int,int,byte[]> draw)
    {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
        using (timeout.Token.Register(Dispose))
        {
            try
            {
                await socket.ConnectAsync(host,port);
                stream = socket.GetStream();
                await Login(user,password);
            }
            finally { CryptographicOperations.ZeroMemory(password); }
            await stream.WriteAsync(new byte[]{1});
            var info = await Read(24);
            width = ReadUInt16BigEndian(info);
            height = ReadUInt16BigEndian(info.AsSpan(2));
            if (width* (long)height is 0 or > 33554432) throw new IOException("Unsupported display size.");
            await Skip(ReadInt32BigEndian(info.AsSpan(20)));
            // Little-endian BGRX, raw rectangles only.
            await stream.WriteAsync(new byte[]{0,0,0,0,32,24,0,1,0,255,0,255,0,255,16,8,0,0,0,0,
                2,0,0,1,0,0,0,0});
        }
        start(width,height);
        var writer = WriteLoop();
        try
        {
            Request(false);
            while(true)
            {
                switch ((await Read(1))[0])
                {
                    case 2: continue; // Bell
                    case 3:
                        await Read(3);
                        await Skip(ReadInt32BigEndian(await Read(4)));
                        continue;
                    case 0: break;
                    default: throw new IOException("Unexpected server message.");
                }
                await Read(1);
                int count = ReadUInt16BigEndian(await Read(2));
                for(int i=0;i<count;i++)
                {
                    var rect = await Read(12);
                    int x=ReadUInt16BigEndian(rect), y=ReadUInt16BigEndian(rect.AsSpan(2));
                    int w=ReadUInt16BigEndian(rect.AsSpan(4)), h=ReadUInt16BigEndian(rect.AsSpan(6));
                    if (ReadInt32BigEndian(rect.AsSpan(8))!=0 || x+w>width || y+h>height || w*h==0)
                        throw new InvalidDataException("Invalid or unsupported screen rectangle.");
                    draw(x,y,w,h,await Read(w*h*4));
                }
                Request(true);
            }
        }
        finally { Dispose(); await writer; }
    }

    async Task WriteLoop()
    {
        try { await foreach(var message in queue.Reader.ReadAllAsync()) await stream.WriteAsync(message); }
        finally { Dispose(); }
    }

    void Send(byte[] data) { if(!queue.Writer.TryWrite(data)) Dispose(); }
    void Request(bool incremental) => Send([3,(byte)(incremental?1:0),0,0,0,0,
        (byte)(width>>8),(byte)width,(byte)(height>>8),(byte)height]);
    public void Pointer(int mask,int x,int y) => Send([5,(byte)mask,(byte)(x>>8),(byte)x,(byte)(y>>8),(byte)y]);
    public void KeyEvent(int key,bool down) => Send([4,(byte)(down?1:0),0,0,0,0,(byte)(key>>8),(byte)key]);
}

using MacConnect.HP;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

internal abstract class Session : IDisposable
{
    internal Action<uint,byte[]?>? CursorChanged {get;set;}
    internal Action<int,int,FrameBuffer,bool,int>? LayoutChanged {get;set;}
    internal virtual DynamicDisplay? Display=>null;
    internal bool HighPerformance=>Display!=null;
    protected readonly TcpClient socket=new(){NoDelay=true};
    readonly InputQueue queue=new();
    static readonly TimeSpan StartupLimit=TimeSpan.FromSeconds(25);
    CancellationTokenSource? startup;

    protected bool AwaitConfirmation(Func<bool> prompt)
    {
        // Network startup has a deadline. Give the user time to check the fingerprint.
        var timer=startup!;
        timer.CancelAfter(Timeout.Infinite);
        try { return !timer.IsCancellationRequested && prompt(); }
        finally { timer.CancelAfter(StartupLimit); }
    }

    public void Dispose()
    {
        queue.Close();
        socket.Dispose();
    }

    protected abstract Task Serve(NetworkStream connection,string user,byte[] password,Action<int,int,FrameBuffer> start);
    protected virtual void PrepareInput(byte[] data) {}
    protected abstract ValueTask WritePacket(byte[] data);
    protected virtual ValueTask WriteWheelBatch(byte[] batch)=>WritePacket(batch);

    public async Task Run(string host,int port,string user,byte[] password,Action<int,int,FrameBuffer> start)
    {
        using var timeout=startup=new CancellationTokenSource(StartupLimit);
        using var registration=timeout.Token.Register(Dispose);
        try
        {
            await socket.ConnectAsync(host,port);
            await Serve(socket.GetStream(),user,password,(w,h,frame)=>{
                timeout.CancelAfter(Timeout.Infinite);
                start(w,h,frame);
            });
        }
        catch(Exception ex) when(queue.Overloaded)
        {
            throw new IOException("Connection too slow to deliver input safely. Reconnect to continue.",ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(password);
            Dispose();
        }
    }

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

    protected async Task WriteLoop()
    {
        try
        {
            while(await queue.ReadAsync() is {} item)
            {
                var (message,ticks,_)=item;
                PrepareInput(message);
                if(ticks==0) { await WritePacket(message); continue; }
                // Keep one Turbo notch in a single write. Combined notches reuse
                // the same bounded batch without delaying the first wheel event.
                int count=Math.Min(ticks,100);
                var batch=new byte[count*12];
                for(int i=0;i<batch.Length;i+=12)
                {
                    message.CopyTo(batch,i);
                    message.CopyTo(batch,i+6);
                    batch[i+7]&=7;
                }
                for(;ticks>=count;ticks-=count) await WriteWheelBatch(batch);
                if(ticks>0) await WriteWheelBatch(batch[..(ticks*12)]);
            }
        }
        finally { Dispose(); }
    }

    protected void Send(byte[] data,int ticks=0) { if(!queue.Enqueue(data,ticks)) Dispose(); }
    public void Pointer(int mask,int x,int y) => Send([5,(byte)mask,(byte)(x>>8),(byte)x,(byte)(y>>8),(byte)y]);
    int wheelRemainder;
    public void Scroll(int delta,int speed,int mask,int x,int y)
    {
        // Windows reports 120 units per notch. Keep fractional motion from
        // precision wheels, but don't let it delay a change of direction.
        if(delta==0) return;
        if(Math.Sign(delta)!=Math.Sign(wheelRemainder)) wheelRemainder=0;
        int units=wheelRemainder+Math.Clamp(delta,-1200,1200)*Math.Clamp(speed,1,100);
        wheelRemainder=units%120;
        int button=units>0 ? 8 : 16;
        int ticks=Math.Abs(units/120);
        if(ticks>0) Send([5,(byte)(mask|button),(byte)(x>>8),(byte)x,(byte)(y>>8),(byte)y],ticks);
    }
    public void KeyEvent(int key,bool down) => Send([4,(byte)(down?1:0),0,0,0,0,(byte)(key>>8),(byte)key]);
}

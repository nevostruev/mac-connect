using System.IO;
using System.Net.Sockets;
using System.Threading.Channels;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

// The control worker owns TCP reads, cursor inflation and clipboard decoding.
// Only validated layout notifications cross to the CUDA thread.
internal sealed class ControlWorker : IDisposable
{
    readonly Socket socket;
    readonly Task reader;
    readonly Channel<DisplayMode> layouts=Channel.CreateBounded<DisplayMode>(32);
    volatile bool stopping;
    int refresh;

    internal ControlWorker(Socket socket,Func<byte[]> receive,Action<byte[]> send,
        AppleClipboard pasteboard,Action<uint,byte[]?> cursorChanged)
    {
        this.socket=socket;
        reader=Task.Factory.StartNew(()=>Read(receive,send,pasteboard,cursorChanged),
            CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }

    internal void RefreshCursor()=>Interlocked.Exchange(ref refresh,1);

    internal bool TryLayout(out DisplayMode? mode)
    {
        if(reader.IsCompleted) reader.GetAwaiter().GetResult();
        return layouts.Reader.TryRead(out mode);
    }

    void Read(Func<byte[]> receive,Action<byte[]> send,AppleClipboard pasteboard,Action<uint,byte[]?> cursorChanged)
    {
        using var cursors=new AppleCursor(cursorChanged,AppleCursor.SystemSize);
        long last=Environment.TickCount64,next=long.MaxValue,lastFull=last-500;
        DisplayMode? layout=null;
        Action<DisplayMode> report=mode=>layout=mode;
        try
        {
            while(!stopping)
            {
                long now=Environment.TickCount64;
                if(now-last>15000) throw new IOException("High Performance control connection timed out.");
                if(Interlocked.Exchange(ref refresh,0)!=0)
                {
                    send([3,0,0,0,0,0,255,255,255,255]);
                    lastFull=now;
                    next=now+100;
                }
                else if(now>=next)
                {
                    send([3,1,0,0,0,0,0,1,0,1]);
                    next=now+50;
                }
                if(!socket.Poll(10000,SelectMode.SelectRead)) continue;
                var msg=pasteboard.Consume(receive());
                last=Environment.TickCount64;
                if(msg.Length>=20 && msg[0]==0 && ReadInt32BigEndian(msg[12..])==1010
                    && ReadUInt16BigEndian(msg[18..])==3)
                    throw new IOException("The Mac declined High Performance. Select Standard.");
                layout=null;
                if(!cursors.Update(msg,report) || layout==null) continue;
                if(!layouts.Writer.TryWrite(layout)) throw new IOException("Too many pending display changes.");
                if(last-lastFull>=500) RefreshCursor();
            }
        }
        catch(Exception ex) when(stopping && ex is IOException or SocketException or ObjectDisposedException) { }
    }

    public void Dispose()
    {
        stopping=true;
        socket.Dispose(); // Interrupt a partial record before disposing AppleControl.
        reader.GetAwaiter().GetResult();
    }
}

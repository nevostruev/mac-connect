using MacConnect.HP;
using System.Net.Sockets;
using static System.Buffers.Binary.BinaryPrimitives;

internal sealed class HighPerformanceSession(DynamicDisplay display) : Session
{
    internal override DynamicDisplay Display=>display;
    internal string? SavedFingerprint {get;init;}
    internal Func<string,bool>? ConfirmFirstUse {get;init;}
    internal string? AcceptedFingerprint=>controlTrust?.Accepted;
    HostTrust? controlTrust;
    internal Action<nint>? PresentSurface {get;set;}
    internal readonly AppleClipboard Pasteboard=new();
    internal void SendClipboard(byte[] packet)=>Send(packet);
    AppleControl control=null!;

    protected override async Task Serve(NetworkStream connection,string user,byte[] password,Action<int,int,FrameBuffer> start)
    {
        controlTrust=new HostTrust(SavedFingerprint,
            pin=>AwaitConfirmation(()=>ConfirmFirstUse?.Invoke(pin)==true));
        using var channel=new AppleControl(connection,controlTrust);
        control=channel;
        var input=WriteLoop();
        try
        {
            AppleStream.Run(socket,channel,user,password,Display,Pasteboard,packet=>Send(packet),surface=>PresentSurface?.Invoke(surface),start,
                (w,h,frame)=>LayoutChanged?.Invoke(w,h,frame,false,0),
                (id,image)=>CursorChanged?.Invoke(id,image));
        }
        finally { Dispose(); await input; }
    }

    protected override void PrepareInput(byte[] data)=>MapAppleInput(data);

    protected override ValueTask WritePacket(byte[] data)
    {
        control.Send(data);
        return ValueTask.CompletedTask;
    }

    protected override ValueTask WriteWheelBatch(byte[] batch)
    {
        control.SendWheelBatch(batch);
        return ValueTask.CompletedTask;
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
}

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

internal sealed class MediaPortBusyException(int port,SocketException cause)
    : IOException($"Local UDP port {port} is in use. Disconnect any other High Performance session or close the app using that port, then reconnect.",cause);

internal static class AppleStream
{
    public static bool Installed=>File.Exists(Path.Combine(Environment.SystemDirectory,"nvcuvid.dll"))
        && File.Exists(Path.Combine(Environment.SystemDirectory,"nvcuda.dll"));

    internal static UdpClient Bind(IPAddress local,IPAddress remote,int port,Socket control)
    {
        // The Mac sends to matching local UDP ports. Never share them with
        // another viewer. Allow a closing session a moment to release them.
        var udp=new UdpClient(local.AddressFamily);
        try
        {
            var endpoint=new IPEndPoint(local,port);
            for(int attempt=0;;attempt++)
            {
                ObjectDisposedException.ThrowIf(control.SafeHandle.IsClosed,control);
                try { udp.Client.Bind(endpoint); break; }
                catch(SocketException ex) when(ex.SocketErrorCode==SocketError.AddressAlreadyInUse)
                {
                    if(attempt==15) throw new MediaPortBusyException(port,ex);
                    Thread.Sleep(100);
                }
            }
            udp.Client.ReceiveBufferSize=8*1024*1024;
            udp.Connect(remote,port);
            return udp;
        }
        catch { udp.Dispose(); throw; }
    }

    static byte[] Report(uint id,uint? request=null)
    {
        byte[] result=new byte[request.HasValue ? 28 : 8];
        result[0]=128; result[1]=201; result[3]=1;
        WriteUInt32BigEndian(result.AsSpan(4),id);
        if(request is uint target)
        {
            // Picture loss indication and the legacy Apple full-intra request.
            WriteUInt32BigEndian(result.AsSpan(8),0x81ce0002);
            WriteUInt32BigEndian(result.AsSpan(12),id);
            WriteUInt32BigEndian(result.AsSpan(16),target);
            WriteUInt32BigEndian(result.AsSpan(20),0x80c00001);
            WriteUInt32BigEndian(result.AsSpan(24),target);
        }
        return result;
    }

    // Keep CUDA callbacks and video mapping on one worker. The sender uses
    // its own TCP writer, so input need not wait for a new video frame.
    public static void Run(TcpClient client,AppleControl control,string user,byte[] password,DynamicDisplay? display,AppleClipboard pasteboard,
        Action<int,int,FrameBuffer> start,Action<int,int,FrameBuffer> resize,Action<uint,byte[]?> cursorChanged)
    {
        var socket=client.Client ?? throw new ObjectDisposedException(nameof(client));
        var local=(IPEndPoint)socket.LocalEndPoint!;
        var remote=(IPEndPoint)socket.RemoteEndPoint!;
        var address=remote.Address.IsIPv4MappedToIPv6 ? remote.Address.MapToIPv4() : remote.Address;
        var bind=local.Address.IsIPv4MappedToIPv6 ? local.Address.MapToIPv4() : local.Address;
        if(remote.Port==65535) throw new IOException("High Performance needs two adjacent UDP ports.");
        using var audio=Bind(bind,address,remote.Port,socket);
        using var video=Bind(bind,address,remote.Port+1,socket);
        FrameBuffer? frame=null;
        client.ReceiveTimeout=7000;
        client.SendTimeout=5000;
        var sent=display?.Requested;
        control.Start(user,password,sent);
        DisplayMode? layout=null;
        long pending=0;
        Action<DisplayMode>? report=display==null ? null : mode=>layout=mode;
        using var cursors=new AppleCursor(cursorChanged,AppleCursor.SystemSize);
        void RequestCursor(bool full)
        {
            if(full) control.Send([3,0,0,0,0,0,255,255,255,255]);
            else control.Send([3,1,0,0,0,0,0,1,0,1]);
        }
        // Each confirmed layout change starts a new encoder and SRTP session.
        // Keep the authenticated control socket and UDP bindings across offers.
        while(true)
        {
            bool received=false;
            long started=0;
            using var decoder=new NvDecoder((w,h,pixels)=>{
                bool firstPicture=!received;
                received=true;
                if(frame==null || frame.Width!=w || frame.Height!=h)
                {
                    bool initial=frame==null;
                    frame=new FrameBuffer(w,h);
                    if(initial) start(w,h,frame); else resize(w,h,frame);
                }
                frame.Decoded("HEVC 444 · NVDEC",Stopwatch.GetTimestamp()-started);
                frame.PublishVideo(pixels);
                if(firstPicture) display?.Presented(layout);
            });
            using var offer=new MediaOffer();
            using var receiver=new SecureMedia(offer.VideoIn);
            using var audioReports=new SecureMedia(offer.AudioOut,true);
            using var videoReports=new SecureMedia(offer.VideoOut,true);
            byte[] packet=offer.Build();
            try { control.Send(packet); }
            finally { CryptographicOperations.ZeroMemory(packet); }
            RequestCursor(true);
            long nextCursor=Environment.TickCount64+100;
            long lastFullRequest=0;

            var hevc=new HevcPackets((data,size,timestamp)=>{
                started=Stopwatch.GetTimestamp();
                decoder.Feed(data,size,timestamp);
            });
            byte[] buffer=new byte[8192];
            long begin=Environment.TickCount64,feedback=0,lastKeyRequest=begin,lastControl=begin;
            uint? source=null;
            var reorder=new PacketOrder(hevc);
            while(true)
            {
                long now=Environment.TickCount64;
                if(now>=feedback)
                {
                    audio.Send(audioReports.ProtectReport(Report(offer.AudioId)));
                    video.Send(videoReports.ProtectReport(Report(offer.VideoId)));
                    feedback=now+400;
                }
                if(source.HasValue && hevc.Waiting && now-lastKeyRequest>=350)
                {
                    audio.Send(videoReports.ProtectReport(Report(offer.VideoId,source)));
                    lastKeyRequest=now;
                }
                if(!received && now-begin>8000) throw new IOException("No HEVC picture. Check UDP connectivity or select Standard.");
                if(now-lastControl>15000) throw new IOException("High Performance control connection timed out.");
                if(client.Client==null) return;
                if(display!=null && received && layout!=null)
                {
                    if(pending!=0 && now-pending>5000)
                        throw new IOException("The Mac did not confirm the resize. Try Standard (ARD).");
                    var request=display.Requested;
                    if(pending==0 && request!=sent && request!=layout)
                    {
                        control.Send(request.Configuration());
                        display.ResizeSent(request);
                        sent=request;
                        pending=now;
                    }
                }
                if(socket.Poll(0,SelectMode.SelectRead))
                {
                    var msg=pasteboard.Consume(control.Receive());
                    lastControl=now;
                    if(msg.Length>=20 && msg[0]==0 && ReadInt32BigEndian(msg[12..])==1010
                        && ReadUInt16BigEndian(msg[18..])==3)
                        throw new IOException("The Mac declined High Performance. Select Standard.");
                    var previous=layout;
                    bool changed=cursors.Update(msg,report);
                    if(display!=null && changed && layout!=null)
                    {
                        pending=0;
                        if(previous!=null && previous!=layout) break;
                        if(received) display.Presented(layout);
                    }
                    if(changed && now-lastFullRequest>=500)
                    {
                        RequestCursor(true);
                        lastFullRequest=now;
                        nextCursor=now+100;
                    }
                }
                // Keep cursor metadata flowing without requesting a second video stream.
                if(now>=nextCursor)
                {
                    RequestCursor(false);
                    nextCursor=now+50;
                }
                reorder.Flush(now);
                if(!video.Client.Poll(5000,SelectMode.SelectRead)) continue;
                int size=video.Client.Receive(buffer);
                if(size<23 || (buffer[1]&127)!=100) continue;
                var bytes=buffer.AsSpan(0,size);
                int offset=receiver.Open(bytes,out long index);
                if(offset==0) continue;
                source??=ReadUInt32BigEndian(bytes[8..]);
                frame?.Received(size);
                int length=size-offset-10;
                if((bytes[0]&32)!=0) length-=bytes[size-11];
                if(length<=0) continue;
                reorder.Push(bytes.Slice(offset,length),index,ReadUInt32BigEndian(bytes[4..]),(bytes[1]&128)!=0,now);
            }
        }
    }
}

// Fast path allocates nothing. Hold only packets arriving ahead of a gap.
internal sealed class PacketOrder(HevcPackets hevc)
{
    readonly SortedDictionary<long,(byte[] Bytes,uint Stamp,bool End,long At)> held=new();
    long expected=-1;

    internal void Push(ReadOnlySpan<byte> data,long seq,uint stamp,bool end,long now)
    {
        if(seq<expected) return;
        if(expected<0 || seq==expected)
        {
            hevc.Add(data,seq,stamp,end);
            expected=seq+1;
        }
        else held.TryAdd(seq,(data.ToArray(),stamp,end,now));
        Flush(now);
    }

    internal void Flush(long now)
    {
        while(held.Count>0)
        {
            var (seq,item)=held.First();
            if(seq!=expected && held.Count<32 && now-item.At<10) break;
            held.Remove(seq);
            hevc.Add(item.Bytes,seq,item.Stamp,item.End);
            expected=seq+1;
        }
    }
}

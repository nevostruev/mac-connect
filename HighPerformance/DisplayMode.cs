using static System.Buffers.Binary.BinaryPrimitives;

namespace MacConnect.HP;

internal sealed record DisplayMode(int Width,int Height,int PixelsWide,int PixelsHigh)
{
    public static DisplayMode Fit(int width,int height,int percent)
    {
        // Keep the chosen UI size even when a 2x backing would exceed 4K.
        double desired=Math.Max(100d/percent,Math.Max(960d/width,540d/height));
        double ratio=Math.Min(desired,Math.Min(3840d/width,2160d/height));
        int w=Math.Max(960,(int)Math.Round(width*ratio/2)*2);
        int h=Math.Max(540,(int)Math.Round(height*ratio/2)*2);
        int density=percent>100 && w<=1920 && h<=1080 ? 2 : 1;
        return new(w,h,w*density,h*density);
    }

    public byte[] Configuration()
    {
        // One dynamic virtual display, with the requested mode at index zero.
        const int descriptor=0x9c+28;
        byte[] packet=new byte[12+descriptor];
        packet[0]=0x1d;
        WriteUInt16BigEndian(packet.AsSpan(2),descriptor+8);
        WriteUInt16BigEndian(packet.AsSpan(4),1);
        WriteUInt16BigEndian(packet.AsSpan(6),1);
        var d=packet.AsSpan(12);
        WriteUInt16BigEndian(d,descriptor);
        "Mac Connect"u8.CopyTo(d[2..]);
        WriteInt32BigEndian(d[0x7a..],1);
        WriteInt32BigEndian(d[0x7e..],4);
        WriteSingleBigEndian(d[0x82..],Width*25.4f/110);
        WriteSingleBigEndian(d[0x86..],Height*25.4f/110);
        WriteInt32BigEndian(d[0x8a..],3840);
        WriteInt32BigEndian(d[0x8e..],2160);
        WriteInt32BigEndian(d[0x96..],7);
        WriteUInt16BigEndian(d[0x9a..],1);
        var mode=d[0x9c..];
        WriteInt32BigEndian(mode,PixelsWide);
        WriteInt32BigEndian(mode[4..],PixelsHigh);
        WriteInt32BigEndian(mode[8..],Width);
        WriteInt32BigEndian(mode[12..],Height);
        WriteDoubleBigEndian(mode[16..],60);
        return packet;
    }
}

internal sealed class DynamicDisplay(DisplayMode initial)
{
    public volatile DisplayMode Requested=initial;
    public DisplayMode? Actual => actual;
    volatile DisplayMode? actual;
    // The stream thread owns the transition. A new layout can arrive well
    // before its first video frame, while the previous picture is still up.
    DisplayMode? target;
    public Action<DisplayMode,DisplayMode?>? ResizeProgress;

    public void ResizeSent(DisplayMode mode)
    {
        target=mode;
        ResizeProgress?.Invoke(mode,null);
    }

    public void Presented(DisplayMode? mode)
    {
        actual=mode;
        if(target==null || mode==null) return;
        ResizeProgress?.Invoke(target,mode);
        target=null;
    }
}

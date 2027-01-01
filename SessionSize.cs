using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowRect
{
    public int Left,Top,Right,Bottom;
    public readonly int Width=>Right-Left;
    public readonly int Height=>Bottom-Top;
}

internal readonly record struct SessionSize(int Width,int Height,int Bar,int FrameWidth=0)
{
    int HeightFor(int w)=>Bar+(int)Math.Round((w-FrameWidth)*(double)Height/Width);
    int WidthFor(int h)=>FrameWidth+(int)Math.Round((h-Bar)*(double)Width/Height);

    public WindowRect Fit(WindowRect work,WindowRect current,int minWidth,int? preferredWidth=null)
    {
        int max=Math.Min(work.Width,WidthFor(work.Height));
        int w=Math.Clamp(preferredWidth??(Width+FrameWidth),Math.Min(max,minWidth),max);
        int h=HeightFor(w);
        return Center(work,current,w,h);
    }

    internal static WindowRect Center(WindowRect work,WindowRect current,int w,int h)
    {
        w=Math.Min(work.Width,w);
        h=Math.Min(work.Height,h);
        int x=Math.Clamp(current.Left+(current.Width-w)/2,work.Left,work.Right-w);
        int y=Math.Clamp(current.Top+(current.Height-h)/2,work.Top,work.Bottom-h);
        return new WindowRect{Left=x,Top=y,Right=x+w,Bottom=y+h};
    }

    // WM_SIZING edge codes 1–8. Keep the opposite edge or corner fixed.
    public WindowRect Drag(WindowRect rect,int edge,int minWidth)
    {
        int w=edge switch
        {
            1 or 2=>rect.Width,
            3 or 6=>WidthFor(rect.Height),
            _=>Math.Min(rect.Width,WidthFor(rect.Height))
        };
        w=Math.Max(minWidth,w);
        int h=HeightFor(w);
        if(edge is 1 or 4 or 7) rect.Left=rect.Right-w;
        else rect.Right=rect.Left+w;
        if(edge is 3 or 4 or 5) rect.Top=rect.Bottom-h;
        else rect.Bottom=rect.Top+h;
        return rect;
    }
}

namespace MacConnect.HP;

// Cursor IDs are session-specific. Only replace the paired dark arrowheads
// separated by a clear gap around the hotspot. Preserve other Mac artwork.
internal static class ResizeCursor
{
    internal static int Direction(byte[] data,int w,int h,int hotX,int hotY)
    {
        int count=w*h;
        if(w<8 || h<8 || hotX<2 || hotY<2) return -1;
        List<(int X,int Y)> ink=[];
        double sumX=0,sumY=0;
        for(int i=0;i<count;i++)
        {
            if(data[4*count+i]<150) continue;
            int b=data[4*i],g=data[4*i+1],r=data[4*i+2];
            if(Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))>45) return -1;
            if(r+g+b>300) continue;
            int x=i%w,y=i/w;
            ink.Add((x,y));
            sumX+=x;
            sumY+=y;
        }
        if(ink.Count<12) return -1;
        double cx=sumX/ink.Count,cy=sumY/ink.Count;
        double tolerance=Math.Max(1.5,Math.Max(w,h)*.09);
        if(Math.Abs(hotX-cx)>tolerance || Math.Abs(hotY-cy)>tolerance) return -1;

        // Project onto the four resize axes. Require balanced, tapered
        // halves with their wide ends facing the center.
        for(int axis=0;axis<4;axis++)
        {
            double cos=Math.Cos(axis*Math.PI/4),sin=Math.Sin(axis*Math.PI/4);
            double radius=0,gap=double.MaxValue,breadth=0,offset=0;
            int positive=0;
            foreach(var (x,y) in ink)
            {
                double u=(x-cx)*cos+(y-cy)*sin,v=(y-cy)*cos-(x-cx)*sin;
                radius=Math.Max(radius,Math.Abs(u));
                gap=Math.Min(gap,Math.Abs(u));
                breadth=Math.Max(breadth,Math.Abs(v));
                if(u>0) { positive++; offset+=v; }
            }
            if(radius<4 || gap<radius*.11 || gap>radius*.55 ||
               breadth<radius*.19 || breadth>radius*.65 ||
               Math.Abs(positive*2-ink.Count)>ink.Count*.22 ||
               Math.Abs(offset)>positive*radius*.12) continue;
            int outside=0;
            foreach(var (x,y) in ink)
            {
                double u=Math.Abs((x-cx)*cos+(y-cy)*sin);
                double v=Math.Abs((y-cy)*cos-(x-cx)*sin);
                if(v>breadth*(radius-u)/(radius-gap)+.8) outside++;
            }
            if(outside<=ink.Count/10) return axis;
        }
        return -1;
    }

    // Draw directly at the local pointer resolution with 4x4 coverage
    // samples per pixel. The gap stays centered on the actual click point.
    internal static byte[] Draw(int axis,int size)
    {
        double cos=Math.Cos(axis*Math.PI/4),sin=Math.Sin(axis*Math.PI/4);
        int pixels=size*size;
        byte[] data=new byte[pixels*5];
        for(int p=0;p<pixels;p++)
        {
            int covered=0,white=0;
            for(int j=0;j<4;j++)
            for(int i=0;i<4;i++)
            {
                double x=(p%size-size/2+(i-1.5)/4)*48/size;
                double y=(p/size-size/2+(j-1.5)/4)*48/size;
                double u=Math.Abs(x*cos+y*sin),v=Math.Abs(y*cos-x*sin);
                double edge=Math.Max(3.2-u,(u+1.75*v-12)/2);
                if(edge>1.15) continue;
                covered++;
                if(edge>0) white++;
            }
            if(covered==0) continue;
            data[p*4]=data[p*4+1]=data[p*4+2]=(byte)((255*white+covered/2)/covered);
            data[pixels*4+p]=(byte)((255*covered+8)/16);
        }
        return data;
    }
}

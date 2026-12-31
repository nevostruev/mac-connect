using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class PreviewCache
{
    const int Width=240, Height=135;
    internal static string FileName(Profile p) => Path.Combine(Path.GetTempPath(),"MacConnect",
        Guid.Parse(p.Target.Split('/')[1]).ToString("N")+".png");

    internal static BitmapSource? Load(Profile p)
    {
        try
        {
            using var file=File.OpenRead(FileName(p));
            if(file.Length>256*1024) return null;
            var image=new BitmapImage();
            image.BeginInit();
            image.StreamSource=file;
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=Width;
            image.DecodePixelHeight=Height;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch(Exception) { return null; } // Missing or corrupt temporary file.
    }

    internal static void Save(Profile p,BitmapSource frame)
    {
        try
        {
            var path=FileName(p);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var visual=new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
            using(var dc=visual.RenderOpen())
                dc.DrawImage(frame,new Rect(0,0,Width,Height));
            var tiny=new RenderTargetBitmap(Width,Height,96,96,PixelFormats.Pbgra32);
            tiny.Render(visual);
            // Blur before writing, so even the cached file contains only averaged pixels.
            var pixels=new byte[Width*Height*4];
            tiny.CopyPixels(pixels,Width*4,0);
            var blurred=new byte[pixels.Length];
            for(int y=0;y<Height;y++)
            for(int x=0;x<Width;x++)
            for(int c=0;c<4;c++)
            {
                int sum=0;
                for(int j=-1;j<=1;j++)
                for(int i=-1;i<=1;i++)
                    sum+=pixels[4*(Math.Clamp(y+j,0,Height-1)*Width+Math.Clamp(x+i,0,Width-1))+c];
                blurred[4*(y*Width+x)+c]=(byte)(sum/9);
            }
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Width,Height,96,96,
                PixelFormats.Bgra32,null,blurred,Width*4)));
            using var output=File.Create(path);
            encoder.Save(output);
        }
        catch(Exception) { /* A temporary preview is optional. */ }
    }

    internal static void Remove(Profile p)
    {
        try { File.Delete(FileName(p)); }
        catch(IOException) {}
        catch(UnauthorizedAccessException) {}
    }
}

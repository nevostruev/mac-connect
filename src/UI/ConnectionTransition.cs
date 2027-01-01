using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

public partial class MainWindow
{
    bool CanAnimate => IsVisible && WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation;
    Rect openingCard;

    void PrepareEntrance()
    {
        hasFrame=false;
        openingCard=CanAnimate ? ScreenBounds(Login,CardBounds()) : Rect.Empty;
        Login.MaxWidth=Login.ActualWidth;
        Login.MaxHeight=Login.ActualHeight;
        var card=(Tabs.SelectedIndex==0 ? Computers : Saved).SelectedItem as Card;
        PreviewImage.Source=card?.Account==Account() ? card?.Preview : null;
        Waiting.Visibility=Visibility.Visible;
    }

    Rect CardBounds()
    {
        var list=Tabs.SelectedIndex==0 ? Computers : Saved;
        if(list.SelectedItem!=null &&
           list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is FrameworkElement item &&
           item.IsVisible && item.ActualWidth>0 && item.ActualHeight>0)
        {
            var bounds=new Rect(item.TranslatePoint(new Point(),Login),item.RenderSize);
            bounds.Intersect(new Rect(list.TranslatePoint(new Point(),Login),list.RenderSize));
            if(bounds.Width>20 && bounds.Height>20) return bounds;
        }
        return Rect.Empty;
    }

    internal static Matrix EntranceTransform(Size size,Rect card)
    {
        var matrix=Matrix.Identity;
        if(card.IsEmpty)
            matrix.ScaleAt(.86,.86,size.Width/2,size.Height/2);
        else
        {
            matrix.Scale(card.Width/size.Width,card.Height/size.Height);
            matrix.Translate(card.X,card.Y);
        }
        return matrix;
    }

    static Rect ScreenBounds(FrameworkElement element,Rect bounds) => bounds.IsEmpty ? Rect.Empty :
        new Rect(element.PointToScreen(bounds.TopLeft),element.PointToScreen(bounds.BottomRight));

    internal Task AnimateEntrance()
    {
        Login.IsHitTestVisible=false;
        UpdateLayout();
        if(Desktop.ActualWidth<=0 || Desktop.ActualHeight<=0) { FinishTransition(); return Task.CompletedTask; }
        var card=openingCard.IsEmpty ? Rect.Empty :
            new Rect(Desktop.PointFromScreen(openingCard.TopLeft),Desktop.PointFromScreen(openingCard.BottomRight));
        Lift.Visibility=Visibility.Visible;
        return Animate(Desktop,EntranceTransform(Desktop.RenderSize,card),false,FinishTransition);
    }

    // Use physical pixels throughout the overlay. Each endpoint can have its own
    // monitor scale, and the restored library need not overlap the session at all.
    internal static Matrix ReturnTransform(Rect sessionBounds,Rect target)
    {
        target.Offset(-sessionBounds.X,-sessionBounds.Y);
        return EntranceTransform(sessionBounds.Size,target);
    }

    async Task AnimateReturn(Rect from,double bar)
    {
        Desktop.Visibility=Visibility.Collapsed;
        Login.Visibility=Visibility.Visible;
        UpdateLayout();
        var card=CardBounds();
        if(card.IsEmpty)
            card=Rect.Transform(new Rect(Login.RenderSize),EntranceTransform(Login.RenderSize,Rect.Empty));
        var to=ScreenBounds(Login,card);
        if(to.Width<=0 || to.Height<=0) return;
        var area=Rect.Union(from,to);
        // Avoid allocating a huge transparent surface on widely separated monitors.
        if(area.Width*area.Height>32000000) return;
        var overlay=new ReturnOverlay(from,area,Screen.Source,bar) { Owner=this };
        try
        {
            if(overlay.Place(area))
                await Animate(overlay.Frame,ReturnTransform(from,to),true);
        }
        finally { overlay.Close(); }
    }

    internal sealed class ReturnOverlay : Window
    {
        internal Border Frame { get; }

        internal ReturnOverlay(Rect from,Rect area,ImageSource source,double bar)
        {
            WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;
            AllowsTransparency=true;
            Background=Brushes.Transparent;
            ShowActivated=ShowInTaskbar=IsHitTestVisible=false;
            Width=Height=1;
            Frame=new Border {
                Width=from.Width,Height=from.Height,Background=SystemColors.ControlBrush,
                Padding=new Thickness(0,Math.Clamp(bar,0,from.Height),0,0),
                Child=new Border { Background=Brushes.Black,Child=new Image { Source=source,Stretch=Stretch.Uniform } }
            };
            Canvas.SetLeft(Frame,from.Left-area.Left);
            Canvas.SetTop(Frame,from.Top-area.Top);
            var canvas=new Canvas { Width=area.Width,Height=area.Height,Children={Frame} };
            Content=new Viewbox { Stretch=Stretch.Fill,Child=canvas };
        }

        internal bool Place(Rect area)
        {
            Show();
            return SetWindowPos(new WindowInteropHelper(this).Handle,IntPtr.Zero,
                (int)Math.Round(area.Left),(int)Math.Round(area.Top),
                (int)Math.Round(area.Width),(int)Math.Round(area.Height),0x14);
        }
    }

    // Never resize the live session for each tick of the animation.
    internal static Task Animate(FrameworkElement surface,Matrix matrix,bool returning,Action? complete=null)
    {
        var finished=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scale=new ScaleTransform();
        var offset=new TranslateTransform();
        var transform=new TransformGroup { Children={scale,offset} };
        surface.RenderTransform=transform;
        var duration=TimeSpan.FromMilliseconds(returning ? 240 : 340);
        DoubleAnimation Motion(double small,double full)=>new(returning ? full : small,returning ? small : full,duration)
        {
            EasingFunction=new CubicEase { EasingMode=returning ? EasingMode.EaseInOut : EasingMode.EaseOut }
        };
        var motion=Motion(matrix.M11,1);
        motion.Completed+=(_,_)=>{
            if(surface.RenderTransform==transform) complete?.Invoke();
            finished.SetResult();
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,Motion(matrix.M22,1));
        offset.BeginAnimation(TranslateTransform.XProperty,Motion(matrix.OffsetX,0));
        offset.BeginAnimation(TranslateTransform.YProperty,Motion(matrix.OffsetY,0));
        var fade=new DoubleAnimation(returning ? 1 : 0,returning ? 0 : 1,TimeSpan.FromMilliseconds(100))
            { BeginTime=returning ? duration-TimeSpan.FromMilliseconds(100) : TimeSpan.Zero };
        surface.BeginAnimation(OpacityProperty,fade);
        return finished.Task;
    }

    void FinishTransition()
    {
        Desktop.RenderTransform=Transform.Identity;
        Desktop.BeginAnimation(OpacityProperty,null);
        Lift.Visibility=Visibility.Collapsed;
        Login.Visibility=Desktop.Visibility==Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Login.MaxWidth=Login.MaxHeight=double.PositiveInfinity;
        Login.IsHitTestVisible=true;
    }

    internal void FramePresented()
    {
        if(hasFrame) return;
        hasFrame=true;
        if(Waiting.Visibility!=Visibility.Visible) return;
        if(!CanAnimate) { ClearWaiting(); return; }
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(140));
        fade.Completed+=(_,_)=>ClearWaiting();
        Waiting.BeginAnimation(OpacityProperty,fade);
    }

    void ClearWaiting()
    {
        Waiting.BeginAnimation(OpacityProperty,null);
        Waiting.Visibility=Visibility.Collapsed;
        PreviewImage.Source=null;
    }
}

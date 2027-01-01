using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

public partial class MainWindow
{
    bool CanAnimate => IsVisible && WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation;
    Size librarySize;

    void PrepareEntrance()
    {
        hasFrame=false;
        librarySize=Login.RenderSize;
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
            var bounds=new Rect(item.TranslatePoint(new Point(),Desktop),item.RenderSize);
            bounds.Intersect(new Rect(list.TranslatePoint(new Point(),Desktop),list.RenderSize));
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

    // Animate the compositor transform only. Resizing the real window every tick
    // would also send a stream of resolution requests to the Mac.
    internal Task AnimateDesktop(bool returning)
    {
        // Keep the same card layout in both directions even in a larger session.
        Login.MaxWidth=librarySize.Width;
        Login.MaxHeight=librarySize.Height;
        Login.IsHitTestVisible=false;
        Login.Visibility=Visibility.Visible;
        UpdateLayout();
        if(Desktop.ActualWidth<=0 || Desktop.ActualHeight<=0) { FinishTransition(); return Task.CompletedTask; }
        var finished=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var matrix=EntranceTransform(Desktop.RenderSize,CardBounds());
        var scale=new ScaleTransform();
        var offset=new TranslateTransform();
        var transform=new TransformGroup { Children={scale,offset} };
        Desktop.RenderTransform=transform;
        Lift.Visibility=Visibility.Visible;
        var duration=TimeSpan.FromMilliseconds(returning ? 240 : 340);
        DoubleAnimation Motion(double small,double full)=>new(returning ? full : small,returning ? small : full,duration)
        {
            EasingFunction=new CubicEase { EasingMode=returning ? EasingMode.EaseInOut : EasingMode.EaseOut }
        };
        var motion=Motion(matrix.M11,1);
        motion.Completed+=(_,_)=>{
            if(Desktop.RenderTransform==transform)
            {
                if(returning) Desktop.Visibility=Visibility.Collapsed;
                FinishTransition();
            }
            finished.SetResult();
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,Motion(matrix.M22,1));
        offset.BeginAnimation(TranslateTransform.XProperty,Motion(matrix.OffsetX,0));
        offset.BeginAnimation(TranslateTransform.YProperty,Motion(matrix.OffsetY,0));
        var fade=new DoubleAnimation(returning ? 1 : 0,returning ? 0 : 1,TimeSpan.FromMilliseconds(100))
            { BeginTime=returning ? duration-TimeSpan.FromMilliseconds(100) : TimeSpan.Zero };
        Desktop.BeginAnimation(OpacityProperty,fade);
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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace ClaudeSplit;

public sealed class TileField : Control
{
    private static readonly IBrush Face = new LinearGradientBrush {
        StartPoint = new RelativePoint(0,0,RelativeUnit.Relative),
        EndPoint = new RelativePoint(0,1,RelativeUnit.Relative),
        GradientStops = new GradientStops { new(Color.Parse("#121119"),0),new(Color.Parse("#08080D"),1) }
    };
    private static readonly Pen Edge = new(Brush.Parse("#201C2A"),1);
    private static readonly IBrush Background = Brush.Parse("#07070A");
    private Window? owner;
    private readonly Avalonia.Threading.DispatcherTimer tick = new() { Interval=TimeSpan.FromMilliseconds(210) };
    private bool moving=true, queued;
    private TimeSpan last, origin;
    private Point cursor=new(-1000,-1000), drift;
    public void Attach(Window window) {
        owner=window;
        tick.Tick += (_,_) => Schedule();
        window.PropertyChanged += (_,e) => {
            if(e.Property==Window.WindowStateProperty||e.Property==IsVisibleProperty) SyncClock();
        };
        window.AddHandler(InputElement.PointerMovedEvent,(_,e) => {
            if(e.Source is TileField) cursor=e.GetPosition(this);
            else cursor=new(-1000,-1000);
        },RoutingStrategies.Tunnel);
        window.PointerExited += (_,_) => cursor=new(-1000,-1000);
        SyncClock();
    }
    public void SetAnimation(bool value) {
        moving=value;
        if(!moving) { drift=default; last=default; }
        InvalidateVisual();
        SyncClock();
    }
    private void SyncClock() {
        if(moving && owner is {IsVisible:true,WindowState:not WindowState.Minimized}) {
            tick.Start();
            Schedule();
        } else tick.Stop();
    }

    private void Schedule() {
        if(queued||!moving||owner is not {IsVisible:true,WindowState:not WindowState.Minimized}) return;
        queued=true;
        owner.RequestAnimationFrame(Frame);
    }
    private void Frame(TimeSpan time) {
        queued=false;
        if(!moving||owner is not {IsVisible:true,WindowState:not WindowState.Minimized}) return;
        if(time-last>=TimeSpan.FromMilliseconds(90)) {
            if(origin==default) origin=time;
            last=time;
            var target=cursor.X<0 ? new Point(Math.Sin((time-origin).TotalSeconds*.31)*8,0)
                : new Point((cursor.X/Math.Max(1,Bounds.Width)-.5)*24,(cursor.Y/Math.Max(1,Bounds.Height)-.5)*24);
            drift=new Point(drift.X+(target.X-drift.X)*.06,drift.Y+(target.Y-drift.Y)*.06);
            InvalidateVisual();
        }
    }
    public override void Render(DrawingContext context) {
        var width=Bounds.Width;
        var height=Bounds.Height;
        if(width<=0||height<=0) return;
        context.FillRectangle(Background,new Rect(Bounds.Size));
        using var clip=context.PushClip(new Rect(Bounds.Size));
        double t=(last-origin).TotalSeconds;
        double sweeper=(width+height*.46+320)*Math.Min(1,(t+2.8)%11/9)-190;
        double pitch=Math.Max(84,width/12);
        using var transform=context.PushTransform(Matrix.CreateRotation(-.034)*Matrix.CreateTranslation(drift.X,drift.Y));
        for(int y=-1;y<height/(pitch*.83)+1;y++) {
            for(int x=-1;x<width/pitch+2;x++) {
                var center=new Point(x*pitch+pitch*.5,y*pitch*.83+pitch*.4);
                double distance=Math.Abs(center.X+center.Y*.46-sweeper);
                double glow=moving ? Math.Max(0,1-distance/160) : .10;
                if(moving && cursor.X>=0) {
                    double d=Math.Sqrt(Math.Pow(center.X-cursor.X,2)+Math.Pow(center.Y-cursor.Y,2));
                    glow=Math.Max(glow,Math.Max(0,1-d/240));
                }
                double edgeScale=1-.1*Math.Min(1,Math.Abs(center.X-width/2)/(width/2));
                double w=(pitch-8)*edgeScale, h=pitch*.83-8;
                var tile=new Rect(center.X-w/2,center.Y-h/2,w,h);
                if(glow>.05) {
                    byte opacity=(byte)(glow*82);
                    context.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(opacity/3),220,25,83)),null,tile.Inflate(6),18,18);
                    context.DrawRectangle(new SolidColorBrush(Color.FromArgb(opacity,243,36,94)),null,tile.Inflate(2),15,15);
                }
                context.DrawRectangle(Face,Edge,tile,13,13);
            }
        }
    }
}

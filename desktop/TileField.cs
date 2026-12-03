using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace ClaudeSplit;

public sealed class TileField : Control
{
    private static readonly IBrush Background=Brush.Parse("#08060C");
    private static readonly IBrush Face=new LinearGradientBrush {
        StartPoint=new(0,0,RelativeUnit.Relative),
        EndPoint=new(0,1,RelativeUnit.Relative),
        GradientStops=new GradientStops {new(Color.Parse("#1C1321"),0),new(Color.Parse("#100A15"),1)}
    };
    private static readonly IBrush Side=Brush.Parse("#2B1728");
    private static readonly Pen Edge=new(Brush.Parse("#36243A"),1);

    private Window? owner;
    private bool moving=true, queued;
    private Point pointer, light;
    private bool pointerInside, positioned;
    private TimeSpan previous, nextPaint;
    private double tiltAmount;
    private Color accent=Color.Parse("#F06B9B");
    private Size tileBounds;
    private (Point Center, Rect Bounds)[] tiles=[];
    private (IBrush Halo,IBrush Rim)[] palette=[];

    public void Attach(Window window) {
        owner=window;
        SetAccent(accent);
        window.PropertyChanged+=(_,e)=>{
            if(e.Property==Window.WindowStateProperty||e.Property==IsVisibleProperty) Schedule();
        };
        window.AddHandler(InputElement.PointerMovedEvent,(_,e)=>{
            pointer=e.GetPosition(this);
            pointerInside=true;
            Schedule();
        },RoutingStrategies.Tunnel,true);
        window.PointerExited+=(_,_)=>{pointerInside=false; Schedule();};
        Schedule();
    }

    public void SetAccent(Color color) {
        accent=color;
        palette=Enumerable.Range(0,33).Select(i=>(
            (IBrush)new SolidColorBrush(Color.FromArgb((byte)(i*2),accent.R,accent.G,accent.B)),
            (IBrush)new SolidColorBrush(Color.FromArgb((byte)(i*5),accent.R,accent.G,accent.B)))).ToArray();
        InvalidateVisual();
    }

    public void SetAnimation(bool value) {
        moving=value;
        previous=default;
        nextPaint=default;
        InvalidateVisual();
        Schedule();
    }

    private void Schedule() {
        if(queued||!moving||owner is not {IsVisible:true,WindowState:not WindowState.Minimized}) return;
        queued=true;
        owner.RequestAnimationFrame(Frame);
    }

    private void Frame(TimeSpan now) {
        queued=false;
        if(!moving||owner is not {IsVisible:true,WindowState:not WindowState.Minimized}) return;
        if(now<nextPaint) { Schedule(); return; }
        var elapsed=previous==default?.03:Math.Clamp((now-previous).TotalSeconds,.01,.065);
        previous=now;
        nextPaint=now+TimeSpan.FromMilliseconds(23);
        var target=pointerInside?pointer:new Point(Bounds.Width*.58,Bounds.Height*.44);
        var targetTilt=pointerInside?1.0:0.0;
        var easing=1-Math.Exp(-elapsed*15);
        if(!positioned) {light=target; positioned=true;}
        light=new Point(light.X+(target.X-light.X)*easing,light.Y+(target.Y-light.Y)*easing);
        tiltAmount+=(targetTilt-tiltAmount)*easing;
        var remaining=new Vector(target.X-light.X,target.Y-light.Y);
        if(remaining.Length<.55 && Math.Abs(targetTilt-tiltAmount)<.008) {
            light=target;
            tiltAmount=targetTilt;
            previous=default;
            nextPaint=default;
            InvalidateVisual();
            return;
        }
        InvalidateVisual();
        Schedule();
    }
    private void CacheTiles(Size size) {
        if(tileBounds==size) return;
        tileBounds=size;
        double pitch=Math.Max(92,size.Width/11);
        var list=new List<(Point,Rect)>();
        for(double y=-pitch;y<size.Height+pitch;y+=pitch*.78)
            for(double x=-pitch;x<size.Width+pitch;x+=pitch) {
                var rect=new Rect(x,y,pitch-8,pitch*.78-8);
                list.Add((rect.Center,rect));
            }
        tiles=list.ToArray();
    }

    private static void DrawTiltedTile(DrawingContext context, Rect tile, Vector direction, double strength)
    {
        const double maxAngle = .69;
        const double camera = 250;
        const double depth = 7;
        var center = tile.Center;
        var axisScale = maxAngle * strength / Math.Max(40, direction.Length);
        // Rotate around the tile's own center. Its outward normal turns toward the pointer.
        var pitch = -direction.Y * axisScale;
        var yaw = direction.X * axisScale;
        var (sinX, cosX) = Math.SinCos(pitch);
        var (sinY, cosY) = Math.SinCos(yaw);
        var halfWidth = tile.Width / 2;
        var halfHeight = tile.Height / 2;

        Point Project(double x,double y,double z) {
            var rotatedY=y*cosX-z*sinX;
            var firstZ=y*sinX+z*cosX;
            var rotatedX=x*cosY+firstZ*sinY;
            var rotatedZ=firstZ*cosY-x*sinY;
            var perspective=camera/(camera-rotatedZ);
            return new Point(center.X+rotatedX*perspective,center.Y+rotatedY*perspective);
        }

        StreamGeometry FaceAt(double z) {
            var a=Project(-halfWidth,-halfHeight,z);
            var b=Project(halfWidth,-halfHeight,z);
            var c=Project(halfWidth,halfHeight,z);
            var d=Project(-halfWidth,halfHeight,z);
            var path=new StreamGeometry();
            using var geometry=path.Open();
            geometry.BeginFigure(Lerp(a,b,.12),true);
            geometry.LineTo(Lerp(b,a,.12));
            geometry.QuadraticBezierTo(b,Lerp(b,c,.16));
            geometry.LineTo(Lerp(c,b,.16));
            geometry.QuadraticBezierTo(c,Lerp(c,d,.12));
            geometry.LineTo(Lerp(d,c,.12));
            geometry.QuadraticBezierTo(d,Lerp(d,a,.16));
            geometry.LineTo(Lerp(a,d,.16));
            geometry.QuadraticBezierTo(a,Lerp(a,b,.12));
            geometry.EndFigure(true);
            return path;
        }

        context.DrawGeometry(Side,null,FaceAt(-depth));
        context.DrawGeometry(Face,Edge,FaceAt(0));
    }

    private static Point Lerp(Point a,Point b,double weight) =>
        new(a.X+(b.X-a.X)*weight,a.Y+(b.Y-a.Y)*weight);

    public override void Render(DrawingContext context) {
        var size=Bounds.Size;
        if(size.Width<=0||size.Height<=0) return;
        CacheTiles(size);
        var point=moving&&positioned?light:new Point(size.Width*.58,size.Height*.44);
        context.FillRectangle(Background,new Rect(size));
        using var clip=context.PushClip(new Rect(size));
        foreach(var (center,tile) in tiles) {
            var direction=new Vector(point.X-center.X,point.Y-center.Y);
            double distance=direction.Length;
            double intensity=Math.Max(0,1-distance/345);
            int level=(int)(intensity*32);
            if(level>0&&palette.Length>level) {
                context.DrawRectangle(palette[level].Halo,null,tile.Inflate(7),19,19);
                context.DrawRectangle(palette[level].Rim,null,tile.Inflate(2),15,15);
            }
            // The light and tilt taper smoothly to zero instead of breaking at a fixed ring.
            double tilt=tiltAmount*intensity*intensity*(3-2*intensity);
            if(moving&&tilt>.035&&distance>1) DrawTiltedTile(context,tile,direction,tilt);
            else context.DrawRectangle(Face,Edge,tile,13,13);
        }
    }
}
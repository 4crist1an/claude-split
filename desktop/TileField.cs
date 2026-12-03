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
    private static readonly IBrush Recess=Brush.Parse("#0C0810");
    private static readonly Pen Edge=new(Brush.Parse("#36243A"),1);

    private Window? owner;
    private bool moving=true, queued;
    private Point pointer, light;
    private bool pointerInside, positioned;
    private TimeSpan previous, nextPaint;
    private double lightAmount;
    private Color accent=Color.Parse("#F06B9B");
    private Size tileBounds;
    private (Point Center, Rect Bounds)[] tiles=[];
    private const double LightRadius = 345;
    private const int LightSteps = 24;
    private IBrush lamp = Brushes.Transparent;
    private Pen[] ambientEdges = [];
    private Pen[] cornerGlow = [];
    private Pen[] cornerRim = [];

    public void Attach(Window window) {
        owner=window;
        SetAccent(accent);
        window.PropertyChanged+=(_,e)=>{
            if(e.Property!=Window.WindowStateProperty && e.Property!=IsVisibleProperty) return;
            if(!window.IsVisible || window.WindowState==WindowState.Minimized) {
                pointerInside=false;
                lightAmount=0;
                positioned=false;
                nextPaint=default;
                previous=default;
                InvalidateVisual();
            } else Schedule();
        };
        window.AddHandler(InputElement.PointerMovedEvent,(_,e)=>{
            pointer=e.GetPosition(this);
            if(!pointerInside && lightAmount<.008) { light=pointer; positioned=true; }
            pointerInside=true;
            Schedule();
        },RoutingStrategies.Tunnel,true);
        window.PointerExited+=(_,_)=>{pointerInside=false; Schedule();};
        Schedule();
    }

    public void SetAccent(Color color) {
        accent=color;
        var warm = Blend(accent, Color.FromRgb(255,235,215), .42);
        lamp = new RadialGradientBrush {
            Center = new RelativePoint(.5,.5,RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(.5,.5,RelativeUnit.Relative),
            RadiusX = new RelativeScalar(.5,RelativeUnit.Relative),
            RadiusY = new RelativeScalar(.5,RelativeUnit.Relative),
            GradientStops = new GradientStops {
                new(Alpha(warm,218),0),
                new(Alpha(accent,171),.17),
                new(Alpha(accent,83),.46),
                new(Alpha(accent,26),.74),
                new(Alpha(accent,0),1)
            }
        };
        ambientEdges = new Pen[LightSteps+1];
        cornerGlow = new Pen[LightSteps+1];
        cornerRim = new Pen[LightSteps+1];
        var rim = Color.Parse("#36243A");
        for (int level=0; level<=LightSteps; level++) {
            double strength=level/(double)LightSteps;
            ambientEdges[level]=new Pen(new SolidColorBrush(Blend(rim,accent,.31*strength)),1);
            cornerGlow[level]=new Pen(new SolidColorBrush(Alpha(accent,(byte)(96*strength))),4.2,
                lineCap:PenLineCap.Round);
            cornerRim[level]=new Pen(new SolidColorBrush(Alpha(warm,(byte)(235*strength))),1.3,
                lineCap:PenLineCap.Round);
        }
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
        var target=pointerInside ? pointer : light;
        var targetTilt=pointerInside?1.0:0.0;
        var easing=1-Math.Exp(-elapsed*15);
        if(!positioned) {light=target; positioned=true;}
        light=new Point(light.X+(target.X-light.X)*easing,light.Y+(target.Y-light.Y)*easing);
        lightAmount+=(targetTilt-lightAmount)*easing;
        var remaining=new Vector(target.X-light.X,target.Y-light.Y);
        if(remaining.Length<.55 && Math.Abs(targetTilt-lightAmount)<.008) {
            light=target;
            lightAmount=targetTilt;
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

    private void DrawLitTile(DrawingContext context, Rect tile, Vector direction, double strength, int level)
    {
        const double maxAngle = .74;
        const double camera = 235;
        const double depth = 7;
        var center = tile.Center;
        var distance = direction.Length;
        var length = Math.Max(distance, .001);
        var ux = direction.X / length;
        var uy = direction.Y / length;
        var angleToLight = maxAngle * strength * Math.Min(1, distance / 54);
        var (sin, cos) = Math.SinCos(angleToLight);
        var halfWidth = tile.Width / 2;
        var halfHeight = tile.Height / 2;

        Vector ProjectOffset(double x,double y,double z) {
            // Rotate the component along the cursor vector. The front normal
            // becomes (ux * sin, uy * sin, cos), aiming at the pointer in screen space.
            double along = x * ux + y * uy;
            // Recover most of the projected width that rotation would otherwise
            // take from the tile. The center and regular grid remain anchored.
            double restoredAlong = along * (.08 + .92 / cos);
            double offset = restoredAlong * cos - along + z * sin;
            double raised = z * cos - restoredAlong * sin;
            double perspective = camera / (camera - raised);
            return new Vector((x+ux*offset)*perspective,(y+uy*offset)*perspective);
        }
        var topLeft = ProjectOffset(-halfWidth,-halfHeight,0);
        var topRight = ProjectOffset(halfWidth,-halfHeight,0);
        var bottomRight = ProjectOffset(halfWidth,halfHeight,0);
        var bottomLeft = ProjectOffset(-halfWidth,halfHeight,0);
        double widthEnvelope = Math.Max(Math.Max(Math.Abs(topLeft.X), Math.Abs(topRight.X)),
            Math.Max(Math.Abs(bottomLeft.X), Math.Abs(bottomRight.X)));
        double heightEnvelope = Math.Max(Math.Max(Math.Abs(topLeft.Y), Math.Abs(topRight.Y)),
            Math.Max(Math.Abs(bottomLeft.Y), Math.Abs(bottomRight.Y)));
        double scaleX = Math.Min(1, (halfWidth + .65) / widthEnvelope);
        double scaleY = Math.Min(1, (halfHeight + .65) / heightEnvelope);

        Point Project(double x,double y,double z) {
            var warped = ProjectOffset(x,y,z);
            return new Point(center.X+warped.X*scaleX,center.Y+warped.Y*scaleY);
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

        if (strength > .035) {
            // The dark recess stays in its cell as the face turns above it.
            context.DrawRectangle(Recess,null,tile,13,13);
            context.DrawGeometry(Side,null,FaceAt(-depth));
        }
        var surface=FaceAt(0);
        context.DrawGeometry(Face,ambientEdges[level],surface);

        if (level < 3) return;
        var lightCenter=center+direction;
        var a=Project(-halfWidth,-halfHeight,0);
        var b=Project(halfWidth,-halfHeight,0);
        var c=Project(halfWidth,halfHeight,0);
        var d=Project(-halfWidth,halfHeight,0);
        DrawCorner(d,a,b,.16,.12);
        DrawCorner(a,b,c,.12,.16);
        DrawCorner(b,c,d,.16,.12);
        DrawCorner(c,d,a,.12,.16);

        void DrawCorner(Point previous,Point corner,Point next,double insetIn,double insetOut) {
            var start=Lerp(corner,previous,insetIn);
            var end=Lerp(corner,next,insetOut);
            var bevelCenter=Lerp(Lerp(start,end,.5),corner,.5);
            double distanceToLamp=new Vector(lightCenter.X-bevelCenter.X,lightCenter.Y-bevelCenter.Y).Length;
            double proximity=Math.Max(0,1-distanceToLamp/LightRadius);
            var cornerLevel=(int)Math.Round(LightSteps*proximity*proximity*(3-2*proximity));
            if(cornerLevel<3) return;
            var curve=new StreamGeometry();
            using(var builder=curve.Open()) {
                builder.BeginFigure(start,false);
                builder.QuadraticBezierTo(corner,end);
                builder.EndFigure(false);
            }
            context.DrawGeometry(null,cornerGlow[cornerLevel],curve);
            context.DrawGeometry(null,cornerRim[cornerLevel],curve);
        }
    }
    private static Point Lerp(Point a,Point b,double weight) =>
        new(a.X+(b.X-a.X)*weight,a.Y+(b.Y-a.Y)*weight);

    public override void Render(DrawingContext context) {
        var size=Bounds.Size;
        if(size.Width<=0||size.Height<=0) return;
        CacheTiles(size);
        double presence=moving && positioned ? lightAmount : 0;
        var point=light;
        context.FillRectangle(Background,new Rect(size));
        using var clip=context.PushClip(new Rect(size));
        if(presence>0) {
            using var lampOpacity=context.PushOpacity(presence);
            context.DrawEllipse(lamp,null,point,LightRadius,LightRadius);
        }
        foreach(var (center,tile) in tiles) {
            var direction=new Vector(point.X-center.X,point.Y-center.Y);
            double distance=direction.Length;
            double near=Math.Max(0,1-distance/LightRadius);
            var intensity=presence*near*near*(3-2*near);
            var level=(int)Math.Round(intensity*LightSteps);
            if (level>0 && ambientEdges.Length>level)
                DrawLitTile(context,tile,direction,intensity,level);
            else context.DrawRectangle(Face,Edge,tile,13,13);
        }
    }

    private static Color Alpha(Color color,byte alpha) => Color.FromArgb(alpha,color.R,color.G,color.B);

    private static Color Blend(Color a,Color b,double amount) => Color.FromRgb(
        (byte)Math.Round(a.R+(b.R-a.R)*amount),
        (byte)Math.Round(a.G+(b.G-a.G)*amount),
        (byte)Math.Round(a.B+(b.B-a.B)*amount));
}
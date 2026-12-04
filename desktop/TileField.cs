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
    private double rayPhase;
    private Color accent=Color.Parse("#F06B9B");
    private Size tileBounds;
    private (Point Center, Rect Bounds)[] tiles=[];
    private const double LightRadius = 345;
    private const int LightSteps = 24;
    private const int ReflectionAngles = 12;
    private IBrush lamp = Brushes.Transparent;
    private RayLayer[] rays = [];
    private sealed record RayLayer(double Angle, StreamGeometry Shape, IBrush Brush);
    private Pen[] ambientEdges = [];
    private Pen[] highlights = [];
    private Pen[] cornerGlow = [];
    private Pen[] cornerRim = [];
    private IBrush[,] reflections = new IBrush[0,0];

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
        rays = CreateRays(accent,warm);
        ambientEdges = new Pen[LightSteps+1];
        highlights = new Pen[LightSteps+1];
        cornerGlow = new Pen[LightSteps+1];
        cornerRim = new Pen[LightSteps+1];
        reflections = new IBrush[LightSteps+1,ReflectionAngles];
        var rim = Color.Parse("#36243A");
        for (int level=0; level<=LightSteps; level++) {
            double strength=level/(double)LightSteps;
            ambientEdges[level]=new Pen(new SolidColorBrush(Blend(rim,accent,.31*strength)),1);
            highlights[level]=new Pen(new SolidColorBrush(Alpha(warm,(byte)(206*strength))),1.4, lineCap:PenLineCap.Round);
            cornerGlow[level]=new Pen(new SolidColorBrush(Alpha(accent,(byte)(88*strength))),3.8,
                lineCap:PenLineCap.Round);
            cornerRim[level]=new Pen(new SolidColorBrush(Alpha(warm,(byte)(222*strength))),1.35,
                lineCap:PenLineCap.Round);
            for (int angle=0; angle<ReflectionAngles; angle++) {
                double radians=angle*2*Math.PI/ReflectionAngles;
                double x=Math.Cos(radians)*.5, y=Math.Sin(radians)*.5;
                reflections[level,angle]=new LinearGradientBrush {
                    StartPoint=new RelativePoint(.5+x,.5+y,RelativeUnit.Relative),
                    EndPoint=new RelativePoint(.5-x,.5-y,RelativeUnit.Relative),
                    GradientStops=new GradientStops {
                        new(Alpha(warm,(byte)(43*strength)),0),
                        new(Alpha(accent,(byte)(15*strength)),.30),
                        new(Alpha(accent,0),.78)
                    }
                };
            }
        }
        InvalidateVisual();
    }

    private static RayLayer[] CreateRays(Color color,Color warm)
    {
        (double Angle,double Length,double Spread,double Intensity)[] beams = [
            (-.52,610,47,1),(-.74,480,26,.61),(2.58,505,42,.78),
            (.67,390,34,.59),(-2.01,335,28,.46)
        ];
        (double Width,double Opacity)[] layers = [(1,.09),(.83,.12),(.66,.14),(.49,.17),(.33,.19),(.19,.20)];
        var result=new List<RayLayer>();
        foreach(var (angle,length,spread,intensity) in beams)
            foreach(var (width,opacity) in layers) {
                double far=spread*width;
                var shape=new StreamGeometry();
                using(var path=shape.Open()) {
                    path.BeginFigure(new Point(0,-2),true);
                    path.LineTo(new Point(length,-far));
                    path.LineTo(new Point(length,far));
                    path.LineTo(new Point(0,2));
                    path.EndFigure(true);
                }
                double alpha=opacity*intensity;
                var brush=new LinearGradientBrush {
                    StartPoint=new RelativePoint(0,.5,RelativeUnit.Relative),
                    EndPoint=new RelativePoint(1,.5,RelativeUnit.Relative),
                    GradientStops=new GradientStops {
                        new(Alpha(warm,(byte)(82*alpha)),0),
                        new(Alpha(color,(byte)(139*alpha)),.17),
                        new(Alpha(color,(byte)(64*alpha)),.58),
                        new(Alpha(color,(byte)(15*alpha)),.86),
                        new(Alpha(color,0),1)
                    }
                };
                result.Add(new RayLayer(angle,shape,brush));
            }
        return result.ToArray();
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
        nextPaint=now+TimeSpan.FromMilliseconds(34);
        rayPhase += elapsed * .9;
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
            InvalidateVisual();
            if(pointerInside) Schedule();
            else { previous=default; nextPaint=default; }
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

    private void DrawLitTile(DrawingContext context, Rect tile, Vector direction, double strength)
    {
        const double maxAngle = .69;
        const double camera = 250;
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

        Point Project(double x,double y,double z) {
            // Rotate the component along the cursor vector. The front normal
            // becomes (ux * sin, uy * sin, cos), aiming at the pointer in screen space.
            double along = x * ux + y * uy;
            double offset = along * (cos - 1) + z * sin;
            double raised = z * cos - along * sin;
            double perspective = camera / (camera - raised);
            return new Point(center.X+(x+ux*offset)*perspective,center.Y+(y+uy*offset)*perspective);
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

        if (strength > .035) context.DrawGeometry(Side,null,FaceAt(-depth));
        var surface=FaceAt(0);
        var lightCenter=center+direction;
        var faceLight=ReflectionLevel(direction.Length);
        context.DrawGeometry(Face,ambientEdges[faceLight],surface);

        int angle=(int)Math.Round(Math.Atan2(direction.Y,direction.X)*ReflectionAngles/(2*Math.PI));
        angle=(angle+ReflectionAngles)%ReflectionAngles;
        if(faceLight>0) context.DrawGeometry(reflections[faceLight,angle],null,surface);

        var a=Project(-halfWidth,-halfHeight,0);
        var b=Project(halfWidth,-halfHeight,0);
        var c=Project(halfWidth,halfHeight,0);
        var d=Project(-halfWidth,halfHeight,0);
        DrawEdge(Lerp(a,b,.12),Lerp(b,a,.12));
        DrawEdge(Lerp(b,c,.16),Lerp(c,b,.16));
        DrawEdge(Lerp(c,d,.12),Lerp(d,c,.12));
        DrawEdge(Lerp(d,a,.16),Lerp(a,d,.16));

        void DrawEdge(Point start,Point end) {
            var middle=Lerp(start,end,.5);
            var edgeLevel=ReflectionLevel(new Vector(lightCenter.X-middle.X,lightCenter.Y-middle.Y).Length);
            if(edgeLevel>0) context.DrawLine(highlights[edgeLevel],start,end);
        }
        DrawCorner(d,a,b,.16,.12);
        DrawCorner(a,b,c,.12,.16);
        DrawCorner(b,c,d,.16,.12);
        DrawCorner(c,d,a,.12,.16);

        void DrawCorner(Point previous,Point corner,Point next,double insetIn,double insetOut) {
            var start=Lerp(corner,previous,insetIn);
            var end=Lerp(corner,next,insetOut);
            var bevelCenter=Lerp(Lerp(start,end,.5),corner,.5);
            double distanceToLamp=new Vector(lightCenter.X-bevelCenter.X,lightCenter.Y-bevelCenter.Y).Length;
            int cornerLevel=ReflectionLevel(distanceToLamp);
            if(cornerLevel==0) return;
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
    private static int ReflectionLevel(double distance)
    {
        double remaining=Math.Max(0,1-distance/LightRadius);
        return (int)Math.Round(LightSteps*remaining*remaining*(.78+.22*remaining));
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
        DrawRays(context,point);
        context.DrawEllipse(lamp,null,point,LightRadius,LightRadius);
        foreach(var (center,tile) in tiles) {
            var direction=new Vector(point.X-center.X,point.Y-center.Y);
            double distance=direction.Length;
            double near=Math.Max(0,1-distance/LightRadius);
            var intensity=near*near*(3-2*near);
            var level=(int)Math.Round(intensity*LightSteps);
            if (level>0 && ambientEdges.Length>level)
                DrawLitTile(context,tile,direction,moving ? tiltAmount*intensity : 0);
            else context.DrawRectangle(Face,Edge,tile,13,13);
        }
        DrawFrontRays(context,point,size);
    }

    private void DrawRays(DrawingContext context,Point point)
    {
        foreach(var ray in rays) {
            double sway=moving ? Math.Sin(rayPhase + ray.Angle * 3) * .077 : 0;
            using var beam=context.PushTransform(Matrix.CreateRotation(ray.Angle+sway)*Matrix.CreateTranslation(point.X,point.Y));
            context.DrawGeometry(ray.Brush,null,ray.Shape);
        }
    }

    private void DrawFrontRays(DrawingContext context,Point point,Size size)
    {
        // The glow shines across nearby faces. The plate covering the lamp stays dark.
        var covered=tiles.FirstOrDefault(tile=>tile.Bounds.Inflate(4).Contains(point)).Bounds;
        var mask=new StreamGeometry();
        using(var geometry=mask.Open()) {
            geometry.SetFillRule(FillRule.EvenOdd);
            void Rectangle(Rect r) {
                geometry.BeginFigure(r.TopLeft,true);
                geometry.LineTo(r.TopRight);
                geometry.LineTo(r.BottomRight);
                geometry.LineTo(r.BottomLeft);
                geometry.EndFigure(true);
            }
            Rectangle(new Rect(size));
            if(covered.Width>0) Rectangle(covered.Inflate(7));
        }
        using var clip=context.PushGeometryClip(mask);
        using var haze=context.PushOpacity(.31);
        DrawRays(context,point);
    }
    private static Color Alpha(Color color,byte alpha) => Color.FromArgb(alpha,color.R,color.G,color.B);

    private static Color Blend(Color a,Color b,double amount) => Color.FromRgb(
        (byte)Math.Round(a.R+(b.R-a.R)*amount),
        (byte)Math.Round(a.G+(b.G-a.G)*amount),
        (byte)Math.Round(a.B+(b.B-a.B)*amount));
}
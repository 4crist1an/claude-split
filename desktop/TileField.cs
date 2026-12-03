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
    private static readonly Pen Edge=new(Brush.Parse("#36243A"),1);

    private Window? owner;
    private bool moving=true, queued;
    private Point pointer, light;
    private bool pointerInside, positioned;
    private TimeSpan previous, nextPaint;
    private double phase;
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
        },RoutingStrategies.Tunnel,true);
        window.PointerExited+=(_,_)=>pointerInside=false;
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
        if(now>=nextPaint) {
            var elapsed=previous==default?0.03:Math.Clamp((now-previous).TotalSeconds,0,.065);
            previous=now;
            nextPaint=now+TimeSpan.FromMilliseconds(23);
            phase+=elapsed;
            var target=pointerInside?pointer:new Point(Bounds.Width*(.48+.23*Math.Sin(phase*.53)),
                Bounds.Height*(.46+.19*Math.Cos(phase*.57)));
            if(!positioned) {light=target; positioned=true;}
            var easing=1-Math.Exp(-elapsed*12);
            light=new Point(light.X+(target.X-light.X)*easing,light.Y+(target.Y-light.Y)*easing);
            InvalidateVisual();
        }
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

    public override void Render(DrawingContext context) {
        var size=Bounds.Size;
        if(size.Width<=0||size.Height<=0) return;
        CacheTiles(size);
        var point=moving&&positioned?light:new Point(size.Width*.58,size.Height*.44);
        var dx=moving?((point.X/size.Width)-.5)*12:0;
        var dy=moving?((point.Y/size.Height)-.5)*9:0;
        context.FillRectangle(Background,new Rect(size));
        using var clip=context.PushClip(new Rect(size));
        using var tilt=context.PushTransform(Matrix.CreateRotation(-.025)*Matrix.CreateTranslation(dx,dy));
        foreach(var (center,tile) in tiles) {
            var delta=center-point;
            double distance=Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y);
            double intensity=Math.Max(0,1-distance/345);
            int level=(int)(intensity*32);
            if(level>0&&palette.Length>level) {
                context.DrawRectangle(palette[level].Halo,null,tile.Inflate(7),19,19);
                context.DrawRectangle(palette[level].Rim,null,tile.Inflate(2),15,15);
            }
            double lift=moving?intensity*6:0;
            context.DrawRectangle(Face,Edge,tile.Translate(new Vector(lift*.25,-lift)),13,13);
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ClaudeSplit;

// Isometric projection is drawn directly by Avalonia. Redraw only on input or state changes.
public sealed class RouteMap : Control
{
    private double tilt;
    private bool? route;
    public void SetRoute(bool? value) {
        if (route == value) return;
        route = value;
        InvalidateVisual();
    }
    public RouteMap() {
        PointerMoved += (_, e) => { tilt = Math.Clamp(e.GetPosition(this).X / Math.Max(1,Bounds.Width) - .5,-.5,.5); InvalidateVisual(); };
        PointerExited += (_, _) => { tilt = 0; InvalidateVisual(); };
    }
    static IBrush Ink(string hex) => Brush.Parse(hex);
    public override void Render(DrawingContext g) {
        base.Render(g);
        var grid = new Pen(Ink("#173140"),1);
        var wire = new Pen(Ink(route == true ? "#54F4DD" : route == false ? "#D6A76E" : "#52677B"),2);
        Point P(double x,double y,double z=0) => new(Bounds.Width*.5+(x-y)*1.28+z*tilt*.28, Bounds.Height*.57+(x+y)*.49-z);
        void Line(Pen pen,Point a, Point b) => g.DrawLine(pen,a,b);
        void Face(string color,params Point[] points) {
            var geometry = new StreamGeometry();
            using(var c=geometry.Open()) {
                c.BeginFigure(points[0],true);
                foreach(var p in points.Skip(1)) c.LineTo(p);
                c.EndFigure(true);
            }
            g.DrawGeometry(Ink(color),new Pen(Ink("#61949C"),.75),geometry);
        }
        void Chip(double x,double y,double h,bool hub) {
            double r=hub ? 13 : 7;
            var a=P(x-r,y-r,h); var b=P(x+r,y-r,h); var c=P(x+r,y+r,h); var d=P(x-r,y+r,h);
            Face("#17434B",d,c,P(x+r,y+r),P(x-r,y+r));
            Face("#102638",c,b,P(x+r,y-r),P(x+r,y+r));
            Face(hub && route==true ? "#80FFDE" : hub ? "#668994" : "#355461",a,b,c,d);
        }
        using var clip=g.PushClip(new Rect(Bounds.Size));
        for(int i=-60;i<=60;i+=12) {
            Line(grid,P(i,-60),P(i,60)); Line(grid,P(-60,i),P(60,i));
        }
        Line(wire,P(-35,0),P(0,0)); Line(wire,P(0,0),P(0,36));
        Line(grid,P(0,0),P(40,0));
        Chip(-35,0,8,false); Chip(0,0,23,true); Chip(0,36,8,false); Chip(40,0,8,false);
    }
}

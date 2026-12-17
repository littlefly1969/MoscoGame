namespace MoscoGame.Core;

internal sealed class SketchModule() : ProgressiveModule("sketch",30,10)
{
    public override IReadOnlyList<VisibilityRule> Visibility => [..base.Visibility,Rule("drawing","all")];
}

// Coordinates are server-validated drawing instructions, never SVG or executable code.
// Each row has a pen, width and either a line, an ellipse or a cubic Bézier.
public sealed record SketchView(int DurationMs,int ElapsedMs,int Steps,List<int[]> Lines);
public static class Sketch
{
    public static ReadOnlySpan<int> Palette => [0x202344,0xef5445,0xf5ab16,0x14a480,0x239ed1,0x7650cd,0xad653d];
    public static void Validate(int[][]? ink)
    {
        static InvalidOperationException Bad()=>new("Disegno non valido. Controlla tratti, colori, coordinate e dimensioni.");
        if(ink is not {Length:>=4 and <=64}) throw Bad();
        int left=800,top=480,right=0,bottom=0;
        foreach(var a in ink)
        {
            if(a is not {Length:6 or 7 or 10} || a[0]<0 || a[0]>=Palette.Length || a[1] is <2 or >24) throw Bad();
            for(int i=2;i<6;i+=2)
                if(a[i] is <0 or >800 || a[i+1] is <0 or >480) throw Bad();
            if(a.Length==7 && (a[6]!=0 || a[4]<1 || a[5]<1 || a[2]<a[4] || a[3]<a[5] ||
                a[2]+a[4]>800 || a[3]+a[5]>480)) throw Bad();
            if(a.Length==10 && (a[6] is <0 or >800 || a[7] is <0 or >480 ||
                a[8] is <0 or >800 || a[9] is <0 or >480)) throw Bad();
            var pts=Sample(a);
            for(int i=2;i<pts.Length;i+=2)
            {
                left=Math.Min(left,pts[i]); right=Math.Max(right,pts[i]);
                top=Math.Min(top,pts[i+1]); bottom=Math.Max(bottom,pts[i+1]);
            }
        }
        if(right-left<100 || bottom-top<80) throw Bad();
    }

    private static double Length(int[] a,int i) =>
        Math.Sqrt(Math.Pow(a[i+2]-a[i],2)+Math.Pow(a[i+3]-a[i+1],2));

    private static int[] Sample(int[] a)
    {
        double length=a.Length switch {
            7=>Math.PI*(a[4]+a[5]),10=>Length(a,2)+Length(a,4)+Length(a,6),_=>Length(a,2)};
        int n=Math.Clamp((int)(length/6),a.Length==7?16:4,120);
        var points=new int[4+2*n];
        points[0]=a[0];points[1]=a[1];
        for(int i=0;i<=n;i++)
        {
            double t=(double)i/n,u=1-t;
            for(int j=2;j<=3;j++)
            {
                double v=a.Length switch {
                    7=>a[j]+a[j+2]*(j==2?Math.Cos(2*Math.PI*t):Math.Sin(2*Math.PI*t)),
                    10=>u*u*u*a[j]+3*u*u*t*a[j+2]+3*u*t*t*a[j+4]+t*t*t*a[j+6],
                    _=>u*a[j]+t*a[j+2]};
                points[2*i+j]=(int)Math.Round(v);
            }
        }
        return points;
    }

    // One point per step, with a short pen lift between strokes. Deliver only the
    // current prefix plus a bounded playback buffer between room refreshes.
    public static SketchView Project(int[][] ink,int durationMs,int elapsedMs,bool playing)
    {
        var lines=ink.Select(Sample).ToList();
        var steps=lines.Sum(a=>a.Length/2-1+4)-4;
        int budget=(int)Math.Ceiling(steps*Math.Min(1d,(elapsedMs+(playing?1400:0))/(double)durationMs));
        List<int[]> visible=[];
        foreach(var line in lines)
        {
            if(budget<=0) break;
            int count=line.Length/2-1;
            visible.Add(budget>=count ? line : line[..(2+2*budget)]);
            budget-=count+4;
        }
        return new(durationMs,elapsedMs,steps,visible);
    }
}

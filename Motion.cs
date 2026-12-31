using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MaineCoonPet {
    // Authored pose paths; a movement is staged through intact drawings.
    // Do not distort the silhouette with optical-flow interpolation.
    static class MotionGraph {
        public static readonly List<int[]> Edges=new List<int[]>();
        static readonly List<int>[] neighbors=new List<int>[40];
        static MotionGraph(){
            for(int i=0;i<neighbors.Length;i++)neighbors[i]=new List<int>();
            Chain(0,24,25,26,27,11); // sit -> lean -> side -> roll -> belly
            Chain(0,28,29,30,31,4);  // sit -> lower chest -> tuck tail -> sleep
            Chain(0,32,33,34,35,12,13,14,15,12); // stand-up and trot
            Chain(34,36,37,6); Chain(37,38,39,10); // stretch and ledge rest
            Chain(29,38); Chain(30,38);
            Chain(0,8,5); Chain(0,7);
            Chain(0,20,21,22,23,8);
            Chain(12,16,17,18,19,16); Chain(34,16);
            Chain(1,2,3,12); Chain(1,12); Chain(9,18);
        }
        static void Chain(params int[] p){
            for(int i=1;i<p.Length;i++){
                int a=p[i-1],b=p[i];if(a==b||neighbors[a].Contains(b))continue;
                neighbors[a].Add(b);neighbors[b].Add(a);
                Edges.Add(new[]{Math.Min(a,b),Math.Max(a,b)});
            }
        }
        public static Queue<int> Route(int a,int b){
            var result=new Queue<int>();if(a==b)return result;
            var prev=new int[neighbors.Length];for(int i=0;i<prev.Length;i++)prev[i]=-1;
            var q=new Queue<int>();q.Enqueue(a);prev[a]=a;
            while(q.Count>0&&prev[b]<0){int k=q.Dequeue();foreach(int v in neighbors[k])if(prev[v]<0){prev[v]=k;q.Enqueue(v);}}
            if(prev[b]<0)throw new InvalidOperationException("Unconnected animation");
            var stack=new Stack<int>();for(int k=b;k!=a;k=prev[k])stack.Push(k);
            while(stack.Count>0)result.Enqueue(stack.Pop());return result;
        }
        public static void SelfTest(){
            foreach(int[] pair in Edges)if(Route(pair[0],pair[1]).Count!=1)throw new Exception("missing transition edge");
            for(int i=0;i<40;i++)if(i!=0&&Route(0,i).Count==0)throw new Exception("missing route");
            if(Route(0,11).Count<5||Route(0,4).Count<5||Route(0,10).Count<4)throw new Exception("motion skipped body intermediates");
            var a=new AnimationPlayer();a.Request(11,0,0.18);a.Advance(0.09);
            if(a.From!=0||a.To!=24||a.Progress(0.09)<=0||a.Progress(0.09)>=1)throw new Exception("animation did not interpolate");
            a.Request(4,0.09,0.18);if(a.From!=0||a.To!=24)throw new Exception("interruption jumped");
            a.Advance(4.0);if(!a.Ready||a.Current!=4)throw new Exception("animation did not finish");
        }
    }
    sealed class AnimationPlayer {
        public int Current {get;private set;}
        public int From {get;private set;}
        public int To {get;private set;}
        int requested=0;
        double start,length,edgeSeconds=0.18;
        Queue<int> path=new Queue<int>();
        public bool Ready {get{return From==To&&Current==requested&&path.Count==0;}}
        public double Progress(double now){return From==To?0:Math.Max(0,Math.Min(1,(now-start)/Math.Max(0.015,length)));}
        public void Request(int target,double now,double seconds){
            Advance(now);if(target==requested)return;
            requested=target;edgeSeconds=seconds;
            // Finish the currently visible edge; never jump back to its first drawing.
            path=MotionGraph.Route(From==To?Current:To,target);
            if(From==To)Next(now);
        }
        void Next(double time){
            if(path.Count==0){From=To=Current;return;}
            From=Current;To=path.Dequeue();start=time;length=edgeSeconds;
        }
        public void Advance(double now){
            int guard=0;
            while(From!=To&&now>=start+length&&guard++<50){
                double time=start+length;Current=To;From=To;Next(time);
            }
        }
    }
    // Geometry is in canonical 256-unit character coordinates. Extra transparent
    // canvas around the geometry makes room for the food bowl and large fluffy tail.
    static class StableScale {
        public const int Reference=256, Canvas=352, Ground=344;
        // Visual calibration of head/body scale from the previously rendered contact sheet:
        // larger factors correct undersized poses, not naturally lower sleeping/lying heights.
        static readonly double[] Factor={
            1.00,1.04,1.04,1.04,1.01,0.98,1.00,1.06,
            1.10,1.12,1.12,1.04,1.04,1.04,1.04,1.04,
            1.04,1.04,1.04,1.04,1.18,1.18,1.18,1.18,
            1.07,1.07,1.07,1.07,1.08,1.08,1.08,1.08,
            1.05,1.05,1.05,1.05,1.05,1.05,1.08,1.08
        };
        public static double Calibration(int i){return Factor[i];}
        // The bowl belongs next to the animal, not to the animal's centre.
        public static double RootOffset(int i){
            if(i>=20&&i<=23)return 25;
            return 0;
        }
        public static RectangleF Stage(int petSize,int surface){
            float scale=petSize/(float)Reference;
            float side=Canvas*scale;
            return new RectangleF((surface-side)/2f,surface-12-Ground*scale,side,side);
        }
        public static void SelfTest(){
            for(int i=0;i<40;i++)if(Factor[i]<0.95||Factor[i]>1.23)throw new Exception("Unexpected scale calibration");
            foreach(int size in new[]{120,184,250,320}){
                var a=Stage(size,size+96);
                if(a.Width!=a.Height||Math.Abs(a.Y+Ground*size/(float)Reference-(size+96-12))>0.01)
                    throw new Exception("Nonuniform scale or inconsistent foot baseline");
            }
            for(int i=21;i<=23;i++)if(Factor[i]!=Factor[20]||RootOffset(i)!=RootOffset(20))
                throw new Exception("Feeding size changed inside animation");
            for(int i=13;i<=19;i++)if(Factor[i]!=Factor[12])throw new Exception("Walking frames vary in scale");
        }
    }
    // A direction change never changes geometry. Briefly wait for the intent to
    // stabilize and for a painted pose boundary before mirroring.
    sealed class StableHeading {
        public int Facing {get;private set;}
        int candidate;double candidateSince;
        public StableHeading(){Facing=1;candidate=1;}
        public void Update(int requested,double now,bool boundary){
            requested=requested<0?-1:1;
            if(requested!=candidate){candidate=requested;candidateSince=now;}
            if(boundary&&candidate!=Facing&&now-candidateSince>=0.10)Facing=candidate;
        }
        public static void SelfTest(){
            var h=new StableHeading();h.Update(-1,0,true);h.Update(1,0.05,true);
            if(h.Facing!=1)throw new Exception("Heading twitched");
            h.Update(-1,0.10,true);h.Update(-1,0.23,false);
            if(h.Facing!=1)throw new Exception("Heading changed mid pose");
            h.Update(-1,0.24,true);if(h.Facing!=-1)throw new Exception("Heading did not turn");
        }
    }
    sealed class MotionImage : IDisposable {
        public readonly Bitmap Bitmap;
        public readonly Rectangle Bounds;
        public MotionImage(byte[] data){
            using(var ms=new MemoryStream(data))using(var b=new Bitmap(ms))Bitmap=new Bitmap(b);
            int n=Bitmap.Width;var pix=MotionBaker.Read(Bitmap);int l=n,t=n,r=-1,bottom=-1;
            for(int y=0;y<n;y++)for(int x=0;x<n;x++)if(pix[(y*n+x)*4+3]>35){l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x);bottom=Math.Max(bottom,y);}
            Bounds=r>=l?Rectangle.FromLTRB(l,t,r+1,bottom+1):new Rectangle(0,0,n,n);
        }
        public void Dispose(){Bitmap.Dispose();}
    }
    sealed class MotionBank : IDisposable {
        public const int Size=StableScale.Canvas;
        readonly MotionImage[] frames=new MotionImage[40];
        public MotionBank(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("motion.bin")){
                if(stream==null)throw new Exception("Animation atlas missing");
                using(var reader=new BinaryReader(stream)){
                    if(reader.ReadInt32()!=0x36434D50||reader.ReadInt32()!=40)throw new Exception("Animation atlas invalid");
                    for(int i=0;i<40;i++){
                        int key=reader.ReadInt32(),len=reader.ReadInt32();
                        if(key!=i||len<=0||len>2000000)throw new Exception("Invalid animation frame");
                        var bytes=reader.ReadBytes(len);if(bytes.Length!=len)throw new EndOfStreamException();
                        frames[i]=new MotionImage(bytes);
                    }
                }
            }
        }
        // Keep every intermediate authored pose intact. Switch at the centre of an edge,
        // with no resampling, ghost outline, squash, stretching or per-frame bounding box scale.
        public MotionImage Get(int a,int b,double p){return frames[a==b||p<0.5?a:b];}
        public void Validate(){
            StableScale.SelfTest();StableHeading.SelfTest();
            for(int i=0;i<40;i++){
                var image=Get(i,i,0);
                if(image.Bitmap.Width!=Size||image.Bitmap.Height!=Size||image.Bounds.Width<40||image.Bounds.Height<40)
                    throw new Exception("Empty or inconsistent keyframe "+i);
                if(image.Bounds.Bottom<StableScale.Ground-5||image.Bounds.Bottom>StableScale.Ground||image.Bounds.Left<3||image.Bounds.Right>Size-3)
                    throw new Exception("Character clipped or feet unaligned "+i+" "+image.Bounds);
            }
            foreach(var e in MotionGraph.Edges){
                if(!Object.ReferenceEquals(Get(e[0],e[1],0.49),Get(e[0],e[0],0))||
                   !Object.ReferenceEquals(Get(e[0],e[1],0.51),Get(e[1],e[1],0)))
                    throw new Exception("Warped pose introduced");
            }
        }
        public void WritePreview(string path){
            int[][] rows={new[]{0,24,25,26,27,11},new[]{4,31,30,29,28,0},new[]{0,32,33,34,35,12},
                new[]{34,36,37,38,39,10},new[]{0,20,21,22,23,8},new[]{12,13,14,15,16,18}};
            using(var b=new Bitmap(960,rows.Length*160,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(b)){
                    g.Clear(Color.Transparent);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    for(int r=0;r<rows.Length;r++)for(int i=0;i<rows[r].Length;i++)
                        g.DrawImage(frames[rows[r][i]].Bitmap,new Rectangle(i*160,r*160,160,160));
                }
                b.Save(path,ImageFormat.Png);
            }
        }
        public void Dispose(){foreach(var image in frames)if(image!=null)image.Dispose();}
    }
    static class MotionBaker {
        const int N=MotionBank.Size;
        public static byte[] Read(Bitmap b){
            using(var copy=new Bitmap(b.Width,b.Height,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(copy)){g.CompositingMode=CompositingMode.SourceCopy;g.DrawImageUnscaled(b,0,0);}
                var d=copy.LockBits(new Rectangle(0,0,copy.Width,copy.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                var bytes=new byte[copy.Width*copy.Height*4];
                for(int y=0;y<copy.Height;y++)Marshal.Copy(IntPtr.Add(d.Scan0,y*d.Stride),bytes,y*copy.Width*4,copy.Width*4);
                copy.UnlockBits(d);return bytes;
            }
        }
        static Bitmap Normalize(SpriteAtlas atlas,int i){
            var f=atlas.Frames[i];double max=Math.Max(atlas.CellWidth,atlas.CellHeight);
            // Retain the approved old physical character unit, then apply a reviewed,
            // isotropic calibration to each family. No runtime scaling per pose.
            double scale=StableScale.Reference/max;
            if(i>=24)scale*=1.12;
            else if(i>=20){
                double m=0;for(int j=20;j<24;j++)m=Math.Max(m,atlas.Frames[j].Bounds.Width);
                scale*=Math.Min(1.13,238/(m*scale));
            }else if(i>=12){
                double mean=0,old=0;
                for(int j=12;j<16;j++)mean+=atlas.Frames[j].Bounds.Height/4.0;
                for(int j=1;j<4;j++)old+=atlas.Frames[j].Bounds.Height/3.0;
                scale*=Math.Max(0.88,Math.Min(1.22,old/Math.Max(1,mean)));
            }else if(i==8||i==9||i==11)scale*=1.11;
            scale=Math.Min(scale,Math.Min(240.0/f.Bounds.Width,239.0/f.Bounds.Height));
            scale*=StableScale.Calibration(i);
            float w=(float)(f.Bounds.Width*scale),h=(float)(f.Bounds.Height*scale);
            float left=(N-w)/2+(float)StableScale.RootOffset(i);
            // A fixed floor and the same uniform x/y scale keep head, paws and tail proportional.
            var b=new Bitmap(N,N,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(b)){
                g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(f.Image,new RectangleF(left,StableScale.Ground-h,w,h),f.Bounds,GraphicsUnit.Pixel);
            }
            return b;
        }
        public static void Bake(SpriteAtlas atlas,string file){
            MotionGraph.SelfTest();StableScale.SelfTest();StableHeading.SelfTest();
            using(var writer=new BinaryWriter(File.Create(file))){
                writer.Write(0x36434D50);writer.Write(40);
                for(int i=0;i<40;i++){
                    using(var b=Normalize(atlas,i))using(var ms=new MemoryStream()){
                        b.Save(ms,ImageFormat.Png);var bytes=ms.ToArray();writer.Write(i);writer.Write(bytes.Length);writer.Write(bytes);
                    }
                }
            }
        }
    }
}

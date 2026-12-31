using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MaineCoonPet {
    // Each link has genuine drawn intermediate body poses, and motion-compensated
    // raster in-betweens are baked on the build machine. Reverse links share the bake.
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
        public const int Size=256, Steps=8;
        readonly Dictionary<int,byte[]> data=new Dictionary<int,byte[]>();
        readonly Dictionary<int,MotionImage> cache=new Dictionary<int,MotionImage>();
        readonly Queue<int> lru=new Queue<int>();
        public MotionBank(){
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("motion.bin")){
                if(stream==null)throw new Exception("Animation atlas missing");
                using(var reader=new BinaryReader(stream)){
                    if(reader.ReadInt32()!=0x35434D50)throw new Exception("Animation atlas invalid");
                    int count=reader.ReadInt32();
                    for(int i=0;i<count;i++){
                        int key=reader.ReadInt32(),len=reader.ReadInt32();
                        if(len<=0||len>2000000)throw new Exception("Invalid animation frame");
                        var bytes=reader.ReadBytes(len);if(bytes.Length!=len)throw new EndOfStreamException();
                        data.Add(key,bytes);
                    }
                }
            }
        }
        internal static int Key(int a,int b,int k){return (a*40+b)*16+k;}
        public MotionImage Get(int a,int b,double p){
            int k=(int)Math.Round(Math.Max(0,Math.Min(1,p))*Steps);
            if(a==b||k==0){b=a;k=0;}
            else if(k==Steps){a=b;k=0;}
            else if(a>b){int tmp=a;a=b;b=tmp;k=Steps-k;}
            int key=Key(a,b,k);
            MotionImage image;if(cache.TryGetValue(key,out image))return image;
            image=new MotionImage(data[key]);cache.Add(key,image);lru.Enqueue(key);
            if(cache.Count>64){int old=lru.Dequeue();cache[old].Dispose();cache.Remove(old);}
            return image;
        }
        public void Validate(){
            for(int i=0;i<40;i++){var image=Get(i,i,0);if(image.Bounds.Width<40||image.Bounds.Height<40)throw new Exception("Empty keyframe");}
            foreach(var e in MotionGraph.Edges)for(int k=1;k<Steps;k++){var image=Get(e[0],e[1],k/(double)Steps);if(image.Bounds.Width<40||image.Bounds.Height<40)throw new Exception("Empty inbetween");}
        }
        public void WritePreview(string path){
            int[][] rows={new[]{0,24,25,26,27,11},new[]{4,31,30,29,28,0},new[]{0,32,33,34,35,12},new[]{37,38,39,10},new[]{0,20,21,22,23,8}};
            using(var b=new Bitmap(1000,rows.Length*120,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(b)){g.Clear(Color.Transparent);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    for(int r=0;r<rows.Length;r++){int[] route=rows[r];for(int i=0;i<route.Length-1;i++){
                        g.DrawImage(Get(route[i],route[i],0).Bitmap,new Rectangle(i*200,r*120,100,100));
                        g.DrawImage(Get(route[i],route[i+1],0.5).Bitmap,new Rectangle(i*200+100,r*120,100,100));
                    }}
                }
                b.Save(path,ImageFormat.Png);
            }
        }
        public void Dispose(){foreach(var image in cache.Values)image.Dispose();cache.Clear();}
    }

    static class MotionBaker {
        const int N=MotionBank.Size, Small=80, Grid=17;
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
            double scale=N/max;
            if(i>=24){
                // Artist-drawn transition sheets use consistent group scale, not per-pose resizing.
                scale*=1.12;
            }else if(i>=20){
                double m=0;for(int j=20;j<24;j++)m=Math.Max(m,atlas.Frames[j].Bounds.Width);
                scale*=Math.Min(1.13,238/(m*scale));
            }else if(i>=12){
                double mean=0,old=0;
                for(int j=12;j<16;j++)mean+=atlas.Frames[j].Bounds.Height/4.0;
                for(int j=1;j<4;j++)old+=atlas.Frames[j].Bounds.Height/3.0;
                scale*=Math.Max(0.88,Math.Min(1.22,old/Math.Max(1,mean)));
            }else if(i==8||i==9||i==11)scale*=1.11;
            scale=Math.Min(scale,Math.Min(240.0/f.Bounds.Width,239.0/f.Bounds.Height));
            float w=(float)(f.Bounds.Width*scale),h=(float)(f.Bounds.Height*scale);
            var b=new Bitmap(N,N,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(b)){
                g.Clear(Color.Transparent);g.CompositingMode=CompositingMode.SourceCopy;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(f.Image,new RectangleF((N-w)/2,N-8-h,w,h),f.Bounds,GraphicsUnit.Pixel);
            }
            return b;
        }
        static float[] Features(Bitmap b){
            using(var small=new Bitmap(Small,Small,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(small)){g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(b,new Rectangle(0,0,Small,Small));}
                var raw=Read(small);var f=new float[Small*Small*3];
                for(int i=0;i<Small*Small;i++){float a=raw[i*4+3]/255f;float light=(0.114f*raw[i*4]+0.587f*raw[i*4+1]+0.299f*raw[i*4+2])/255f;
                    f[i*3]=a;f[i*3+1]=a*light;f[i*3+2]=a*Math.Max(0,0.87f-light)*3;}
                return f;
            }
        }
        static float Feature(float[] a,int x,int y,int ch){return x<0||x>=Small||y<0||y>=Small?0:a[(y*Small+x)*3+ch];}
        static double Error(float[] a,float[] b,int x,int y,int dx,int dy){
            double cost=0;
            for(int py=-4;py<=4;py+=2)for(int px=-4;px<=4;px+=2){
                float aa=Feature(a,x+px,y+py,0),ba=Feature(b,x+px+dx,y+py+dy,0);
                float l=Feature(a,x+px,y+py,1),r=Feature(b,x+px+dx,y+py+dy,1);
                float inkA=Feature(a,x+px,y+py,2),inkB=Feature(b,x+px+dx,y+py+dy,2);
                cost+=1.8*Math.Abs(aa-ba)+1.8*Math.Abs(l-r)+2.4*Math.Abs(inkA-inkB);
            }
            return cost+0.004*(dx*dx+dy*dy);
        }
        static float[] Flow(float[] a,float[] b){
            var raw=new float[Grid*Grid*2];
            for(int gy=0;gy<Grid;gy++)for(int gx=0;gx<Grid;gx++){
                int x=(int)Math.Round(gx*(Small-1.0)/(Grid-1)),y=(int)Math.Round(gy*(Small-1.0)/(Grid-1));
                int bx=0,by=0;double best=Error(a,b,x,y,0,0);
                for(int dy=-12;dy<=12;dy+=3)for(int dx=-12;dx<=12;dx+=3){
                    double e=Error(a,b,x,y,dx,dy);if(e<best){best=e;bx=dx;by=dy;}
                }
                int cx=bx,cy=by;
                for(int dy=cy-2;dy<=cy+2;dy++)for(int dx=cx-2;dx<=cx+2;dx++){
                    double e=Error(a,b,x,y,dx,dy);if(e<best){best=e;bx=dx;by=dy;}
                }
                int k=(gy*Grid+gx)*2;raw[k]=bx*(N-1f)/(Small-1);raw[k+1]=by*(N-1f)/(Small-1);
            }
            // Mild smoothing keeps fur and silhouette moving as a continuous mesh.
            var smooth=(float[])raw.Clone();
            for(int y=1;y<Grid-1;y++)for(int x=1;x<Grid-1;x++)for(int c=0;c<2;c++){
                int k=(y*Grid+x)*2+c;
                smooth[k]=(raw[k]*4+raw[k-2]+raw[k+2]+raw[k-Grid*2]+raw[k+Grid*2])/8;
            }
            return smooth;
        }
        static float Field(float[] f,float x,float y,int channel){
            x=Math.Max(0,Math.Min(Grid-1.001f,x*(Grid-1)/(N-1)));y=Math.Max(0,Math.Min(Grid-1.001f,y*(Grid-1)/(N-1)));
            int ix=(int)x,iy=(int)y;float fx=x-ix,fy=y-iy;int k=(iy*Grid+ix)*2+channel;
            return (f[k]*(1-fx)+f[k+2]*fx)*(1-fy)+(f[k+Grid*2]*(1-fx)+f[k+Grid*2+2]*fx)*fy;
        }
        static void Sample(byte[] src,float x,float y,out float b,out float g,out float r,out float a){
            b=g=r=a=0;
            if(x<0||y<0||x>=N-1||y>=N-1)return;
            int ix=(int)x,iy=(int)y;float fx=x-ix,fy=y-iy;
            for(int dy=0;dy<=1;dy++)for(int dx=0;dx<=1;dx++){
                int k=((iy+dy)*N+ix+dx)*4;float w=(dx==0?1-fx:fx)*(dy==0?1-fy:fy),v=src[k+3]*w/255f;
                a+=v;b+=src[k]*v;g+=src[k+1]*v;r+=src[k+2]*v;
            }
        }
        static byte B(float v){return (byte)Math.Max(0,Math.Min(255,v+0.5f));}
        static Bitmap Interpolate(byte[] a,byte[] b,float[] ab,float[] ba,float t){
            var raw=new byte[N*N*4];
            for(int y=0;y<N;y++)for(int x=0;x<N;x++){
                float ax=x-t*Field(ab,x,y,0),ay=y-t*Field(ab,x,y,1);
                float bx=x-(1-t)*Field(ba,x,y,0),by=y-(1-t)*Field(ba,x,y,1);
                // Inverse resampling follows the spatial flow; then combines matching texels.
                ax=x-t*Field(ab,ax,ay,0);ay=y-t*Field(ab,ax,ay,1);
                bx=x-(1-t)*Field(ba,bx,by,0);by=y-(1-t)*Field(ba,bx,by,1);
                float c0,c1,c2,alpha,d0,d1,d2,beta;
                Sample(a,ax,ay,out c0,out c1,out c2,out alpha);
                Sample(b,bx,by,out d0,out d1,out d2,out beta);
                // Move one coherent drawing through the mesh. Mix only close matching interior
                // colors; never superimpose two different sets of facial lines, ears or paws.
                bool useA=t<0.5f;
                float op=useA?alpha:beta;
                int k=(y*N+x)*4;if(op<0.014f)continue;
                float q0=(useA?c0:d0)/op,q1=(useA?c1:d1)/op,q2=(useA?c2:d2)/op;
                if(alpha>0.92f&&beta>0.92f){
                    float a0=c0/alpha,a1=c1/alpha,a2=c2/alpha,b0=d0/beta,b1=d1/beta,b2=d2/beta;
                    float diff=Math.Max(Math.Abs(a0-b0),Math.Max(Math.Abs(a1-b1),Math.Abs(a2-b2)));
                    float blend=Math.Max(0,1-diff/12f)*0.35f;
                    q0=q0*(1-blend)+(a0*(1-t)+b0*t)*blend;
                    q1=q1*(1-blend)+(a1*(1-t)+b1*t)*blend;
                    q2=q2*(1-blend)+(a2*(1-t)+b2*t)*blend;
                }
                raw[k]=B(q0);raw[k+1]=B(q1);raw[k+2]=B(q2);raw[k+3]=B(op*255);
            }
            var result=new Bitmap(N,N,PixelFormat.Format32bppArgb);
            var data=result.LockBits(new Rectangle(0,0,N,N),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            for(int y=0;y<N;y++)Marshal.Copy(raw,y*N*4,IntPtr.Add(data.Scan0,y*data.Stride),N*4);
            result.UnlockBits(data);return result;
        }
        static void Write(BinaryWriter writer,int key,Bitmap b){
            using(var ms=new MemoryStream()){b.Save(ms,ImageFormat.Png);var bytes=ms.ToArray();writer.Write(key);writer.Write(bytes.Length);writer.Write(bytes);}
        }
        public static void Bake(SpriteAtlas atlas,string file){
            MotionGraph.SelfTest();
            var normalized=new Bitmap[40];
            try{
                using(var writer=new BinaryWriter(File.Create(file))){
                    writer.Write(0x35434D50);writer.Write(40+MotionGraph.Edges.Count*(MotionBank.Steps-1));
                    for(int i=0;i<40;i++){normalized[i]=Normalize(atlas,i);Write(writer,MotionBank.Key(i,i,0),normalized[i]);}
                    foreach(var e in MotionGraph.Edges){
                        var a=normalized[e[0]];var b=normalized[e[1]];var af=Features(a);var bf=Features(b);
                        var ab=Flow(af,bf);var ba=Flow(bf,af);var ar=Read(a);var br=Read(b);
                        for(int k=1;k<MotionBank.Steps;k++){
                            using(var frame=Interpolate(ar,br,ab,ba,k/(float)MotionBank.Steps))Write(writer,MotionBank.Key(e[0],e[1],k),frame);
                        }
                    }
                }
            }finally{foreach(var b in normalized)if(b!=null)b.Dispose();}
        }
    }
}

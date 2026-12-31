using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MaineCoonPet {
    static class Program {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [STAThread] static void Main(string[] args) {
            if (args.Length == 2 && args[0] == "--self-test") {
                try { ChaseMotion.SelfTest(); CompanionTiming.SelfTest(); using(var atlas=new SpriteAtlas()) atlas.WritePreview(args[1]); }
                catch { Environment.Exit(2); }
                return;
            }
            bool fresh;
            using (var instance = new Mutex(true, @"Local\MaineCoonPet-v1", out fresh)) {
                if (!fresh) return;
                try { SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { Application.Run(new PetWindow()); }
                catch (Exception e) { MessageBox.Show(e.Message, "桌面小緬因貓", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }
    }

    enum Pose { Sit, Walk, Sleep, Happy, Stretch, Held, Petting, Chase, Perch, Belly, Feed }

    sealed class Sprite : IDisposable {
        public Bitmap Image;
        public Rectangle Bounds;
        public Sprite(Bitmap image, Rectangle bounds) { Image = image; Bounds = bounds; }
        public void Dispose() { Image.Dispose(); }
    }
    sealed class SpriteAtlas : IDisposable {
        public readonly Sprite[] Frames = new Sprite[24];
        public int CellWidth, CellHeight;
        public SpriteAtlas() {
            Load("kitten.png",4,2,0);
            Load("kitten-extra.png",2,2,8);
            Load("kitten-motion.png",4,2,12);
            Load("kitten-food.png",2,2,20);
        }
        void Load(string resource,int cols,int rows,int offset) {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            using (var source = new Bitmap(stream)) {
                if(offset==0){CellWidth=source.Width/cols;CellHeight=source.Height/rows;}
                for (int i=0;i<cols*rows;i++) {
                    int l=i%cols*source.Width/cols,t=i/cols*source.Height/rows;
                    int r=(i%cols+1)*source.Width/cols,b=(i/cols+1)*source.Height/rows;
                    using(var tile=new Bitmap(CellWidth,CellHeight,PixelFormat.Format32bppArgb)){
                        using(var g=Graphics.FromImage(tile)){
                            g.CompositingMode=CompositingMode.SourceCopy;
                            g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            g.DrawImage(source,new Rectangle(0,0,tile.Width,tile.Height),new Rectangle(l,t,r-l,b-t),GraphicsUnit.Pixel);
                        }
                        Frames[offset+i]=Isolate(tile,offset==20);
                    }
                }
            }
        }
        // Drop low-opacity speckles and detached marks from the transparent sprite atlas.
        // Keep the largest connected opaque silhouette and its soft one-pixel fringe.
        static Sprite Isolate(Bitmap tile,bool food) {
            int w=tile.Width,h=tile.Height,n=w*h;
            var data=tile.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            int stride=data.Stride;
            byte[] bytes=new byte[stride*h];
            Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
            tile.UnlockBits(data);
            var labels=new int[n]; var queue=new int[n];
            int label=0,best=0,bestCount=0;
            var componentSizes=new System.Collections.Generic.List<int>();componentSizes.Add(0);
            var componentY=new System.Collections.Generic.List<double>();componentY.Add(0);
            for(int i=0;i<n;i++) {
                if(labels[i]!=0 || bytes[(i/w)*stride+(i%w)*4+3]<105) continue;
                label++; int head=0,tail=1; queue[0]=i;labels[i]=label;
                while(head<tail) {
                    int k=queue[head++],x=k%w,y=k/w;
                    if(x>0) Visit(k-1,label,labels,queue,ref tail,bytes,stride,w);
                    if(x<w-1) Visit(k+1,label,labels,queue,ref tail,bytes,stride,w);
                    if(y>0) Visit(k-w,label,labels,queue,ref tail,bytes,stride,w);
                    if(y<h-1) Visit(k+w,label,labels,queue,ref tail,bytes,stride,w);
                }
                if(tail>bestCount){bestCount=tail;best=label;}
                componentSizes.Add(tail);
                long sumY=0;for(int j=0;j<tail;j++)sumY+=queue[j]/w;
                componentY.Add(sumY/(double)Math.Max(1,tail));
            }
            var accepted=new bool[label+1];
            if(best>0)accepted[best]=true;
            // A separate ceramic bowl is a legitimate second silhouette: preserve it, not tiny speckles.
            if(food&&best>0)for(int j=1;j<=label;j++){
                if(componentSizes[j]>=Math.Max(200,bestCount*0.045)&&componentY[j]>h*0.52)accepted[j]=true;
            }
            int minX=w,minY=h,maxX=-1,maxY=-1;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=y*w+x,a=y*stride+x*4+3;
                bool keep=best>0 && accepted[labels[i]];
                if(!keep && bytes[a]>=25 && best>0) {
                    for(int dy=-1;dy<=1 && !keep;dy++) for(int dx=-1;dx<=1;dx++) {
                        int xx=x+dx,yy=y+dy;
                        if(xx>=0 && xx<w && yy>=0 && yy<h && accepted[labels[yy*w+xx]]) {keep=true;break;}
                    }
                }
                if(!keep){bytes[a]=0;continue;}
                if(bytes[a]>25){minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);}
            }
            var clean=new Bitmap(w,h,PixelFormat.Format32bppArgb);
            var dst=clean.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            for(int y=0;y<h;y++) Marshal.Copy(bytes,y*stride,IntPtr.Add(dst.Scan0,y*dst.Stride),w*4);
            clean.UnlockBits(dst);
            Rectangle bounds=maxX>=minX?Rectangle.FromLTRB(Math.Max(0,minX-2),Math.Max(0,minY-2),Math.Min(w,maxX+3),Math.Min(h,maxY+3)):new Rectangle(0,0,w,h);
            return new Sprite(clean,bounds);
        }
        static void Visit(int i,int label,int[] labels,int[] queue,ref int tail,byte[] bytes,int stride,int w) {
            if(labels[i]!=0 || bytes[(i/w)*stride+(i%w)*4+3]<105) return;
            labels[i]=label;queue[tail++]=i;
        }
        public void WritePreview(string path) {
            // Verify image decoding, all twenty-four isolated silhouettes, and alpha compositing
            // without creating a window or touching the interactive desktop.
            using(var preview=new Bitmap(800,1200,PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(preview)) {
                    g.Clear(Color.Transparent);g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    for(int i=0;i<Frames.Length;i++) {
                        var f=Frames[i];
                        if(f.Bounds.Width<50||f.Bounds.Height<50||f.Image.GetPixel(0,0).A>0)
                            throw new InvalidOperationException("Invalid sprite silhouette");
                        float k=170f/Math.Max(CellWidth,CellHeight);
                        float w=f.Bounds.Width*k,h=f.Bounds.Height*k;
                        g.DrawImage(f.Image,new RectangleF((i%4)*200+(200-w)/2,(i/4)*200+185-h,w,h),f.Bounds,GraphicsUnit.Pixel);
                    }
                }
                preview.Save(path,ImageFormat.Png);
            }
        }
        public void Dispose() {foreach(var f in Frames) if(f!=null) f.Dispose();}
    }

    // Time-based chase controller, independent of WinForms and the sprite renderer.
    // No global hooks; the caller only reads the current cursor during local animation.
    enum ChasePhase { Notice, Trot, Reach, Pause, Settle }
    sealed class ChaseMotion {
        public ChasePhase Phase {get;private set;}
        public double Age {get;private set;}
        public double Distance {get;private set;}
        public double VX {get;private set;}
        public double VY {get;private set;}
        public double Speed {get{return Math.Sqrt(VX*VX+VY*VY);}}
        public int Facing {get;private set;}
        public bool Finished {get{return Phase==ChasePhase.Settle&&Age>=0.42;}}
        double tx,ty,reachX,reachY;
        int swats;
        public static double Smooth(double x){x=Math.Max(0,Math.Min(1,x));return x*x*(3-2*x);}
        public void Start(double cursorX,double cursorY,int dir){
            tx=cursorX;ty=cursorY;reachX=cursorX;reachY=cursorY;
            VX=VY=Distance=0;swats=0;Facing=dir;Enter(ChasePhase.Notice);
        }
        void Enter(ChasePhase next){Phase=next;Age=0;}
        public void Finish(){if(Phase!=ChasePhase.Settle)Enter(ChasePhase.Settle);}
        public void LimitAtBoundary(bool hitX,bool hitY){if(hitX)VX=0;if(hitY)VY=0;}
        public void Step(double dt,double cx,double cy,double rawX,double rawY,double size,out double moveX,out double moveY){
            dt=Math.Min(0.085,Math.Max(0,dt));Age+=dt;
            double blend=1-Math.Exp(-dt/0.075);
            tx+=(rawX-tx)*blend;ty+=(rawY-ty)*blend;
            double dx=tx-cx,dy=ty-cy,d=Math.Sqrt(dx*dx+dy*dy);
            double stop=size*0.54+14,gap=Math.Max(0,d-stop);
            double rawD=Math.Sqrt((rawX-cx)*(rawX-cx)+(rawY-cy)*(rawY-cy));
            double shift=Math.Sqrt((rawX-reachX)*(rawX-reachX)+(rawY-reachY)*(rawY-reachY));
            // Hysteresis keeps the face from twitching when the pointer crosses the nose.
            if(Phase!=ChasePhase.Settle&&Math.Abs(dx)>size*0.13)Facing=dx>0?1:-1;
            switch(Phase){
                case ChasePhase.Notice:
                    if(Age>0.28)Enter(ChasePhase.Trot);
                    break;
                case ChasePhase.Trot:
                    if(gap<size*0.07&&Speed<25&&rawD<stop+size*0.18){
                        reachX=rawX;reachY=rawY;swats++;Enter(ChasePhase.Reach);
                    }
                    break;
                case ChasePhase.Reach:
                    if(rawD>stop+size*0.30&&Age>0.20){Enter(ChasePhase.Trot);}
                    else if(Age>=0.76)Enter(ChasePhase.Pause);
                    break;
                case ChasePhase.Pause:
                    if(rawD>stop+size*0.24&&Age>0.12)Enter(ChasePhase.Trot);
                    else if(Age>=0.55){
                        if(swats<2&&shift>size*0.11){reachX=rawX;reachY=rawY;swats++;Enter(ChasePhase.Reach);}
                        else Enter(ChasePhase.Settle);
                    }
                    break;
            }
            double desiredX=0,desiredY=0;
            if(Phase==ChasePhase.Trot&&d>0.001){
                // Accelerate, then slow down as the paw approaches the pointer.
                double vmax=Math.Max(64,Math.Min(165,size*0.78));
                double v=Math.Min(vmax,Math.Min(gap*4.1,Math.Sqrt(2*390*gap)));
                // Vertical travel is a little lighter than horizontal travel.
                desiredX=dx/d*v;desiredY=dy/d*v*0.86;
            }
            double deltaX=desiredX-VX,deltaY=desiredY-VY,delta=Math.Sqrt(deltaX*deltaX+deltaY*deltaY);
            double limit=(Phase==ChasePhase.Trot?390:500)*dt;
            if(delta>limit&&delta>0){deltaX*=limit/delta;deltaY*=limit/delta;}
            VX+=deltaX;VY+=deltaY;
            moveX=VX*dt;moveY=VY*dt;
            // Never coast through the target's personal-space ring when running toward it.
            if(d>0.001){
                double inward=(moveX*dx+moveY*dy)/d;
                if(inward>gap){double excess=inward-gap;moveX-=dx/d*excess;moveY-=dy/d*excess;VX=moveX/Math.Max(dt,0.001);VY=moveY/Math.Max(dt,0.001);}
            }
            Distance+=Math.Sqrt(moveX*moveX+moveY*moveY);
        }
        public static void SelfTest(){
            var m=new ChaseMotion();double x=0,y=0,dx,dy;bool reached=false,noticed=false;
            m.Start(260,0,1);
            for(int i=0;i<420;i++){
                m.Step(1.0/60,x,y,260,0,184,out dx,out dy);x+=dx;y+=dy;
                if(i<10&&Math.Abs(x)>0.01)throw new Exception("Notice phase moved");
                if(m.Phase==ChasePhase.Notice)noticed=true;
                if(m.Phase==ChasePhase.Reach)reached=true;
                if(x>260-(184*0.54+14)+0.01||m.Speed>166||double.IsNaN(x))throw new Exception("Unsafe chase step");
            }
            if(!noticed||!reached||!m.Finished||m.Speed>0.01)throw new Exception("Chase did not settle");
            m.Start(220,0,1);x=0;y=0;
            for(int i=0;i<160;i++){
                double target=i<60?220:-240;
                m.Step(0.033,x,y,target,20,184,out dx,out dy);x+=dx;y+=dy;
                if(Math.Abs(dx)>6||Math.Abs(dy)>6||double.IsNaN(x))throw new Exception("Abrupt chase reversal");
            }
            if(m.Facing!=-1)throw new Exception("Turn did not follow pointer");
        }
    }

    static class CompanionTiming {
        public const double FeedSeconds=6.4;
        public const double DefaultPerchSeconds=600;
        public static double PerchEnd(double start,double duration){return start+duration;}
        public static int FeedFrame(double time){
            if(time<0.70)return 20;
            if(time>=5.0)return 23;
            if(time<3.25){
                double bite=(time-0.70)%1.08;
                return bite<0.85?21:20;
            }
            return 22;
        }
        public static bool Satisfied(double time){return time>=5.0;}
        public static void SelfTest(){
            if(FeedFrame(0)!=20||FeedFrame(1)!=21||FeedFrame(3.6)!=22||FeedFrame(5.1)!=23||FeedFrame(FeedSeconds)!=23)
                throw new Exception("Feeding animation timing");
            if(PerchEnd(20,DefaultPerchSeconds)!=620||PerchEnd(10,1800)!=1810||!double.IsPositiveInfinity(PerchEnd(10,double.PositiveInfinity)))
                throw new Exception("Window perch duration");
            if(Satisfied(4.9)||!Satisfied(5.0))throw new Exception("Feeding completion");
        }
    }

    sealed class PetWindow : Form {
        const int WS_EX_LAYERED=0x80000, WS_EX_TOOLWINDOW=0x80, WS_EX_NOACTIVATE=0x08000000;
        readonly SpriteAtlas atlas=new SpriteAtlas();
        readonly Random random=new Random();
        readonly ChaseMotion chase=new ChaseMotion();
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly uint ownPid=(uint)Process.GetCurrentProcess().Id;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly NotifyIcon tray=new NotifyIcon();
        readonly Font speechFont=new Font("Microsoft JhengHei UI", 10, FontStyle.Bold);
        readonly Font sleepFont=new Font("Segoe UI", 11, FontStyle.Bold);
        ToolStripMenuItem roamItem, visibilityItem;
        Icon petIcon;
        LayerBuffer buffer;
        Pose pose=Pose.Sit;
        double since, until=3, lastTick, lastPet=-100, lastClick=-100, lastChase=-100;
        Point lastClickPoint;
        RectangleF drawnCat;
        IntPtr perchWindow=IntPtr.Zero, lastWindow=IntPtr.Zero;
        double perchRatio=0.5,perchUntil=0,perchSeconds=CompanionTiming.DefaultPerchSeconds;
        readonly System.Collections.Generic.List<ToolStripMenuItem> perchChoices=new System.Collections.Generic.List<ToolStripMenuItem>();
        bool chaseEnabled=true;
        double x,y;
        double walkDistance, lastRender, visualFacing=1, visualW,visualH;
        Point previousCursor;
        double cursorMovedAt=-100,mouseTravel;
        int petSize=184, dir=1;
        bool roam=true, dragging=false, moved=false, hidden=false, closing=false;
        Point pressMouse, pressWindow;
        double Now {get{return clock.Elapsed.TotalSeconds;}}
        int SurfaceSize {get{return petSize+64;}}

        public PetWindow() {
            Text="奶油緬因貓";
            FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; TopMost=true; StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None; Size=new Size(SurfaceSize,SurfaceSize);
            var area=Screen.PrimaryScreen.WorkingArea;
            x=area.Right-SurfaceSize-30; y=area.Bottom-SurfaceSize+3;
            Location=new Point((int)x,(int)y);
            BuildMenu();
            petIcon=MakeIcon();
            tray.Icon=petIcon; tray.Text="奶油緬因貓"; tray.ContextMenuStrip=menu; tray.Visible=true;
            tray.DoubleClick+=(s,e)=>ToggleVisibility();
            timer.Interval=33;
            timer.Tick+=(s,e)=>Tick();
            Shown+=(s,e)=>{since=Now;until=Now+3;lastTick=Now;Render();timer.Start();};
            FormClosing+=(s,e)=>{closing=true;timer.Stop();tray.Visible=false;};
            MouseDown+=Pressed; MouseMove+=Moved; MouseUp+=Released;
            MouseEnter+=(s,e)=>{TryPetHead();};
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=WS_EX_LAYERED|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE;return p;}}

        void BuildMenu() {
            menu.Items.Add("餵食  ♡",null,(s,e)=>Feed());
            menu.Items.Add("摸摸牠  ♡",null,(s,e)=>Pet());
            menu.Items.Add("翻肚肚 ♡",null,(s,e)=>Belly());
            menu.Items.Add("追滑鼠",null,(s,e)=>StartChase(8));
            var chaseItem=new ToolStripMenuItem("靠近時追滑鼠"){Checked=true,CheckOnClick=true};
            chaseItem.CheckedChanged+=(s,e)=>{chaseEnabled=chaseItem.Checked;if(!chaseEnabled&&pose==Pose.Chase)SetPose(Pose.Sit,3);};
            menu.Items.Add(chaseItem);
            menu.Items.Add("趴在視窗邊睡覺",null,(s,e)=>{if(!TryPerch(false)){LeavePerch(true);SetPose(Pose.Sleep,12);}});
            var perchMenu=new ToolStripMenuItem("趴視窗時間");
            foreach(var choice in new[]{600.0,1800.0,double.PositiveInfinity}){
                double seconds=choice;
                var option=new ToolStripMenuItem(double.IsPositiveInfinity(seconds)?"一直趴著":seconds==600?"10 分鐘":"30 分鐘"){Checked=seconds==perchSeconds};
                option.Click+=(s,e)=>{
                    perchSeconds=seconds;
                    foreach(var item in perchChoices)item.Checked=item==option;
                    if(perchWindow!=IntPtr.Zero){perchUntil=CompanionTiming.PerchEnd(Now,perchSeconds);if(pose==Pose.Perch)until=perchUntil;}
                };
                perchChoices.Add(option);perchMenu.DropDownItems.Add(option);
            }
            menu.Items.Add(perchMenu);
            menu.Items.Add("睡覺",null,(s,e)=>{LeavePerch(true);SetPose(Pose.Sleep,3600);});
            menu.Items.Add("伸懶腰",null,(s,e)=>{LeavePerch(true);SetPose(Pose.Stretch,2.4);});
            menu.Items.Add("走走",null,(s,e)=>{LeavePerch(true);roam=true;roamItem.Checked=true;SetPose(Pose.Walk,5);});
            roamItem=new ToolStripMenuItem("自由活動",null,(s,e)=>{roam=!roam;roamItem.Checked=roam;if(perchWindow==IntPtr.Zero&&pose!=Pose.Feed)SetPose(Pose.Sit,3);});
            roamItem.Checked=true;menu.Items.Add(roamItem);
            menu.Items.Add("回到桌面底部",null,(s,e)=>{LeavePerch(false);SetPose(Pose.Sit,3);var r=Screen.FromPoint(new Point((int)x+SurfaceSize/2,(int)y+SurfaceSize/2)).WorkingArea;y=r.Bottom-SurfaceSize+3;Clamp();Render();});
            var sizes=new ToolStripMenuItem("大小");
            foreach(int number in new[]{120,184,250,320}) {
                int size=number;
                sizes.DropDownItems.Add(size==184?"標準":size==120?"迷你":size==250?"大隻":"超大隻",null,(s,e)=>ResizePet(size));
            }
            menu.Items.Add(sizes);
            menu.Items.Add(new ToolStripSeparator());
            visibilityItem=new ToolStripMenuItem("隱藏小貓",null,(s,e)=>ToggleVisibility());menu.Items.Add(visibilityItem);
            menu.Items.Add("離開桌寵",null,(s,e)=>Close());
        }
        Icon MakeIcon() {
            using(var img=new Bitmap(32,32,PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(img)) {
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    var f=atlas.Frames[0];g.DrawImage(f.Image,new Rectangle(1,1,30,30),f.Bounds,GraphicsUnit.Pixel);
                }
                IntPtr h=img.GetHicon();
                try {using(var borrowed=Icon.FromHandle(h))return (Icon)borrowed.Clone();}finally{DestroyIcon(h);}
            }
        }
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        void ResizePet(int size) {
            double foot=y+SurfaceSize;petSize=size;Size=new Size(SurfaceSize,SurfaceSize);y=foot-SurfaceSize;Rectangle r;if(perchWindow!=IntPtr.Zero&&WindowBounds(perchWindow,out r))PositionPerch(r);else {if(perchWindow!=IntPtr.Zero){LeavePerch(false);if(pose==Pose.Perch)SetPose(Pose.Sit,3);}Clamp();}Render();
        }
        void ToggleVisibility(){
            hidden=!hidden;visibilityItem.Text=hidden?"顯示小貓":"隱藏小貓";
            if(hidden){timer.Stop();Hide();}
            else {Show();lastTick=Now;Render();timer.Start();}
        }
        void SetPose(Pose next,double duration){if(next==Pose.Walk&&pose!=Pose.Walk)walkDistance=0;pose=next;since=Now;until=since+duration;Render();}
        void Pet(){
            if(hidden){ToggleVisibility();}
            if(pose==Pose.Feed)return;
            lastPet=Now;SetPose(Pose.Petting,2.8);
        }
        void Belly(){if(hidden)ToggleVisibility();if(pose==Pose.Feed)return;lastPet=Now;SetPose(Pose.Belly,5);}
        void Feed(){
            if(hidden)ToggleVisibility();
            if(pose==Pose.Feed)return;
            lastPet=Now;lastChase=Now;SetPose(Pose.Feed,CompanionTiming.FeedSeconds);
        }
        void ResumeAfterInteraction(){
            Rectangle r;
            if(perchWindow!=IntPtr.Zero&&Now<perchUntil&&WindowBounds(perchWindow,out r)){
                SetPose(Pose.Perch,perchUntil-Now);PositionPerch(r);
            }else{
                if(perchWindow!=IntPtr.Zero)LeavePerch(true);
                SetPose(Pose.Sit,3.5);
            }
        }
        void TryPetHead(){
            if(dragging||hidden||pose==Pose.Belly||pose==Pose.Perch||pose==Pose.Chase||pose==Pose.Feed||Now-lastPet<3)return;
            Point m=Cursor.Position;
            float px=m.X-(float)x,py=m.Y-(float)y;
            // The original cat faces right (or is mirrored), with ears/head in the upper forward half.
            float fx=(px-drawnCat.Left)/Math.Max(1,drawnCat.Width),fy=(py-drawnCat.Top)/Math.Max(1,drawnCat.Height);
            if(dir<0)fx=1-fx;
            if(fx>=0.37&&fx<=1&&fy>=0&&fy<0.58)Pet();
        }
        void StartChase(double seconds){
            if(hidden)ToggleVisibility();LeavePerch(true);lastChase=Now;var c=Cursor.Position;chase.Start(c.X,c.Y,dir);SetPose(Pose.Chase,seconds);
        }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect {public int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out NativeRect r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint processId);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out NativeRect r,int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
        bool WindowBounds(IntPtr h,out Rectangle rect){
            rect=Rectangle.Empty;
            if(h==IntPtr.Zero||h==Handle||h==GetDesktopWindow()||h==GetShellWindow()||!IsWindowVisible(h)||IsIconic(h))return false;
            uint pid;GetWindowThreadProcessId(h,out pid);
            if(pid==ownPid)return false;
            NativeRect r;
            if(!GetWindowRect(h,out r))return false;
            try{
                int cloaked;if(DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0)return false;
                NativeRect visual;if(DwmGetWindowAttribute(h,9,out visual,16)==0)r=visual;
            }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
            rect=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            var a=Screen.FromRectangle(rect).WorkingArea;
            // Exclude tiny windows, fullscreen/maximized surfaces and edges too close to screen top.
            float catH=Math.Max(atlas.Frames[10].Bounds.Height,Math.Max(atlas.Frames[20].Bounds.Height,atlas.Frames[8].Bounds.Height))*petSize*1.16f/Math.Max(atlas.CellWidth,atlas.CellHeight);
            return rect.Width>=petSize&&rect.Height>=100&&rect.Top>=a.Top+catH+10&&rect.Top<a.Bottom-30&&rect.Right>a.Left+petSize/2&&rect.Left<a.Right-petSize/2;
        }
        bool TryPerch(bool nearOnly){
            IntPtr h=GetForegroundWindow();Rectangle r;
            if(!WindowBounds(h,out r)){h=perchWindow!=IntPtr.Zero?perchWindow:lastWindow;if(!WindowBounds(h,out r))return false;}
            double center=x+SurfaceSize/2.0,foot=y+SurfaceSize-12;
            if(nearOnly&&(Math.Abs(foot-r.Top)>55||center<r.Left-30||center>r.Right+30))return false;
            perchWindow=h;perchUntil=CompanionTiming.PerchEnd(Now,perchSeconds);perchRatio=Math.Max(0,Math.Min(1,(center-r.Left)/Math.Max(1,r.Width)));
            SetPose(Pose.Perch,perchUntil-Now);PositionPerch(r);Render();return true;
        }
        void PositionPerch(Rectangle r){
            var a=Screen.FromRectangle(r).WorkingArea;
            double margin=petSize*(pose==Pose.Feed?0.51:0.42),center=Math.Max(r.Left+margin,Math.Min(r.Right-margin,r.Left+r.Width*perchRatio));
            center=Math.Max(a.Left+margin,Math.Min(a.Right-margin,center));
            double catH=atlas.Frames[10].Bounds.Height*petSize/(double)Math.Max(atlas.CellWidth,atlas.CellHeight);
            x=center-SurfaceSize/2.0;y=r.Top-SurfaceSize+12+(pose==Pose.Perch?catH*0.23:0);
        }
        void LeavePerch(bool down){
            if(perchWindow==IntPtr.Zero)return;
            perchWindow=IntPtr.Zero;perchUntil=0;
            if(down){var r=Screen.FromPoint(new Point((int)x+SurfaceSize/2,(int)y+SurfaceSize/2)).WorkingArea;y=r.Bottom-SurfaceSize+3;Clamp();}
        }
        void Pressed(object s,MouseEventArgs e) {
            if(e.Button==MouseButtons.Right){menu.Show(Cursor.Position);return;}
            if(e.Button!=MouseButtons.Left)return;
            dragging=true;moved=false;pressMouse=Cursor.Position;pressWindow=new Point((int)x,(int)y);Capture=true;
        }
        void Moved(object s,MouseEventArgs e){ if(dragging)UpdateDrag();else TryPetHead(); }
        void UpdateDrag(){
            if(!dragging)return;var now=Cursor.Position;
            int dx=now.X-pressMouse.X,dy=now.Y-pressMouse.Y;
            if(!moved && Math.Abs(dx)+Math.Abs(dy)<5)return;
            if(!moved){moved=true;LeavePerch(false);SetPose(Pose.Held,999);}
            x=pressWindow.X+dx;y=pressWindow.Y+dy;Clamp();Render();
        }
        void Released(object s,MouseEventArgs e) {
            if(e.Button==MouseButtons.Left) FinishDrag();
        }
        void FinishDrag(){
            if(!dragging)return;
            dragging=false;Capture=false;
            if(moved){lastClick=-100;if(!TryPerch(true))SetPose(Pose.Sit,3);}
            else {
                Point m=Cursor.Position;
                if(Now-lastClick<0.48&&Math.Abs(m.X-lastClickPoint.X)+Math.Abs(m.Y-lastClickPoint.Y)<24){lastClick=-100;Belly();}
                else {lastClick=Now;lastClickPoint=m;Pet();}
            }
        }
        void Clamp(){
            int z=SurfaceSize;
            var area=Screen.FromPoint(new Point((int)x+z/2,(int)y+z/2)).WorkingArea;
            x=Math.Max(area.Left-24,Math.Min(x,area.Right-z+24));
            y=Math.Max(area.Top-10,Math.Min(y,area.Bottom-z+14));
        }
        void Tick(){
            if(closing||hidden)return;
            double now=Now,dt=Math.Min(0.1,Math.Max(0,now-lastTick));lastTick=now;
            // A no-activate layered window can lose mouse capture on another window.
            // Poll only while the user is actively holding the cat so releasing always works.
            if(dragging){
                if((Control.MouseButtons & MouseButtons.Left)!=0) UpdateDrag();
                else FinishDrag();
            }
            Point pointer=Cursor.Position;
            double mouseDx=pointer.X-previousCursor.X,mouseDy=pointer.Y-previousCursor.Y;
            mouseTravel=mouseTravel*Math.Exp(-dt/0.24)+Math.Sqrt(mouseDx*mouseDx+mouseDy*mouseDy);
            if(mouseTravel>5)cursorMovedAt=now;
            previousCursor=pointer;
            if(!dragging && !menu.Visible){
                var foreground=GetForegroundWindow();Rectangle edge;
                if(WindowBounds(foreground,out edge))lastWindow=foreground;
                // Keep napping on the same visible window even if another app receives focus.
                // Close/minimize or physically removing the available ledge will release the anchor.
                if(perchWindow!=IntPtr.Zero){
                    if(!WindowBounds(perchWindow,out edge)||now>=perchUntil){
                        bool sleeping=pose==Pose.Perch;LeavePerch(true);if(sleeping)SetPose(Pose.Sit,3);
                    }else PositionPerch(edge);
                }
                if(chaseEnabled&&roam&&now-lastChase>15&&now-lastPet>4&&now-cursorMovedAt<0.25&&(pose==Pose.Sit||pose==Pose.Walk)){
                    var c=Cursor.Position;double dx=c.X-(x+SurfaceSize/2.0),dy=c.Y-(y+SurfaceSize-petSize*0.35);
                    double distance=Math.Sqrt(dx*dx+dy*dy);
                    if(distance>petSize*0.72&&distance<petSize*1.75)StartChase(6.5);
                }
            }
            if(!dragging && !menu.Visible && now>=until){
                if(pose==Pose.Perch){LeavePerch(true);SetPose(Pose.Sit,3);}
                else if(pose==Pose.Chase){chase.Finish();}
                else if(pose==Pose.Feed||pose==Pose.Petting||pose==Pose.Belly){ResumeAfterInteraction();}
                else if(pose!=Pose.Sit){SetPose(Pose.Sit,2.5+random.NextDouble()*4);}
                else if(roam){
                    int n=random.Next(10);
                    if(n<5){dir=random.Next(2)==0?-1:1;SetPose(Pose.Walk,2.7+random.NextDouble()*5);}
                    else if(n<7){if(!TryPerch(true))SetPose(Pose.Sleep,6+random.NextDouble()*8);}
                    else if(n<9)SetPose(Pose.Stretch,1.8);
                    else SetPose(Pose.Sit,3+random.NextDouble()*4);
                } else SetPose(Pose.Sit,4);
            }
            if(pose==Pose.Chase&&!dragging&&!menu.Visible){
                double cx=x+SurfaceSize/2.0,cy=y+SurfaceSize-petSize*0.35;
                double dx,dy;
                chase.Step(dt,cx,cy,pointer.X,pointer.Y,petSize,out dx,out dy);
                dir=chase.Facing;
                x+=dx;y+=dy;double expectedX=x,expectedY=y;Clamp();
                chase.LimitAtBoundary(Math.Abs(x-expectedX)>0.01,Math.Abs(y-expectedY)>0.01);
                if(chase.Finished)SetPose(Pose.Sit,3.5);
            }
            if(pose==Pose.Walk && !dragging && !menu.Visible) {
                int z=SurfaceSize;var area=Screen.FromPoint(new Point((int)x+z/2,(int)y+z/2)).WorkingArea;
                double step=47*dt*ChaseMotion.Smooth((now-since)/0.45)*ChaseMotion.Smooth((until-now)/0.45);
                x+=dir*step;walkDistance+=step;
                if(x<area.Left-20){x=area.Left-20;dir=1;}
                if(x>area.Right-z+20){x=area.Right-z+20;dir=-1;}
            }
            Render();
        }
        int Frame(double elapsed) {
            switch(pose){
                case Pose.Walk:return 12+((int)(walkDistance/(petSize*0.075))%4);
                case Pose.Sleep:return 4;
                case Pose.Happy:return 5;
                case Pose.Stretch:return 6;
                case Pose.Held:return 7;
                case Pose.Petting:return 8;
                case Pose.Chase:
                    switch(chase.Phase){
                        case ChasePhase.Notice:return 16;
                        case ChasePhase.Trot:return chase.Speed<10?16:12+((int)(chase.Distance/(petSize*0.067))%4);
                        case ChasePhase.Reach:
                            return chase.Age<0.12?16:chase.Age<0.30?17:chase.Age<0.48?18:chase.Age<0.64?19:16;
                        case ChasePhase.Pause:return 16;
                        default:return chase.Age<0.18?16:0;
                    }
                case Pose.Perch:return 10;
                case Pose.Belly:return 11;
                case Pose.Feed:return CompanionTiming.FeedFrame(elapsed);
                default:return 0;
            }
        }
        void Render(){
            if(hidden||closing||!IsHandleCreated)return;
            int z=SurfaceSize;double elapsed=Math.Max(0,Now-since);
            if(buffer==null||buffer.Size!=z){if(buffer!=null)buffer.Dispose();buffer=new LayerBuffer(z);}
            using(var g=Graphics.FromImage(buffer.Bitmap)){
                g.CompositingMode=CompositingMode.SourceCopy;g.Clear(Color.Transparent);
                g.CompositingMode=CompositingMode.SourceOver;g.SmoothingMode=SmoothingMode.AntiAlias;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                int frame=Frame(elapsed);Sprite f=atlas.Frames[frame];
                float scale=(float)petSize/Math.Max(atlas.CellWidth,atlas.CellHeight);
                // Normalize the new drawing sheet as a group, preserving individual pose proportions.
                if(frame>=20){
                    double max=0;for(int i=20;i<24;i++)max=Math.Max(max,atlas.Frames[i].Bounds.Width);
                    scale*=(float)Math.Min(1.16,(petSize+32)/(Math.Max(1,max)*scale));
                }else if(frame>=12){
                    double mean=(atlas.Frames[12].Bounds.Height+atlas.Frames[13].Bounds.Height+atlas.Frames[14].Bounds.Height+atlas.Frames[15].Bounds.Height)/4.0;
                    double old=(atlas.Frames[1].Bounds.Height+atlas.Frames[2].Bounds.Height+atlas.Frames[3].Bounds.Height)/3.0;
                    scale*=(float)Math.Max(0.88,Math.Min(1.22,old/Math.Max(1,mean)));
                }else if(frame==8||frame==9||frame==11)scale*=1.11f;
                double now=Now,rd=Math.Max(0,Math.Min(0.1,now-lastRender));lastRender=now;
                double turn=rd*9.0;
                if(pose==Pose.Held)visualFacing=1;
                else visualFacing+=Math.Max(-turn,Math.Min(turn,dir-visualFacing));
                double w=f.Bounds.Width*scale,h=f.Bounds.Height*scale;
                bool walking=pose==Pose.Walk||(pose==Pose.Chase&&chase.Phase==ChasePhase.Trot);
                double stride=pose==Pose.Chase?chase.Distance:walkDistance;
                double gait=stride/(petSize*0.27)*2*Math.PI;
                double activity=pose==Pose.Chase?Math.Min(1,chase.Speed/100):0.65;
                double breath=pose==Pose.Sleep||pose==Pose.Perch?0.013*Math.Sin(now*2.0):0.012*Math.Sin(now*3.0);
                double bop=0,tilt=0;
                if(walking){bop=Math.Abs(Math.Sin(gait))*2.8*activity;h*=1+0.018*Math.Sin(gait*2)*activity;w*=1-0.009*Math.Sin(gait*2)*activity;}
                else {
                    h*=1+breath;
                    if(pose==Pose.Belly){tilt=Math.Sin(now*3.2)*2.6;bop=Math.Abs(Math.Sin(now*3.2))*1.3;}
                    if(pose==Pose.Petting){tilt=Math.Sin(now*2.7)*1.4;}
                    if(pose==Pose.Feed&&elapsed>=0.70&&elapsed<5.0)h*=1+0.006*Math.Sin(elapsed*13);
                    if(pose==Pose.Chase&&chase.Phase==ChasePhase.Reach){
                        double reach=Math.Sin(Math.PI*Math.Min(1,chase.Age/0.76));
                        w*=1+reach*0.027;h*=1-reach*0.012;
                    }
                    if(pose==Pose.Held)bop=5;
                }
                // Ease silhouette dimensions across frames rather than flashing between sizes.
                double smoothing=1-Math.Exp(-rd/0.045);
                if(visualW==0||visualH==0||pose==Pose.Held){visualW=w;visualH=h;}
                else{visualW+=(w-visualW)*smoothing;visualH+=(h-visualH)*smoothing;}
                w=visualW*Math.Max(0.58,Math.Abs(visualFacing));h=visualH;
                float left=(float)((z-w)/2),top=(float)(z-12-h-bop);
                var target=new RectangleF(left,top,(float)w,(float)h);drawnCat=target;
                float cx=z/2f,cy=top+(float)h*0.56f;
                g.TranslateTransform(cx,cy);
                if(tilt!=0)g.RotateTransform((float)tilt);
                if(visualFacing<0&&pose!=Pose.Held)g.ScaleTransform(-1,1);
                var local=new RectangleF(left-cx,top-cy,(float)w,(float)h);
                g.DrawImage(f.Image,local,f.Bounds,GraphicsUnit.Pixel);
                g.ResetTransform();
                if(pose==Pose.Happy||pose==Pose.Petting||pose==Pose.Belly||(pose==Pose.Feed&&CompanionTiming.Satisfied(elapsed))){
                    for(int i=0;i<3;i++){
                        float a=(float)((elapsed+i*0.32)%1.6/1.6);
                        float hx=z*0.52f+i*17+(float)Math.Sin(a*6+i)*5,hy=Math.Max(15,top-5)-a*26;
                        Heart(g,hx,hy,6+i%2*2,Color.FromArgb((int)(220*(1-a)),239,141,166));
                    }
                    if(pose==Pose.Feed)Bubble(g,"吃飽飽 ♡",Math.Max(0,top-29),z);
                    else if(elapsed<1.8) Bubble(g,pose==Pose.Belly?"呼嚕 ♡":"喵～",Math.Max(0,top-29),z);
                }
                if(pose==Pose.Feed&&elapsed<1.1)Bubble(g,"開飯啦！",Math.Max(0,top-29),z);
                if(pose==Pose.Sleep||pose==Pose.Perch){
                    for(int i=0;i<3;i++) using(var brush=new SolidBrush(Color.FromArgb(170-i*20,171,137,165))){
                        float a=(float)((elapsed*0.7+i*0.35)%1.0);
                        g.DrawString("z",sleepFont,brush,z*0.61f+i*11,Math.Max(4,top-12-i*9-a*9));
                    }
                }
            }
            buffer.Present(Handle,(int)Math.Round(x),(int)Math.Round(y));
        }
        void Bubble(Graphics g,string text,float top,int size){
            SizeF s=g.MeasureString(text,speechFont); float w=s.Width+18,h=s.Height+8,x=(size-w)/2;
            using(var path=Rounded(new RectangleF(x,top,w,h),h/2))
            using(var fill=new SolidBrush(Color.FromArgb(238,255,248,236)))
            using(var border=new Pen(Color.FromArgb(160,217,163,159),1f))
            using(var ink=new SolidBrush(Color.FromArgb(255,138,91,86))){
                g.FillPath(fill,path);g.DrawPath(border,path);g.DrawString(text,speechFont,ink,x+9,top+3);
            }
        }
        static GraphicsPath Rounded(RectangleF r,float rad){
            var p=new GraphicsPath();float d=rad*2;
            p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        static void Heart(Graphics g,float x,float y,float r,Color col){
            using(var path=new GraphicsPath())using(var b=new SolidBrush(col)){
                path.StartFigure();path.AddBezier(x,y+r*0.4f,x-r*1.8f,y-r*0.4f,x-r*0.9f,y-1.4f*r,x,y-r*0.5f);
                path.AddBezier(x,y-r*0.5f,x+r*0.9f,y-1.4f*r,x+r*1.8f,y-r*0.4f,x,y+r*0.4f);
                path.CloseFigure();g.FillPath(b,path);
            }
        }
        protected override void Dispose(bool disposing){
            if(disposing){closing=true;timer.Stop();timer.Dispose();tray.Visible=false;tray.Dispose();menu.Dispose();if(buffer!=null)buffer.Dispose();atlas.Dispose();speechFont.Dispose();sleepFont.Dispose();if(petIcon!=null)petIcon.Dispose();}
            base.Dispose(disposing);
        }
    }

    sealed class LayerBuffer : IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct POINT {public int X,Y;public POINT(int x,int y){X=x;Y=y;}}
        [StructLayout(LayoutKind.Sequential)] struct SIZE {public int CX,CY;public SIZE(int x,int y){CX=x;CY=y;}}
        [StructLayout(LayoutKind.Sequential,Pack=1)] struct BLEND {public byte Op,Flags,Alpha,Format;}
        [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO {public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;public int XPels,YPels;public uint ClrUsed,ClrImportant,Colors;}
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr h);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BITMAPINFO info,uint usage,out IntPtr bits,IntPtr section,uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref POINT pos,ref SIZE size,IntPtr src,ref POINT srcPos,uint key,ref BLEND blend,uint flags);
        public readonly int Size;
        public Bitmap Bitmap;
        IntPtr dc,dib,oldObject;
        public LayerBuffer(int z) {
            Size=z;IntPtr screen=GetDC(IntPtr.Zero);
            try{
                dc=CreateCompatibleDC(screen);
                var info=new BITMAPINFO{Size=40,Width=z,Height=-z,Planes=1,BitCount=32};
                IntPtr bits;dib=CreateDIBSection(screen,ref info,0,out bits,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||dib==IntPtr.Zero||bits==IntPtr.Zero)throw new InvalidOperationException("無法建立透明桌寵視窗。");
                oldObject=SelectObject(dc,dib);Bitmap=new Bitmap(z,z,z*4,PixelFormat.Format32bppPArgb,bits);
            }finally{ReleaseDC(IntPtr.Zero,screen);}
        }
        public void Present(IntPtr hwnd,int x,int y){
            IntPtr screen=GetDC(IntPtr.Zero);try{
                var pos=new POINT(x,y);var src=new POINT(0,0);var size=new SIZE(Size,Size);
                var blend=new BLEND{Op=0,Flags=0,Alpha=255,Format=1};
                UpdateLayeredWindow(hwnd,screen,ref pos,ref size,dc,ref src,0,ref blend,2);
            }finally{ReleaseDC(IntPtr.Zero,screen);}
        }
        public void Dispose(){if(Bitmap!=null){Bitmap.Dispose();Bitmap=null;}if(dc!=IntPtr.Zero&&oldObject!=IntPtr.Zero)SelectObject(dc,oldObject);if(dib!=IntPtr.Zero)DeleteObject(dib);if(dc!=IntPtr.Zero)DeleteDC(dc);}
    }
}

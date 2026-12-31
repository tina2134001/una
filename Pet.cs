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
                try { using(var atlas=new SpriteAtlas()) atlas.WritePreview(args[1]); }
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

    enum Pose { Sit, Walk, Sleep, Happy, Stretch, Held, Petting, Chase, Perch, Belly }

    sealed class Sprite : IDisposable {
        public Bitmap Image;
        public Rectangle Bounds;
        public Sprite(Bitmap image, Rectangle bounds) { Image = image; Bounds = bounds; }
        public void Dispose() { Image.Dispose(); }
    }
    sealed class SpriteAtlas : IDisposable {
        public readonly Sprite[] Frames = new Sprite[12];
        public int CellWidth, CellHeight;
        public SpriteAtlas() {
            Load("kitten.png",4,2,0);
            Load("kitten-extra.png",2,2,8);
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
                        Frames[offset+i]=Isolate(tile);
                    }
                }
            }
        }
        // Drop low-opacity speckles and detached marks from the transparent sprite atlas.
        // Keep the largest connected opaque silhouette and its soft one-pixel fringe.
        static Sprite Isolate(Bitmap tile) {
            int w=tile.Width,h=tile.Height,n=w*h;
            var data=tile.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            int stride=data.Stride;
            byte[] bytes=new byte[stride*h];
            Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
            tile.UnlockBits(data);
            var labels=new int[n]; var queue=new int[n];
            int label=0,best=0,bestCount=0;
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
            }
            int minX=w,minY=h,maxX=-1,maxY=-1;
            for(int y=0;y<h;y++) for(int x=0;x<w;x++) {
                int i=y*w+x,a=y*stride+x*4+3;
                bool keep=best>0 && labels[i]==best;
                if(!keep && bytes[a]>=25 && best>0) {
                    for(int dy=-1;dy<=1 && !keep;dy++) for(int dx=-1;dx<=1;dx++) {
                        int xx=x+dx,yy=y+dy;
                        if(xx>=0 && xx<w && yy>=0 && yy<h && labels[yy*w+xx]==best) {keep=true;break;}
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
            // Verify image decoding, all twelve isolated silhouettes, and alpha compositing
            // without creating a window or touching the interactive desktop.
            using(var preview=new Bitmap(800,600,PixelFormat.Format32bppArgb)) {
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

    sealed class PetWindow : Form {
        const int WS_EX_LAYERED=0x80000, WS_EX_TOOLWINDOW=0x80, WS_EX_NOACTIVATE=0x08000000;
        readonly SpriteAtlas atlas=new SpriteAtlas();
        readonly Random random=new Random();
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
        double perchRatio=0.5,perchStarted;
        bool chaseEnabled=true;
        double x,y;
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
            timer.Interval=50;
            timer.Tick+=(s,e)=>Tick();
            Shown+=(s,e)=>{since=Now;until=Now+3;lastTick=Now;Render();timer.Start();};
            FormClosing+=(s,e)=>{closing=true;timer.Stop();tray.Visible=false;};
            MouseDown+=Pressed; MouseMove+=Moved; MouseUp+=Released;
            MouseEnter+=(s,e)=>{TryPetHead();};
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=WS_EX_LAYERED|WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE;return p;}}

        void BuildMenu() {
            menu.Items.Add("摸摸牠  ♡",null,(s,e)=>Pet());
            menu.Items.Add("翻肚肚 ♡",null,(s,e)=>Belly());
            menu.Items.Add("追滑鼠",null,(s,e)=>StartChase(8));
            var chaseItem=new ToolStripMenuItem("靠近時追滑鼠"){Checked=true,CheckOnClick=true};
            chaseItem.CheckedChanged+=(s,e)=>{chaseEnabled=chaseItem.Checked;if(!chaseEnabled&&pose==Pose.Chase)SetPose(Pose.Sit,3);};
            menu.Items.Add(chaseItem);
            menu.Items.Add("趴在視窗邊睡覺",null,(s,e)=>{if(!TryPerch(false)){SetPose(Pose.Sleep,12);}});
            menu.Items.Add("睡覺",null,(s,e)=>{LeavePerch(false);SetPose(Pose.Sleep,3600);});
            menu.Items.Add("伸懶腰",null,(s,e)=>SetPose(Pose.Stretch,2.4));
            menu.Items.Add("走走",null,(s,e)=>{LeavePerch(true);roam=true;roamItem.Checked=true;SetPose(Pose.Walk,5);});
            roamItem=new ToolStripMenuItem("自由活動",null,(s,e)=>{roam=!roam;roamItem.Checked=roam;if(pose!=Pose.Perch)SetPose(Pose.Sit,3);});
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
            double foot=y+SurfaceSize;petSize=size;Size=new Size(SurfaceSize,SurfaceSize);y=foot-SurfaceSize;Rectangle r;if(pose==Pose.Perch&&WindowBounds(perchWindow,out r))PositionPerch(r);else {if(pose==Pose.Perch){LeavePerch(false);SetPose(Pose.Sit,3);}Clamp();}Render();
        }
        void ToggleVisibility(){
            hidden=!hidden;visibilityItem.Text=hidden?"顯示小貓":"隱藏小貓";
            if(hidden){timer.Stop();Hide();}
            else {Show();lastTick=Now;Render();timer.Start();}
        }
        void SetPose(Pose next,double duration){pose=next;since=Now;until=since+duration;Render();}
        void Pet(){
            if(hidden){ToggleVisibility();}
            lastPet=Now;LeavePerch(false);SetPose(Pose.Petting,2.8);
        }
        void Belly(){if(hidden)ToggleVisibility();LeavePerch(false);lastPet=Now;SetPose(Pose.Belly,5);}
        void TryPetHead(){
            if(dragging||hidden||pose==Pose.Belly||pose==Pose.Perch||Now-lastPet<3)return;
            Point m=Cursor.Position;
            float px=m.X-(float)x,py=m.Y-(float)y;
            // The original cat faces right (or is mirrored), with ears/head in the upper forward half.
            float fx=(px-drawnCat.Left)/Math.Max(1,drawnCat.Width),fy=(py-drawnCat.Top)/Math.Max(1,drawnCat.Height);
            if(dir<0)fx=1-fx;
            if(fx>=0.37&&fx<=1&&fy>=0&&fy<0.58)Pet();
        }
        void StartChase(double seconds){
            if(hidden)ToggleVisibility();LeavePerch(false);lastChase=Now;SetPose(Pose.Chase,seconds);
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
            float catH=atlas.Frames[10].Bounds.Height*petSize/(float)Math.Max(atlas.CellWidth,atlas.CellHeight);
            return rect.Width>=petSize&&rect.Height>=100&&rect.Top>=a.Top+catH+10&&rect.Top<a.Bottom-30&&rect.Right>a.Left+petSize/2&&rect.Left<a.Right-petSize/2;
        }
        bool TryPerch(bool nearOnly){
            IntPtr h=GetForegroundWindow();Rectangle r;
            if(!WindowBounds(h,out r)){h=lastWindow;if(!WindowBounds(h,out r))return false;}
            double center=x+SurfaceSize/2.0,foot=y+SurfaceSize-12;
            if(nearOnly&&(Math.Abs(foot-r.Top)>55||center<r.Left-30||center>r.Right+30))return false;
            perchWindow=h;perchStarted=Now;perchRatio=Math.Max(0,Math.Min(1,(center-r.Left)/Math.Max(1,r.Width)));
            PositionPerch(r);SetPose(Pose.Perch,20+random.NextDouble()*20);return true;
        }
        void PositionPerch(Rectangle r){
            var a=Screen.FromRectangle(r).WorkingArea;
            double margin=petSize*0.42,center=Math.Max(r.Left+margin,Math.Min(r.Right-margin,r.Left+r.Width*perchRatio));
            center=Math.Max(a.Left+margin,Math.Min(a.Right-margin,center));
            double catH=atlas.Frames[10].Bounds.Height*petSize/(double)Math.Max(atlas.CellWidth,atlas.CellHeight);
            x=center-SurfaceSize/2.0;y=r.Top-SurfaceSize+12+catH*0.23;
        }
        void LeavePerch(bool down){
            if(perchWindow==IntPtr.Zero)return;
            perchWindow=IntPtr.Zero;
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
            if(!dragging && !menu.Visible){
                var foreground=GetForegroundWindow();Rectangle edge;
                if(WindowBounds(foreground,out edge))lastWindow=foreground;
                if(pose==Pose.Perch){
                    if(!WindowBounds(perchWindow,out edge)||(Now-perchStarted>1.1&&foreground!=perchWindow&&foreground!=IntPtr.Zero)){LeavePerch(true);SetPose(Pose.Sit,3);}
                    else PositionPerch(edge);
                }
                if(chaseEnabled&&roam&&now-lastChase>13&&now-lastPet>4&&(pose==Pose.Sit||pose==Pose.Walk)){
                    var c=Cursor.Position;double dx=c.X-(x+SurfaceSize/2.0),dy=c.Y-(y+SurfaceSize-petSize*0.35);
                    double distance=Math.Sqrt(dx*dx+dy*dy);
                    if(distance>petSize*0.55&&distance<petSize*1.65)StartChase(4.5);
                }
            }
            if(!dragging && !menu.Visible && now>=until){
                if(pose==Pose.Perch){LeavePerch(true);SetPose(Pose.Sit,3);}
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
                var c=Cursor.Position;
                double cx=x+SurfaceSize/2.0,cy=y+SurfaceSize-petSize*0.35;
                double dx=c.X-cx,dy=c.Y-cy,d=Math.Sqrt(dx*dx+dy*dy);
                if(Math.Abs(dx)>7)dir=dx<0?-1:1;
                // Stop short of the pointer, so the miniature paw will reach without stealing clicks.
                double stop=petSize*0.48+14;
                if(d>stop){double step=Math.Min(d-stop,145*dt);x+=dx/d*step;y+=dy/d*step;Clamp();}
            }
            if(pose==Pose.Walk && !dragging && !menu.Visible) {
                int z=SurfaceSize;var area=Screen.FromPoint(new Point((int)x+z/2,(int)y+z/2)).WorkingArea;
                x+=dir*47*dt;
                if(x<area.Left-20){x=area.Left-20;dir=1;}
                if(x>area.Right-z+20){x=area.Right-z+20;dir=-1;}
            }
            Render();
        }
        int Frame(double elapsed) {
            switch(pose){
                case Pose.Walk:return 1+((int)(elapsed*6.5)%3);
                case Pose.Sleep:return 4;
                case Pose.Happy:return 5;
                case Pose.Stretch:return 6;
                case Pose.Held:return 7;
                case Pose.Petting:return 8;
                case Pose.Chase:return ((int)(elapsed*4)%4==0)?1:9;
                case Pose.Perch:return 10;
                case Pose.Belly:return 11;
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
                Sprite f=atlas.Frames[Frame(elapsed)];
                float scale=(float)petSize/Math.Max(atlas.CellWidth,atlas.CellHeight);
                float w=f.Bounds.Width*scale,h=f.Bounds.Height*scale;
                if(pose==Pose.Sleep||pose==Pose.Sit||pose==Pose.Perch||pose==Pose.Petting||pose==Pose.Belly){h*=(float)(1+0.014*Math.Sin(elapsed*2.8));}
                float bop=pose==Pose.Chase?(float)(Math.Abs(Math.Sin(elapsed*13))*4):pose==Pose.Belly?(float)(Math.Sin(elapsed*3)*2):pose==Pose.Walk?(float)(Math.Abs(Math.Sin(elapsed*10))*2.5):pose==Pose.Held?5f:0f;
                float left=(z-w)/2,top=z-12-h-bop;
                var target=new RectangleF(left,top,w,h);drawnCat=target;
                if(dir<0 && pose!=Pose.Held){g.TranslateTransform(z,0);g.ScaleTransform(-1,1);}
                g.DrawImage(f.Image,target,f.Bounds,GraphicsUnit.Pixel);
                g.ResetTransform();
                if(pose==Pose.Happy||pose==Pose.Petting||pose==Pose.Belly){
                    for(int i=0;i<3;i++){
                        float a=(float)((elapsed+i*0.32)%1.6/1.6);
                        float hx=z*0.52f+i*17+(float)Math.Sin(a*6+i)*5,hy=Math.Max(15,top-5)-a*26;
                        Heart(g,hx,hy,6+i%2*2,Color.FromArgb((int)(220*(1-a)),239,141,166));
                    }
                    if(elapsed<1.8) Bubble(g,pose==Pose.Belly?"呼嚕 ♡":"喵～",Math.Max(0,top-29),z);
                }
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

using Microsoft.UI.Xaml;
using Microsoft.UI.Composition.SystemBackdrops;
using WinRT;
using System.Runtime.InteropServices.WindowsRuntime;
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using Path=System.IO.Path;
namespace MiRemote;

internal sealed class ActivityOverlay
{
    private Image? remote;
    private readonly Window window=new();
    private readonly Microsoft.UI.Xaml.Controls.Image image=new();
    private readonly IntPtr hwnd;
    private readonly DispatcherTimer hold=new();
    private readonly Stopwatch clock=new();
    private readonly DesktopAcrylicController? acrylic;
    private readonly SystemBackdropConfiguration backdrop=new(){IsInputActive=true};
    private int x0,y0,lift,animation;
    private bool visible,exiting,animating;
    private double progress,from;
    private readonly Queue<(string label,long when)> trailItems=new();
    [StructLayout(LayoutKind.Sequential)] private struct Rect {public int left,top,right,bottom;}
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action,uint param,ref Rect rect,uint update);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd,int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd,int index,int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd,uint color,byte alpha,uint flags);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    private static bool DrawRemoteIcon(Graphics g,string value,RectangleF bounds,System.Drawing.Color color)
    {
        string s=value.Trim().ToLowerInvariant();
        var state=g.Save();g.TranslateTransform(bounds.X,bounds.Y);g.ScaleTransform(bounds.Width/24,bounds.Height/24);
        using var p=new Pen(color,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        using var b=new SolidBrush(color);
        bool known=true;
        switch(s){
            case "主页": case "home": case "显示桌面":
                g.DrawLines(p,new[]{new PointF(3,11),new PointF(12,3),new PointF(21,11)});g.DrawLines(p,new[]{new PointF(6,10),new PointF(6,21),new PointF(18,21),new PointF(18,10)});g.DrawRectangle(p,10,15,4,6);break;
            case "向上": case "上": case "↑ 上": case "up": case "↑": g.DrawLine(p,12,20,12,4);g.DrawLines(p,new[]{new PointF(5,11),new PointF(12,4),new PointF(19,11)});break;
            case "向下": case "下": case "↓ 下": case "down": case "↓": g.DrawLine(p,12,4,12,20);g.DrawLines(p,new[]{new PointF(5,13),new PointF(12,20),new PointF(19,13)});break;
            case "向左": case "左": case "← 左": case "left": case "←": g.DrawLine(p,20,12,4,12);g.DrawLines(p,new[]{new PointF(11,5),new PointF(4,12),new PointF(11,19)});break;
            case "向右": case "右": case "→ 右": case "right": case "→": g.DrawLine(p,4,12,20,12);g.DrawLines(p,new[]{new PointF(13,5),new PointF(20,12),new PointF(13,19)});break;
            case "确认": case "确认 (enter)": case "enter": g.DrawLines(p,new[]{new PointF(4,12),new PointF(9,17),new PointF(20,6)});break;
            case "返回": case "退格": case "delete（退格）": case "backspace": g.DrawLines(p,new[]{new PointF(10,5),new PointF(3,12),new PointF(10,19)});g.DrawLine(p,4,12,20,12);break;
            case "菜单": case "右键菜单": case "上下文菜单": g.DrawLine(p,4,7,20,7);g.DrawLine(p,4,12,20,12);g.DrawLine(p,4,17,20,17);break;
            case "电视": case "tv": g.DrawRectangle(p,3,5,18,13);g.DrawLine(p,8,21,16,21);g.DrawLine(p,12,18,12,21);break;
            case "麦克风": case "语音输入": case "mic":
                g.DrawArc(p,8,3,8,13,180,180);g.DrawLine(p,8,9,8,12);g.DrawLine(p,16,9,16,12);g.DrawArc(p,5,6,14,13,0,180);g.DrawLine(p,12,19,12,22);g.DrawLine(p,9,22,15,22);break;
            case "电源": case "power": g.DrawArc(p,4,4,16,16,42,276);g.DrawLine(p,12,2,12,12);break;
            case "音量 +": case "调高音量": case "音量 −": case "调低音量": case "静音":
                g.DrawPolygon(p,new[]{new PointF(3,9),new PointF(7,9),new PointF(12,5),new PointF(12,19),new PointF(7,15),new PointF(3,15)});
                g.DrawLine(p,15,12,21,12);if(s.Contains('+')||s.Contains('高'))g.DrawLine(p,18,9,18,15);if(s=="静音")g.DrawLine(p,15,9,21,15);break;
            default: known=false;break;
        }
        g.Restore(state);return known;
    }
    public ActivityOverlay()
    {
        window.Content=image;
        window.AppWindow.IsShownInSwitchers=false;
        var presenter=(Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsResizable=presenter.IsMaximizable=presenter.IsMinimizable=false;
        presenter.SetBorderAndTitleBar(false,false);
        presenter.IsAlwaysOnTop=true;
        hwnd=WinRT.Interop.WindowNative.GetWindowHandle(window);
        // No activation or hit testing, even over an active text field.
        SetWindowLongW(hwnd,-20,GetWindowLongW(hwnd,-20)|0x080800A0);
        int corner=2;
        DwmSetWindowAttribute(hwnd,33,ref corner,4);
        if(DesktopAcrylicController.IsSupported()){
            acrylic=new DesktopAcrylicController();
            acrylic.AddSystemBackdropTarget(window.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>());
            acrylic.SetSystemBackdropConfiguration(backdrop);
        }
        hold.Tick+=(_,_)=>{hold.Stop();Transition(false);};
    }
    public void Close(){
        hold.Stop();
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Animate;
        remote?.Dispose();
        acrylic?.Dispose();
        window.Close();
    }
    private static bool IsModifier(string s)=>s.Trim().ToLowerInvariant() is "ctrl" or "control" or "左 ctrl" or "右 ctrl" or "lctrl" or "rctrl" or "alt" or "左 alt" or "右 alt" or "lalt" or "ralt" or "shift" or "左 shift" or "右 shift" or "lshift" or "rshift" or "win" or "左 win" or "右 win" or "lwin" or "rwin";
    private static void Round(GraphicsPath path,RectangleF rect,float radius)
    {
        if(radius<1){path.AddRectangle(rect);return;}
        float d=radius*2;
        path.AddArc(rect.Left,rect.Top,d,d,180,90);path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
        path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);path.CloseFigure();
    }
    public void Show(string key,string app,string action,int x,int y,int diameter,double dpi,int duration,int style,bool dark,Windows.UI.Color accent,int scale,int opacity,int placement,int motion,bool showRemote,bool showModifiers,int rounding,bool highContrast,bool trail,int modifierTone,int borderWidth,bool shadowEnabled)
    {
        hold.Stop();
        animation=Math.Clamp(motion,0,2);
        dpi*=Math.Clamp(scale,75,150)/100.0;
        int w=showRemote?288:236;
        bool hasAction=!string.IsNullOrWhiteSpace(action);
        int h=(hasAction?128:88)+(trail?18:0);
        int width=(int)(w*dpi),height=(int)(h*dpi);
        using var bitmap=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
        using(var graphics=Graphics.FromImage(bitmap)){
            graphics.Clear(System.Drawing.Color.Transparent);
            graphics.ScaleTransform((float)dpi,(float)dpi);
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            dark=dark||highContrast;
            var ink=dark?Color.FromArgb(249,250,255):Color.FromArgb(22,27,36);
            var subdued=dark?Color.FromArgb(212,218,230):Color.FromArgb(66,74,90);
            var tint=Color.FromArgb(accent.R,accent.G,accent.B);
            var surface=highContrast?Color.Black:dark?Color.FromArgb(24,27,34):Color.FromArgb(245,247,252);
            bool glass=acrylic!=null&&!highContrast;
            if(acrylic!=null){
                backdrop.Theme=dark?SystemBackdropTheme.Dark:SystemBackdropTheme.Light;
                acrylic.TintColor=acrylic.FallbackColor=Windows.UI.Color.FromArgb(255,surface.R,surface.G,surface.B);
                acrylic.TintOpacity=highContrast?1f:(float)(.13+.56*(Math.Clamp(opacity,35,100)-35)/65);
                acrylic.LuminosityOpacity=highContrast?1f:dark?.56f:.67f;
            }
            if(!glass)graphics.Clear(surface);
            if(!highContrast){
                using var light=new LinearGradientBrush(new Rectangle(0,0,w,h),Color.FromArgb(dark?44:60,tint),Color.FromArgb(0,tint),22f);
                graphics.FillRectangle(light,0,0,w,h);
                using var highlight=new Pen(Color.FromArgb(dark?46:168,Color.White),1);
                graphics.DrawLine(highlight,6,.5f,w-6,.5f);
            }
            if(borderWidth>0||highContrast){
                using var shape=new GraphicsPath();
                Round(shape,new RectangleF(1,1,w-2,h-2),8);
                using var accentPen=new Pen(highContrast?ink:Color.FromArgb(168,tint),highContrast?2:borderWidth);
                graphics.DrawPath(accentPen,shape);
            }
            using var accentFill=new SolidBrush(tint);

            string imagePath=MainWindow.RemoteArtwork;
            float remoteHeight=h-16,remoteWidth=remoteHeight*148/574f,remoteX=13+(43-remoteWidth)/2;
            if(showRemote&&File.Exists(imagePath)){if(remote==null){using var file=Image.FromFile(imagePath);remote=new Bitmap(file);}graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;graphics.DrawImage(remote,new RectangleF(remoteX,8,remoteWidth,remoteHeight),new RectangleF(326,113,148,574),GraphicsUnit.Pixel);}
            if(showRemote&&diameter>0&&key.Length!=0){
                float cx=remoteX+(x-326)*remoteWidth/148,cy=8+(y-113)*remoteHeight/574;
                float radius=Math.Max(3,diameter*remoteWidth/296f);
                using var halo=new Pen(Color.White,1.5f);
                using var glow=new SolidBrush(Color.FromArgb(85,tint));
                graphics.FillEllipse(glow,cx-radius-3,cy-radius-3,2*radius+6,2*radius+6);
                graphics.FillEllipse(accentFill,cx-radius,cy-radius,2*radius,2*radius);
                graphics.DrawEllipse(halo,cx-radius,cy-radius,2*radius,2*radius);
            }
            using var mainFont=new Font(style==5?"Consolas":"Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
            using var detailFont=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
            using var white=new SolidBrush(ink);
            using var gray=new SolidBrush(subdued);
            using var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
            var keyParts=key.Split('·',2,StringSplitOptions.TrimEntries);
            float start=showRemote?70:18;
            bool drawn=DrawRemoteIcon(graphics,keyParts[0],new RectangleF(start,12,21,21),ink);
            float headingX=drawn?start+27:start;
            graphics.DrawString(keyParts[0],mainFont,white,new RectangleF(headingX,10,145,26),format);
            if(keyParts.Length>1){float nameWidth=graphics.MeasureString(keyParts[0],mainFont).Width;graphics.DrawString("· "+keyParts[1],detailFont,gray,new RectangleF(Math.Min(headingX+nameWidth,w-85),13,80,22),format);}
            graphics.DrawString(app,detailFont,gray,new RectangleF(start,hasAction?94:51,w-start-16,23),format);
            long now=Environment.TickCount64;
            while(trailItems.Count>0 && now-trailItems.Peek().when>6000)trailItems.Dequeue();
            if(trail&&trailItems.Count>0){using var historyFont=new Font("Microsoft YaHei UI",10,FontStyle.Regular,GraphicsUnit.Pixel);graphics.DrawString(string.Join("  ›  ",trailItems.Select(t=>t.label)),historyFont,gray,new RectangleF(start,h-16,w-start-16,14),format);}
            if(trail){trailItems.Enqueue((key+" "+action,now));while(trailItems.Count>2)trailItems.Dequeue();}else trailItems.Clear();
            var chord=action.Split(" + ",StringSplitOptions.RemoveEmptyEntries);
            if(!showModifiers&&chord.Length>1)chord=chord.Where(t=>!IsModifier(t)).ToArray();
            float step=start;
            float available=w-start-16;
            float natural=chord.Sum(t=>Math.Max(44,graphics.MeasureString(t,mainFont).Width+18))+Math.Max(0,chord.Length-1)*8;
            float shrink=Math.Min(1,available/Math.Max(1,natural));
            foreach(string token in chord){
                float cap=Math.Max(1,Math.Max(44,graphics.MeasureString(token,mainFont).Width+18)*shrink);
                using var tile=new GraphicsPath();
                float radius=style==4?20:style is 3 or 5?Math.Min(rounding,3):Math.Clamp(rounding,0,14);
                Round(tile,new RectangleF(step,42,cap,40),Math.Min(radius,cap/2));
                var capTint=IsModifier(token)?modifierTone switch{1=>System.Drawing.Color.FromArgb(49,112,210),2=>System.Drawing.Color.FromArgb(39,139,91),3=>System.Drawing.Color.FromArgb(190,124,25),_=>tint}:tint;
                using var tokenPen=new Pen(capTint,1.5f);
                var luminance=(capTint.R*299+capTint.G*587+capTint.B*114)/1000;
                var capInk=style==5&&!highContrast?(dark?System.Drawing.Color.Black:System.Drawing.Color.White):
                    (style==0||style==3||style==4)&&!highContrast?(luminance>155?System.Drawing.Color.Black:System.Drawing.Color.White):ink;
                if(style==0||style==3||style==4){
                    using var shadow=new SolidBrush(dark?System.Drawing.Color.FromArgb(210,0,0,0):System.Drawing.Color.FromArgb(55,0,0,0));
                    if(shadowEnabled){var state=graphics.Save();graphics.TranslateTransform(0,style==3?5:3);graphics.FillPath(shadow,tile);graphics.Restore(state);}
                    if(highContrast){using var fill=new SolidBrush(System.Drawing.Color.Black);using var outline=new Pen(ink,2);graphics.FillPath(fill,tile);graphics.DrawPath(outline,tile);}else{
                        using var gradient=new LinearGradientBrush(new RectangleF(step,42,cap,40),System.Drawing.Color.FromArgb(255,Math.Min(255,capTint.R+28),Math.Min(255,capTint.G+28),Math.Min(255,capTint.B+28)),capTint,90);
                        graphics.FillPath(gradient,tile);
                        using var edge=new Pen(System.Drawing.Color.FromArgb(60,255,255,255),1);graphics.DrawPath(edge,tile);
                    }
                } else if(style==1){
                    using var fill=new SolidBrush(dark?System.Drawing.Color.FromArgb(100,255,255,255):System.Drawing.Color.FromArgb(90,255,255,255));
                    graphics.FillPath(fill,tile);graphics.DrawPath(tokenPen,tile);
                } else if(style==5){if(highContrast)graphics.DrawPath(tokenPen,tile);else graphics.FillPath(white,tile);}
                format.Alignment=StringAlignment.Center;format.LineAlignment=StringAlignment.Center;
                if(!DrawRemoteIcon(graphics,token,new RectangleF(step+(cap-22)/2,51,22,22),capInk)){
                    using var capBrush=new SolidBrush(capInk);
                    using var fitFont=new Font(mainFont.FontFamily,Math.Max(8,mainFont.Size*shrink),mainFont.Style,GraphicsUnit.Pixel);
                    graphics.DrawString(token,fitFont,capBrush,new RectangleF(step+2,41,Math.Max(1,cap-4),40),format);
                }
                step+=cap+8*shrink;
            }
        }
        Rect area=new();SystemParametersInfoW(0x0030,0,ref area,0);
        int margin=(int)(28*dpi);
        int left=placement switch{1=>area.left+margin,2=>area.right-width-margin,_=>area.left+(area.right-area.left-width)/2};
        // Leave space for the floating input method toolbar at the lower right.
        int top=placement==3?area.top+margin:area.bottom-height-margin-(placement==2?(int)(86*dpi):0);
        x0=left;y0=top;lift=(int)(14*dpi)*(placement==3?-1:1);
        var resource=new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(width,height);
        var bits=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
        try{
            using var stream=resource.PixelBuffer.AsStream();
            int length=bits.Stride*height;
            var data=System.Buffers.ArrayPool<byte>.Shared.Rent(length);
            try{
                Marshal.Copy(bits.Scan0,data,0,length);
                stream.Write(data,0,length);
            }finally{System.Buffers.ArrayPool<byte>.Shared.Return(data);}
        }finally{bitmap.UnlockBits(bits);}
        resource.Invalidate();
        if(visible&&animation!=0){
            var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(image);
            var refresh=visual.Compositor.CreateScalarKeyFrameAnimation();
            refresh.InsertKeyFrame(0,.65f);
            refresh.InsertKeyFrame(1,1);
            refresh.Duration=TimeSpan.FromMilliseconds(115);
            visual.StartAnimation("Opacity",refresh);
        }
        image.Source=resource;
        image.Stretch=Microsoft.UI.Xaml.Media.Stretch.Fill;
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(width,height));
        if(!visible){
            progress=animation==0?1:0;
            DrawFrame();
            window.AppWindow.Show(false);
            visible=true;
        }
        if(exiting||!animating)Transition(true);
        hold.Interval=TimeSpan.FromMilliseconds(Math.Max(250,duration)-(animation==0?0:155));
        hold.Start();
    }
    private void Transition(bool show){
        exiting=!show;
        from=progress;
        clock.Restart();
        if(!animating){
            animating=true;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering+=Animate;
        }
        Animate(null,null);
    }
    private void Animate(object? sender,object? args){
        double target=exiting?0:1;
        double delta=Math.Abs(target-from);
        double t=animation==0||delta<0.001?1:Math.Min(1,clock.Elapsed.TotalMilliseconds/((exiting?155:220)*delta));
        double ease=exiting?t*t*(3-2*t):1-Math.Pow(1-t,4);
        progress=from+(target-from)*ease;
        DrawFrame();
        if(t<1)return;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering-=Animate;
        animating=false;
        if(exiting){window.AppWindow.Hide();visible=false;}
    }
    private void DrawFrame(){
        int offset=animation==2?(int)Math.Round(lift*(1-progress)):0;
        SetLayeredWindowAttributes(hwnd,0,(byte)Math.Round(255*progress),2);
        SetWindowPos(hwnd,new IntPtr(-1),x0,y0+offset,0,0,0x0011);
    }
}

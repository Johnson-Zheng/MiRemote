using Microsoft.UI.Xaml;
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
    private const int ExStyle=0x00080000|0x00000080|0x08000000|0x00000020;
    private const uint Popup=0x80000000;
    private const uint UlwAlpha=2;
    private readonly IntPtr hwnd;
    private readonly DispatcherTimer hideTimer=new();
    private readonly DispatcherTimer animationTimer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    private readonly Stopwatch clock=new();
    private Bitmap? frame;
    private Point origin;
    private int animation,durationMs;
    private bool visible,skipEntrance;
    private readonly Queue<(string label,long when)> trailItems=new();
    private static readonly WindowProc Proc=WindowProcedure;
    private static bool registered;
    private delegate IntPtr WindowProc(IntPtr window,uint message,IntPtr wParam,IntPtr lParam);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] private struct WindowClass {public uint style;public WindowProc proc;public int clsExtra,windowExtra;public IntPtr instance,icon,cursor,background;public string? menu;public string name;}
    [StructLayout(LayoutKind.Sequential)] private struct Point {public int x,y;public Point(int x,int y){this.x=x;this.y=y;}}
    [StructLayout(LayoutKind.Sequential)] private struct Size {public int cx,cy;public Size(int x,int y){cx=x;cy=y;}}
    [StructLayout(LayoutKind.Sequential,Pack=1)] private struct Blend {public byte operation,flags,alpha,format;}
    [StructLayout(LayoutKind.Sequential)] private struct Rect {public int left,top,right,bottom;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern ushort RegisterClassW(ref WindowClass cls);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CreateWindowExW(int ex,string cls,string title,uint style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr DefWindowProcW(IntPtr hwnd,uint message,IntPtr wParam,IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd,int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,ref Point destination,ref Size size,IntPtr source,ref Point position,int color,ref Blend blend,uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action,uint param,ref Rect rect,uint update);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    private static IntPtr WindowProcedure(IntPtr window,uint message,IntPtr wParam,IntPtr lParam)=>message==0x84?new IntPtr(-1):DefWindowProcW(window,message,wParam,lParam);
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
        var instance=GetModuleHandleW(null);
        if(!registered){var cls=new WindowClass{proc=Proc,instance=instance,name="MiRemote2ActivityOverlay"};if(RegisterClassW(ref cls)==0)throw new System.ComponentModel.Win32Exception();registered=true;}
        hwnd=CreateWindowExW(ExStyle,"MiRemote2ActivityOverlay","",Popup,0,0,1,1,IntPtr.Zero,IntPtr.Zero,instance,IntPtr.Zero);
        if(hwnd==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
        hideTimer.Tick+=(_,_)=>{hideTimer.Stop();ShowWindow(hwnd,0);visible=false;frame?.Dispose();frame=null;};
        animationTimer.Tick+=(_,_)=>Animate();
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
        animationTimer.Stop();hideTimer.Stop();skipEntrance=visible;frame?.Dispose();
        animation=Math.Clamp(motion,0,2);durationMs=Math.Max(duration,250);
        dpi*=Math.Clamp(scale,75,150)/100.0;
        const int w=350;
        bool hasAction=!string.IsNullOrWhiteSpace(action);
        int h=hasAction?140:100;
        int width=(int)(w*dpi),height=(int)(h*dpi);
        var bitmap=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
        frame=bitmap;
        using(var graphics=Graphics.FromImage(bitmap)){
            graphics.Clear(System.Drawing.Color.Transparent);
            graphics.ScaleTransform((float)dpi,(float)dpi);
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using var shape=new GraphicsPath();
            shape.AddArc(2,2,24,24,180,90);shape.AddArc(w-26,2,24,24,270,90);shape.AddArc(w-26,h-26,24,24,0,90);shape.AddArc(2,h-26,24,24,90,90);shape.CloseFigure();
            dark=dark||highContrast;
            var ink=dark?System.Drawing.Color.FromArgb(255,245,247,250):System.Drawing.Color.FromArgb(255,28,31,38);
            var subdued=dark?System.Drawing.Color.FromArgb(255,210,215,222):System.Drawing.Color.FromArgb(255,70,75,83);
            var tint=System.Drawing.Color.FromArgb(255,accent.R,accent.G,accent.B);
            int bgAlpha=highContrast?255:Math.Clamp(opacity,35,100)*255/100;
            using var background=new SolidBrush(highContrast?System.Drawing.Color.Black:dark?System.Drawing.Color.FromArgb(bgAlpha,28,31,38):System.Drawing.Color.FromArgb(bgAlpha,247,248,250));
            graphics.FillPath(background,shape);
            if(borderWidth>0||highContrast){
                using var accentPen=new Pen(highContrast?ink:tint,highContrast?2:borderWidth);
                graphics.DrawPath(accentPen,shape);
            }
            using var accentFill=new SolidBrush(tint);

            string imagePath=MainWindow.RemoteArtwork;
            float remoteHeight=h-16,remoteWidth=remoteHeight*148/574f,remoteX=18+(43-remoteWidth)/2;
            if(showRemote&&File.Exists(imagePath)){using var remote=Image.FromFile(imagePath);graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;graphics.DrawImage(remote,new RectangleF(remoteX,8,remoteWidth,remoteHeight),new RectangleF(326,113,148,574),GraphicsUnit.Pixel);}
            if(showRemote&&diameter>0&&key.Length!=0){
                float cx=remoteX+(x-326)*remoteWidth/148,cy=8+(y-113)*remoteHeight/574;
                float radius=Math.Max(3,diameter*remoteWidth/296f);
                using var halo=new Pen(ink,1.5f);
                graphics.FillEllipse(accentFill,cx-radius,cy-radius,2*radius,2*radius);
                graphics.DrawEllipse(halo,cx-radius,cy-radius,2*radius,2*radius);
            }
            using var mainFont=new Font(style==5?"Consolas":"Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
            using var detailFont=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
            using var white=new SolidBrush(ink);
            using var gray=new SolidBrush(subdued);
            using var format=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
            var keyParts=key.Split('·',2,StringSplitOptions.TrimEntries);
            float start=showRemote?78:20;
            bool drawn=DrawRemoteIcon(graphics,keyParts[0],new RectangleF(start,13,24,24),ink);
            float headingX=drawn?start+32:start;
            graphics.DrawString(keyParts[0],mainFont,white,new RectangleF(headingX,14,155,25),format);
            if(keyParts.Length>1){float nameWidth=graphics.MeasureString(keyParts[0],mainFont).Width;graphics.DrawString("· "+keyParts[1],detailFont,gray,new RectangleF(Math.Min(headingX+nameWidth,245),17,90,20),format);}
            graphics.DrawString(app,detailFont,gray,new RectangleF(start,hasAction?101:55,w-start-16,22),format);
            long now=Environment.TickCount64;
            while(trailItems.Count>0 && now-trailItems.Peek().when>6000)trailItems.Dequeue();
            if(trail&&trailItems.Count>0){using var historyFont=new Font("Microsoft YaHei UI",10,FontStyle.Regular,GraphicsUnit.Pixel);graphics.DrawString(string.Join("  ›  ",trailItems.Select(t=>t.label)),historyFont,gray,new RectangleF(start,h-16,w-start-16,14),format);}
            if(trail){trailItems.Enqueue((key+" "+action,now));while(trailItems.Count>2)trailItems.Dequeue();}else trailItems.Clear();
            var chord=action.Split(" + ",StringSplitOptions.RemoveEmptyEntries);
            if(!showModifiers&&chord.Length>1)chord=chord.Where(t=>!IsModifier(t)).ToArray();
            float step=start;
            float available=w-start-16;
            float natural=chord.Sum(t=>Math.Max(36,graphics.MeasureString(t,mainFont).Width+18))+Math.Max(0,chord.Length-1)*8;
            float shrink=Math.Min(1,available/Math.Max(1,natural));
            foreach(string token in chord){
                float cap=Math.Max(1,Math.Max(36,graphics.MeasureString(token,mainFont).Width+18)*shrink);
                using var tile=new GraphicsPath();
                float radius=style==4?20:style is 3 or 5?Math.Min(rounding,3):Math.Clamp(rounding,0,14);
                Round(tile,new RectangleF(step,48,cap,40),Math.Min(radius,cap/2));
                var capTint=IsModifier(token)?modifierTone switch{1=>System.Drawing.Color.FromArgb(49,112,210),2=>System.Drawing.Color.FromArgb(39,139,91),3=>System.Drawing.Color.FromArgb(190,124,25),_=>tint}:tint;
                using var tokenFill=new SolidBrush(capTint);using var tokenPen=new Pen(capTint,1.5f);
                var luminance=(capTint.R*299+capTint.G*587+capTint.B*114)/1000;
                var capInk=style==5&&!highContrast?(dark?System.Drawing.Color.Black:System.Drawing.Color.White):
                    (style==0||style==3||style==4)&&!highContrast?(luminance>155?System.Drawing.Color.Black:System.Drawing.Color.White):ink;
                if(style==0||style==3||style==4){
                    using var shadow=new SolidBrush(dark?System.Drawing.Color.FromArgb(210,0,0,0):System.Drawing.Color.FromArgb(55,0,0,0));
                    if(shadowEnabled){var state=graphics.Save();graphics.TranslateTransform(0,style==3?5:3);graphics.FillPath(shadow,tile);graphics.Restore(state);}
                    if(highContrast){using var fill=new SolidBrush(System.Drawing.Color.Black);using var outline=new Pen(ink,2);graphics.FillPath(fill,tile);graphics.DrawPath(outline,tile);}else{
                        using var gradient=new LinearGradientBrush(new RectangleF(step,48,cap,40),System.Drawing.Color.FromArgb(255,Math.Min(255,capTint.R+28),Math.Min(255,capTint.G+28),Math.Min(255,capTint.B+28)),capTint,90);
                        graphics.FillPath(gradient,tile);
                        using var edge=new Pen(System.Drawing.Color.FromArgb(60,255,255,255),1);graphics.DrawPath(edge,tile);
                    }
                } else if(style==1){
                    using var fill=new SolidBrush(dark?System.Drawing.Color.FromArgb(100,255,255,255):System.Drawing.Color.FromArgb(90,255,255,255));
                    graphics.FillPath(fill,tile);graphics.DrawPath(tokenPen,tile);
                } else if(style==5){if(highContrast)graphics.DrawPath(tokenPen,tile);else graphics.FillPath(white,tile);}
                format.Alignment=StringAlignment.Center;format.LineAlignment=StringAlignment.Center;
                if(!DrawRemoteIcon(graphics,token,new RectangleF(step+(cap-23)/2,56,23,23),capInk)){
                    using var capBrush=new SolidBrush(capInk);
                    using var fitFont=new Font(mainFont.FontFamily,Math.Max(8,mainFont.Size*shrink),mainFont.Style,GraphicsUnit.Pixel);
                    graphics.DrawString(token,fitFont,capBrush,new RectangleF(step+2,47,Math.Max(1,cap-4),40),format);
                }
                step+=cap+8*shrink;
            }
        }
        Rect area=new();SystemParametersInfoW(0x0030,0,ref area,0);
        int margin=(int)(28*dpi);
        int px=placement switch{1=>area.left+margin,2=>area.right-width-margin,_=>area.left+(area.right-area.left-width)/2};
        int py=placement==3?area.top+margin:area.bottom-height-margin;
        origin=new Point(px,py);
        clock.Restart();
        DrawFrame(animation==0||skipEntrance?(byte)255:(byte)0,animation==2&&!skipEntrance?16:0);
        SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x0001|0x0002|0x0010|0x0040);
        ShowWindow(hwnd,4);
        visible=true;
        if(animation==0){hideTimer.Interval=TimeSpan.FromMilliseconds(durationMs);hideTimer.Start();}
        else {animationTimer.Interval=TimeSpan.FromMilliseconds(16);animationTimer.Start();}
    }
    private void Animate()
    {
        double ms=clock.Elapsed.TotalMilliseconds;
        if(ms>=durationMs){animationTimer.Stop();ShowWindow(hwnd,0);visible=false;frame?.Dispose();frame=null;return;}
        if(ms>=160&&ms<durationMs-180){
            DrawFrame(255,0);
            animationTimer.Interval=TimeSpan.FromMilliseconds(durationMs-ms-179);
            return;
        }
        animationTimer.Interval=TimeSpan.FromMilliseconds(16);
        double t=Math.Min(1,ms/160);double ease=skipEntrance?1:1-Math.Pow(1-t,3);
        double fadeOut=Math.Min(1,(durationMs-ms)/180);
        byte alpha=(byte)(255*ease*fadeOut);
        int offset=animation==2?(int)(16*(1-ease)+12*(1-fadeOut)):0;
        DrawFrame(alpha,offset);
    }
    private void DrawFrame(byte alpha,int offset)
    {
        if(frame==null)return;
        IntPtr screen=GetDC(IntPtr.Zero),memory=CreateCompatibleDC(screen),handle=frame.GetHbitmap(System.Drawing.Color.FromArgb(0));
        IntPtr old=SelectObject(memory,handle);
        try {
            var destination=new Point(origin.x,origin.y+offset);
            var size=new Size(frame.Width,frame.Height);var source=new Point(0,0);var blend=new Blend{alpha=alpha,format=1};
            if(!UpdateLayeredWindow(hwnd,screen,ref destination,ref size,memory,ref source,0,ref blend,UlwAlpha))throw new System.ComponentModel.Win32Exception();
        } finally {SelectObject(memory,old);DeleteObject(handle);DeleteDC(memory);ReleaseDC(IntPtr.Zero,screen);}
    }
}

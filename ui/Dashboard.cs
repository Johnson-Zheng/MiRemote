using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Path=System.IO.Path;
using Color=Windows.UI.Color;
using Windows.UI.ViewManagement;

namespace MiRemote;

public sealed partial class MainWindow
{
    private readonly UISettings systemColors=new();
    private bool Dark=>Root.ActualTheme==ElementTheme.Dark;
    private static SolidColorBrush Paint(Color color,byte opacity=255)=>new(Color.FromArgb(opacity,color.R,color.G,color.B));
    private Color Ink=>Dark?Colors.White:Color.FromArgb(255,28,32,39);
    private Color Accent=>systemColors.GetColorValue(Dark?UIColorType.AccentLight2:UIColorType.AccentDark1);
    private Color OnAccent=>Accent.R*299+Accent.G*587+Accent.B*114>156000?Colors.Black:Colors.White;
    private Color Good=>Dark?Color.FromArgb(255,88,222,179):Color.FromArgb(255,0,126,94);
    private Color Caution=>Dark?Color.FromArgb(255,255,196,96):Color.FromArgb(255,174,88,4);
    private Color Blue=>Dark?Color.FromArgb(255,101,192,250):Color.FromArgb(255,18,114,207);
    private static FontIcon Icon(string glyph,double size=16)=>new(){Glyph=glyph,FontSize=size,IsTextScaleFactorEnabled=false};
    private static void Describe(FrameworkElement item,string text){
        AutomationProperties.SetName(item,text);
        ToolTipService.SetToolTip(item,text);
    }
    private static void Symbol(Button b,string glyph,string name){
        b.Content=Icon(glyph);
        Describe(b,name);
    }
    private static Grid Columns(double space,params double[] widths){
        var g=new Grid{ColumnSpacing=space};
        foreach(double w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?GridLength.Auto:new GridLength(Math.Abs(w),w<0?GridUnitType.Pixel:GridUnitType.Star)});
        return g;
    }
    private static void Put(Grid g,int col,FrameworkElement item){
        Grid.SetColumn(item,col);g.Children.Add(item);
    }
    private Border Surface(UIElement content,int pad=16)=>new(){Style=(Style)Root.Resources["Card"],Padding=new Thickness(pad),Child=content};
    private static TextBlock Copy(string text,double size=14,bool bold=false,double opacity=1)=>new(){
        Text=text,FontSize=size,FontWeight=bold?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal,
        VerticalAlignment=VerticalAlignment.Center,Opacity=opacity,TextTrimming=TextTrimming.CharacterEllipsis,MaxLines=1};
    private static Border Badge(string glyph,Color color,int size=34){
        var icon=Icon(glyph,size*.47);icon.Foreground=Paint(color);
        return new Border{CornerRadius=new CornerRadius(size*.33),Width=size,Height=size,Background=Paint(color,22),Child=icon,VerticalAlignment=VerticalAlignment.Center};
    }
    private static string KeyGlyph(string key)=>key switch{
        "power"=>"\uE7E8","mic" or "voice"=>"\uE720","up" or "arrow_up"=>"\uE74A",
        "down" or "arrow_down"=>"\uE74B","left" or "arrow_left"=>"\uE72B","right" or "arrow_right"=>"\uE72A",
        "ok"=>"\uE73E","back"=>"\uE7A7","home"=>"\uE80F","menu" or "context_menu"=>"\uE700",
        "tv"=>"\uE7F4","volume_up" or "system_volume_up"=>"\uE767",
        "volume_down" or "system_volume_down"=>"\uE994","volume_mute" or "system_volume_mute"=>"\uE74F",
        "key_combo"=>"\uE765","return"=>"\uE751","delete_backward"=>"\uE750","show_desktop"=>"\uE7F4",
        "app_switcher"=>"\uE8C4","play_pause"=>"\uE768","disabled"=>"\uE711","escape"=>"\uE72B",
        "inherit"=>"\uE7A7",_=>"\uE8A7"
    };
    private static FrameworkElement KeyIcon(string id,int size=18){
        if(id=="system_volume_down")id="volume_down";
        if(id=="system_volume_up")id="volume_up";
        if(id!="volume_down"&&id!="volume_up")return Icon(KeyGlyph(id),size);
        return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Spacing=1,Children={Icon("\uE767",size*.88),Icon(id=="volume_up"?"\uE710":"\uE738",size*.57)}};
    }
    private int capStyle;
    private FrameworkElement Caps(string chord,int design=-1,bool compact=false){
        int style=design<0?capStyle:design;
        var row=new StackPanel{Spacing=compact?3:5,Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(string key in chord.Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
            string label=key.ToLowerInvariant() switch{
                "lctrl"=>"L Ctrl","rctrl"=>"R Ctrl","ralt"=>"R Alt","lalt"=>"L Alt","lshift"=>"L ⇧","rshift"=>"R ⇧",
                "shift"=>"⇧","up"=>"↑","down"=>"↓","left"=>"←","right"=>"→","return" or "enter"=>"↵",
                "delete_backward" or "backspace"=>"⌫","tab"=>"⇥","space"=>"␣","pageup"=>"⇞","pagedown"=>"⇟",
                "home"=>"↖","end"=>"↘","minus"=>"−","equals"=>"=","semicolon"=>";","comma"=>",","period"=>".",
                "slash"=>"/","backslash"=>"\\","left_bracket"=>"[","right_bracket"=>"]","quote"=>"'","backtick"=>"ˋ",
                _=>Label(key)};
            var t=Copy(label,compact?13:15,true);t.HorizontalAlignment=HorizontalAlignment.Center;
            t.Foreground=Paint(Ink);
            UIElement mark=t;
            if(key is "win" or "lwin" or "rwin"){
                var panes=new Canvas{Width=13,Height=13,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
                for(int i=0;i<4;i++){
                    var pane=new Rectangle{Width=6,Height=6,Fill=t.Foreground};
                    Canvas.SetLeft(pane,(i%2)*7);Canvas.SetTop(pane,(i/2)*7);panes.Children.Add(pane);
                }
                mark=panes;
            }
            if(style==5){t.FontFamily=new FontFamily("Consolas");t.Foreground=Paint(Dark?Colors.Black:Colors.White);}
            var cap=new Border{Child=mark,CornerRadius=new CornerRadius(style switch{3=>3,4=>20,5=>2,_=>compact?5:7}),MinWidth=compact?24:34,
                Padding=compact?new Thickness(5,1,5,2):new Thickness(9,4,9,5),
                Background=style switch{0=>Paint(Ink,17),3=>Paint(Accent,35),4=>Paint(Accent,40),5=>Paint(Ink),_=>Clear},
                BorderBrush=style==3?Paint(Accent,160):Paint(Ink,style==1?(byte)120:(byte)48),
                BorderThickness=style switch{0=>new Thickness(1,1,1,2.5),1=>new Thickness(1.25),3=>new Thickness(1,1,1,4),_=>new Thickness(0)}};
            row.Children.Add(cap);
        }
        var box=new Viewbox{Child=row,StretchDirection=StretchDirection.DownOnly,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        Describe(box,Label(chord));
        return box;
    }
    private FrameworkElement ActionGraphic(JsonNode? a,bool compact=false){
        var kind=a?["kind"]?.ToString();
        if(kind=="key_combo")return Caps(Combo(a),-1,compact);
        string? chord=kind switch{"return"=>"enter","delete_backward"=>"backspace","app_switcher"=>"alt+tab",
            "escape"=>"escape","show_desktop"=>"win+d","context_menu"=>"shift+f10",
            "arrow_up"=>"up","arrow_left"=>"left","arrow_right"=>"right","arrow_down"=>"down",_=>null};
        if(chord!=null)return Caps(chord,-1,compact);
        var single=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4,VerticalAlignment=VerticalAlignment.Center};
        if(kind==null)single.Children.Add(Icon("\uE738",12));
        else if(kind=="voice")return Caps(config["hotkey"]!.ToString(),-1,compact);
        else if(kind.StartsWith("open_"))single.Children.Add(Copy(actions.GetValueOrDefault(kind,kind).Replace("打开","").Trim(),compact?12:15,true));
        else single.Children.Add(KeyIcon(kind,compact?15:19));
        Describe(single,DisplayAction(a));
        return single;
    }
    private void Reveal(FrameworkElement item,bool small=false){
        if(!systemColors.AnimationsEnabled)return;
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(item,true);
        var visual=Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(item);
        var compositor=visual.Compositor;
        var ease=compositor.CreateCubicBezierEasingFunction(new(.18f,.76f),new(.22f,small?1.2f:1f));
        var move=compositor.CreateVector3KeyFrameAnimation();
        move.Duration=TimeSpan.FromMilliseconds(small?190:260);
        move.InsertKeyFrame(0,new(0,small?4:12,0));
        move.InsertKeyFrame(1,System.Numerics.Vector3.Zero,ease);
        visual.StartAnimation("Translation",move);
        var fade=compositor.CreateScalarKeyFrameAnimation();
        fade.Duration=TimeSpan.FromMilliseconds(170);
        fade.InsertKeyFrame(0,small?.72f:.38f);
        fade.InsertKeyFrame(1,1,ease);
        visual.StartAnimation("Opacity",fade);
    }
    private void ThemeChanged(UISettings s,object args)=>DispatcherQueue.TryEnqueue(Repaint);
    private void Repaint(){
        if(!ready)return;
        var titleBar=AppWindow.TitleBar;
        var chrome=Dark?Color.FromArgb(255,32,34,39):Color.FromArgb(255,242,246,250);
        titleBar.BackgroundColor=titleBar.ButtonBackgroundColor=titleBar.InactiveBackgroundColor=titleBar.ButtonInactiveBackgroundColor=chrome;
        titleBar.ForegroundColor=titleBar.ButtonForegroundColor=titleBar.InactiveForegroundColor=titleBar.ButtonInactiveForegroundColor=Ink;
        titleBar.ButtonHoverBackgroundColor=Dark?Color.FromArgb(255,57,60,66):Color.FromArgb(255,224,228,234);
        titleBar.ButtonHoverForegroundColor=Ink;
        var gradient=new LinearGradientBrush{StartPoint=new Windows.Foundation.Point(0,0),EndPoint=new Windows.Foundation.Point(.96,1)};
        Color[] colors=Dark?new[]{Color.FromArgb(255,32,40,52),Color.FromArgb(255,40,60,68),Color.FromArgb(255,27,33,41)}
            :new[]{Color.FromArgb(255,235,243,253),Color.FromArgb(255,217,235,238),Color.FromArgb(255,241,244,246)};
        for(int i=0;i<colors.Length;i++)gradient.GradientStops.Add(new GradientStop{Offset=i*.5,Color=colors[i]});
        Hero.Background=gradient;
        UpdateVoice();
        ShowKey();
        RenderHealth();
        if(ActivityPage.Visibility==Visibility.Visible)RefreshActivity();
        if(DesignPage.Visibility==Visibility.Visible)BuildDesign();
    }
    private int? percent,paired;
    private string batteryNote="等待设备上报";
    private bool? radioOk,driverOk,privacyOk;
    private bool checking,checkedOnce;
    private void ShowDiagnostics(object sender,RoutedEventArgs e)=>ExpandDiagnostics();
    private void RefreshDashboard(object sender,RoutedEventArgs e)=>_=CheckNow();
    private async System.Threading.Tasks.Task CheckNow(){
        if(checking)return;
        checking=true;Reload.IsEnabled=false;
        CheckedAt.Text="正在检查";
        var battery=ReadBatteryAsync();
        var probes=ProbeDiagnostics();
        try{
            await RefreshOutputs();
        }catch(Exception e) when(e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or System.Text.Json.JsonException){
            audioChecked=false;
        }
        try{(percent,batteryNote)=await battery;}
        catch(Exception e) when(e is TimeoutException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException){
            percent=null;batteryNote="设备未返回电量";
        }
        await probes;
        checking=false;checkedOnce=true;
        CheckedAt.Text="检查于 "+DateTime.Now.ToString("HH:mm:ss");
        Reload.IsEnabled=true;
        RenderHealth();
    }
    private void RenderHealth(){
        HealthList.Children.Clear();
        HealthStats.Children.Clear();
        int total=0,passed=0,warnings=0;
        void CheckRow(string glyph,string title,string summary,bool? ok,string target,string tip){
            if(!checkedOnce){ok=null;summary="正在检查";}
            total++;
            if(ok==true)passed++;
            if(ok==false)warnings++;
            Color color=ok is true?Good:ok is false?Caution:Ink;
            var row=Columns(12,0,1,0,0);
            Put(row,0,Badge(glyph,ok==null?Blue:color,32));
            var body=new StackPanel{Spacing=2,VerticalAlignment=VerticalAlignment.Center};
            body.Children.Add(Copy(title,14,true));
            body.Children.Add(Copy(summary,12,false,ok==false?.92:.65));
            Put(row,1,body);
            var signal=Icon(ok is true?"\uE73E":ok is false?"\uE7BA":"\uE946",16);
            signal.Foreground=Paint(color);
            Put(row,2,signal);
            var next=Icon("\uE76C",11);next.Opacity=.5;Put(row,3,next);
            var b=new Button{Content=row,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Background=ok==false?Paint(Caution,16):Clear,BorderBrush=Clear,Padding=new Thickness(10,6,10,6),CornerRadius=new CornerRadius(10),Tag=target};
            Describe(b,$"{title} · {summary} · {tip}");
            if(target=="voice")b.Click+=ToVoice;
            else if(target=="keys")b.Click+=ToButtons;
            else if(target=="check")b.Click+=(_,_)=>ExpandLog();
            else if(target=="manager")b.Click+=OpenDeviceManager;
            else b.Click+=OpenSettings;
            HealthList.Children.Add(b);
        }
        bool live=state is "talking" or "connected" or "warning";
        bool? link=radioOk==false||paired==0&&!live?false:live?true:running?false:null;
        CheckRow("\uE702","蓝牙连接",live?$"已连接  ·  蓝牙 LE":radioOk==false?"蓝牙已关闭，请打开蓝牙":paired==0?"未配对，请前往蓝牙设置":State.Text+"  ·  查看设备",link,"bluetooth","蓝牙设置");
        CheckRow("\uE83F","设备电量",percent is int p&&p<=20?$"剩余 {p}%，请更换电池":batteryNote,percent.HasValue?percent>20:null,"bluetooth","查看蓝牙设备");
        bool native=!config["endpoint"]!.ToString().StartsWith("CABLE Input",StringComparison.OrdinalIgnoreCase);
        bool? audio=!audioChecked?null:!devices.Contains(config["endpoint"]!.ToString())?false:native?true:captureCableAvailable;
        CheckRow("\uE767","音频通路",audio==true?(native?config["endpoint"]!.ToString():"CABLE Input  →  CABLE Output"):audio==null?"暂未读取到端点状态":"端点缺失，前往语音设置",audio,"voice","语音设置");
        CheckRow("\uE720","麦克风权限",privacyOk==true?"桌面应用已获授权":privacyOk==false?"访问受限，请检查系统权限":"在隐私设置中确认访问权限",privacyOk,"privacy-microphone","麦克风权限");
        string driver=diagnosticDriver!.Text.Split('·').Last().Trim();
        CheckRow("\uE950","虚拟声卡",driverOk==false?driver+"  ·  查看设备":driver,driverOk,"manager","打开设备管理器");
        bool? listening=running?!File.Exists(Path.Combine(Folder,"keys-error.txt")):null;
        CheckRow("\uE765","按键服务",listening==true?"已启动":listening==false?"启动失败，查看运行日志":"连接后可用",listening,listening==false?"check":"keys","检查按键");
        CheckRow("\uE8D7","语音联动",voiceSummary,Shortcut.IsOn&&audio==true?true:null,"voice","查看快捷键");
        void Stat(int index,string title,string glyph,string value,Color color){
            var head=new StackPanel{Orientation=Orientation.Horizontal,Spacing=7};
            var icon=Icon(glyph,15);icon.Foreground=Paint(color);
            head.Children.Add(icon);head.Children.Add(Copy(title,13,false,.75));
            var number=Copy(checkedOnce?value:"—",27,true);number.Foreground=Paint(color);
            Put(HealthStats,index,Surface(new StackPanel{Spacing=7,Children={head,number}},14));
        }
        Stat(0,"剩余电量","\uE83F",percent.HasValue?percent+"%":"—",Ink);
        Stat(1,"自检通过","\uE73E",$"{passed} / {total}",Good);
        Stat(2,"需要处理","\uE7BA",warnings.ToString(),warnings==0?Ink:Caution);
    }
}

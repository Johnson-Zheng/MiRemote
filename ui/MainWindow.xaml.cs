using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Controls.Primitives;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;

namespace MiRemote;

public sealed partial class MainWindow : Window
{
    private static readonly string Local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Folder=Path.Combine(Local,"MiRemote2");
    internal static readonly string RemoteArtwork=ResolveArtwork();
    private static string ResolveArtwork(){
        var local=Path.Combine(Folder,"Overrides","RC003.png");
        if(File.Exists(local)){
            try{
                using var image=System.Drawing.Image.FromFile(local);
                if(image.Width==800&&image.Height==800)return local;
            }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OutOfMemoryException or ArgumentException){
                // GDI+ reports a malformed image as OutOfMemoryException.
            }
        }
        return Path.Combine(AppContext.BaseDirectory,"RC003.png");
    }
    private static readonly string Old=Path.Combine(Local,"RemoteMic","RC003");
    private static readonly string Presets=Path.Combine(AppContext.BaseDirectory,"Presets");
    private static readonly string Core=Path.Combine(AppContext.BaseDirectory,"MiRemoteCore.exe");
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(650)};
    private JsonObject config=null!,bindings=null!,profiles=null!;
    private bool ready,loadingAudio,running,stopping;
    private int starting;
    private string state="";
    private string? detail;
    private string[] devices=Array.Empty<string>();
    private bool audioChecked;
    private string voiceSummary="";
    private static JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    private static void Write(string name,JsonObject obj)
    {
        string path=Path.Combine(Folder,name);
        File.WriteAllText(path+".new",obj.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
        File.Move(path+".new",path,true);
    }
    private static JsonObject Initial(string name,string template)
    {
        var path=Path.Combine(Folder,name);
        if(File.Exists(path)) return Read(path);
        var value=Read(template);
        Write(name,value);
        return value;
    }

    private void Migrate()
    {
        Directory.CreateDirectory(Folder);
        var path=Path.Combine(Folder,"settings.json");
        config=File.Exists(path)?Read(path):new JsonObject();
        if(config["endpoint"]==null)
        {
            var source=Path.Combine(Old,"config.json");
            var prev=File.Exists(source)?Read(source):new JsonObject();
            if(File.Exists(path)&&!File.Exists(Path.Combine(Folder,"settings-2.0.json"))) File.Copy(path,Path.Combine(Folder,"settings-2.0.json"),false);
            config["shortcut"]??=prev["voice_shortcut_enabled"]?.GetValue<bool>()??true;
            config["gain"]??=(int)Math.Clamp(prev["gain_db"]?.GetValue<double>()??6,0,18);
            config["endpoint"]=prev["output_endpoint_name"]?.GetValue<string>()??"CABLE Input (VB-Audio Virtual Cable)";
            config["hotkey"]=prev["voice_hotkey"]?.GetValue<string>()??"lctrl+lalt";
            config["mode"]=prev["voice_trigger_mode"]?.GetValue<string>()??"hold";
            config["remap"]=false;
            Write("settings.json",config);
        }
        string active=Path.Combine(Old,"key_bindings.json");
        string standard=Path.Combine(Presets,"base.json");
        if (!File.Exists(active)) active=standard;
        if(!File.Exists(Path.Combine(Folder,"previous.json"))) File.Copy(active,Path.Combine(Folder,"previous.json"));
        bindings=Initial("key_bindings.json",active);
        string appFile=Path.Combine(Old,"app_profiles.json");
        profiles=Initial("app_profiles.json",File.Exists(appFile)?appFile:Path.Combine(Presets,"app_profiles.json"));
        if(profiles["enabled"]==null){profiles["enabled"]=File.Exists(appFile);Write("app_profiles.json",profiles);}
    }

    public MainWindow()
    {
        InitializeComponent();
        Title="小米遥控器";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"MiRemote.ico"));
        Migrate();
        Shortcut.IsOn=config["shortcut"]!.GetValue<bool>();
        Gain.Value=config["gain"]!.GetValue<int>();
        Mode.SelectedIndex=config["mode"]!.ToString()=="hold"?0:1;
        InitKeys();
        InitDiagnostics();
        Menu.SelectedItem=Devices;
        ready=true;
        InitActivity();
        Repaint();
        Root.ActualThemeChanged+=(_,_)=>Repaint();
        systemColors.ColorValuesChanged+=ThemeChanged;
        Refresh();
        Root.Loaded+=(_,_)=>{
            _=CheckNow();
            var scale=Root.XamlRoot.RasterizationScale;
            var area=DisplayArea.GetFromWindowId(AppWindow.Id,DisplayAreaFallback.Primary).WorkArea;
            int width=Math.Min((int)(1240*scale),area.Width-48);
            int height=Math.Min((int)(842*scale),area.Height-48);
            AppWindow.MoveAndResize(new RectInt32(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height));
            var presenter=(OverlappedPresenter)AppWindow.Presenter;
            presenter.PreferredMinimumWidth=Math.Min(width,(int)(850*scale));
            presenter.PreferredMinimumHeight=Math.Min(height,(int)(610*scale));
        };
        timer.Tick+=(_,_)=>Refresh();
        timer.Start();
        AppWindow.Closing+=(_,e)=>{
            StopTest();
            if(running&&OverlayEnabled){
                e.Cancel=true;
                hidden=true;
                AppWindow.Hide();
            }
        };
        Closed+=(_,_)=>{activityTimer?.Stop();activityOverlay?.Close();timer.Stop();bringBack.Dispose();systemColors.ColorValuesChanged-=ThemeChanged;};
    }

    private readonly EventWaitHandle bringBack=new(false,EventResetMode.AutoReset,@"Local\MiRemote2_Show");
    private bool hidden;
    private void Navigate(NavigationView sender,NavigationViewSelectionChangedEventArgs e)
    {
        if(e.SelectedItem is not NavigationViewItem item || DevicePage==null)return;
        int page=int.Parse((string)item.Tag);
        PageTitle.Text=item.Content.ToString();
        var pages=new FrameworkElement[]{DevicePage,AudioPage,KeyPage,ActivityPage,DesignPage};
        Scroll.Visibility=page==2?Visibility.Collapsed:Visibility.Visible;
        Reload.Visibility=CheckedAt.Visibility=page==0?Visibility.Visible:Visibility.Collapsed;
        PreviewButton.Visibility=page==4?Visibility.Visible:Visibility.Collapsed;
        if(page!=2&&ready) StopTest();
        if(page==3&&ready)RefreshActivity();
        for(int i=0;i<pages.Length;i++)pages[i].Visibility=i==page?Visibility.Visible:Visibility.Collapsed;
        if(ready&&page==0)_=CheckNow();
        if(ready&&page==4)BuildDesign();
        Scroll.ChangeView(null,0,null,true);
        if(page==1) _=RefreshOutputs();
        if(ready){ShowKey();Reveal(pages[page]);}
    }
    private void ToVoice(object s,RoutedEventArgs e)=>Menu.SelectedItem=Voice;
    private void ToButtons(object s,RoutedEventArgs e)=>Menu.SelectedItem=Buttons;
    private async void OpenSettings(object s,RoutedEventArgs e)
    {
        string page=(string)((FrameworkElement)s).Tag;
        var trigger=(Control)s;
        trigger.IsEnabled=false;
        bool opened;
        try { opened=await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:"+page)); }
        catch(System.Runtime.InteropServices.COMException){opened=false;}
        if(opened){
            await Task.Delay(1800);
            var hosts=Process.GetProcessesByName("SystemSettings");
            opened=hosts.Length>0;
            foreach(var host in hosts)host.Dispose();
        }
        trigger.IsEnabled=true;
        if(!opened&&Root.XamlRoot!=null)
        {
            await new ContentDialog{XamlRoot=Root.XamlRoot,Title="无法打开 Windows 设置",Content="系统设置未保持打开。请按 Win + I 打开设置，或在 Win + R 中运行 ms-settings:"+page+"。",CloseButtonText="确定"}.ShowAsync();
        }
    }
    private void OpenFolder(object s,RoutedEventArgs e)=>Process.Start(new ProcessStartInfo(Folder){UseShellExecute=true});
    private void Rescan(object s,RoutedEventArgs e)=>_=RefreshOutputs();
    private async Task RefreshOutputs()
    {
        if(loadingAudio)return;
        loadingAudio=true;
        try
        {
            using var worker=Process.Start(new ProcessStartInfo(Core,"--endpoints"){UseShellExecute=false})!;
            await worker.WaitForExitAsync();
            devices=worker.ExitCode==0?JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(Folder,"endpoints.json")))!:Array.Empty<string>();
            string current=config["endpoint"]!.ToString();
            Outputs.ItemsSource=devices.Append(current).Distinct().ToArray();
            Outputs.SelectedItem=current;
            audioChecked=true;
        }
        finally {loadingAudio=false;}
        UpdateVoice();
        Diagnostics();
    }
    private async void OutputChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!ready||loadingAudio||Outputs.SelectedItem is not string name||name==config["endpoint"]!.ToString())return;
        if(!name.StartsWith("CABLE Input",StringComparison.OrdinalIgnoreCase)){
            var d=new ContentDialog{XamlRoot=Root.XamlRoot,Title="更改语音输出设备？",Content=$"语音将发送到 {name}。如果选择扬声器，声音会外放，微信输入法可能收不到语音。",PrimaryButtonText="更改",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await d.ShowAsync()!=ContentDialogResult.Primary){Outputs.SelectedItem=config["endpoint"]!.ToString();return;}
        }
        config["endpoint"]=name;
        SaveVoice();
    }
    private void UpdateVoice()
    {
        string key=Label(config["hotkey"]!.ToString());
        string name=config["endpoint"]!.ToString();
        Db.Text=$"{Gain.Value:+0;−0;0} dB";
        Hotkey.Content=Caps(config["hotkey"]!.ToString());Describe(Hotkey,"语音快捷键  "+key);
        ModeCard.IsEnabled=KeyCard.IsEnabled=Shortcut.IsOn;
        var mode=Mode.SelectedIndex==0?"按住":"切换";
        voiceSummary=(Shortcut.IsOn?$"{mode}  ·  {key}":"仅传输语音")+"  ·  "+Db.Text;
        OutputCard.Description=audioChecked&&!devices.Contains(name)?"设备不可用，请重新选择。":!name.StartsWith("CABLE Input")?"语音将直接输出到此设备。":null!;
    }
    private void SaveVoice()
    {
        if(!ready)return;
        config["shortcut"]=Shortcut.IsOn;
        config["gain"]=(int)Gain.Value;
        config["mode"]=Mode.SelectedIndex==0?"hold":"toggle";
        Write("settings.json",config);
        UpdateVoice();
        state="";
        Refresh();
    }
    private void ChangeVoice(object sender,RoutedEventArgs e)=>SaveVoice();
    private void ModeChanged(object sender,SelectionChangedEventArgs e)=>SaveVoice();
    private void GainChanged(object sender,RangeBaseValueChangedEventArgs e)=>SaveVoice();

    private void Refresh()
    {
        using var core=EventWaitHandle.TryOpenExisting(@"Local\MiRemote2_Stop",out var evt)?evt:null;
        running=core!=null;
        if(bringBack.WaitOne(0)){
            hidden=false;
            AppWindow.Show();
            if(Equals(Menu.SelectedItem,Devices))_=CheckNow();
            if(AppWindow.Presenter is OverlappedPresenter op&&op.State==OverlappedPresenterState.Minimized)op.Restore();
            Activate();
        }
        if(hidden&&!running){Close();return;}
        if(running) starting=0;
        else if(starting>0) starting--;
        else stopping=false;
        var path=Path.Combine(Folder,"state.json");
        JsonObject? b=null;
        if(running&&File.Exists(path)){
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            b=JsonNode.Parse(stream)?.AsObject();
        }
        string s;
        if (running) s=stopping||core!.WaitOne(0)?"stopping":b?["state"]?.ToString() is null or "off"?"connecting":b!["state"]!.ToString();
        else if(starting>0)s="starting";
        else if(Mutex.TryOpenExisting(@"Local\RemoteMicRC003_BridgeInstance",out var other)){other.Dispose();s="busy";}
        else s="off";
        if(Equals(Menu.SelectedItem,Buttons)) ShowLastKey();
        var info=b?["info"]?.ToString();
        if(s==state&&info==detail)return;
        state=s;detail=info;
        State.Text=s switch {
            "talking"=>"正在接收语音", "connected" or "warning"=>"已连接", "starting" or "connecting"=>"正在连接",
            "waiting"=>"正在重连", "stopping"=>"正在断开", "busy"=>"旧版正在运行", _=>"未连接"
        };
        Light.Fill=s switch {
            "talking" or "connected"=>new SolidColorBrush(Windows.UI.Color.FromArgb(255,23,154,88)),
            "waiting" or "warning"=>new SolidColorBrush(Windows.UI.Color.FromArgb(255,206,129,10)),
            _=>State.Foreground
        };
        Hint.Text=s switch {
            "busy"=>"请先停止旧版，再连接。",
            "waiting" when info?.Contains("found 0")==true=>"未找到已配对的遥控器，请打开蓝牙设置。",
            "waiting"=>"按方向键唤醒遥控器",
            "connecting" or "starting"=>"请将遥控器放在电脑附近。",
            "warning"=>info!,
            "connected" or "talking"=>"",
            "stopping"=>"正在断开…",
            _=>"点击左下角连接"
        };
        Symbol(ConnectButton,running?"\uE7E8":"\uE702",s is "connecting" or "waiting"?"取消连接":running?"断开连接":"连接设备");
        ConnectButton.IsEnabled=s is not ("busy" or "stopping" or "starting");
        ConnectButton.Style=(Style)Application.Current.Resources[running?"DefaultButtonStyle":"AccentButtonStyle"];
        Diagnostics();
        if(ready&&!checking&&DevicePage.Visibility==Visibility.Visible)RenderHealth();
    }
    private void Connect_Click(object sender,RoutedEventArgs e)
    {
        if(running){
            if(EventWaitHandle.TryOpenExisting(@"Local\MiRemote2_Stop",out var signal)){
                using(signal)signal.Set();
                stopping=true;
            }
        }else{
            Process.Start(new ProcessStartInfo(Core){UseShellExecute=false})!.Dispose();
            starting=6;
        }
        Refresh();
    }
}

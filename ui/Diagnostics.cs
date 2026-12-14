using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Media.Devices;

namespace MiRemote;

public sealed partial class MainWindow
{
    private TextBlock? diagnosticConnection, diagnosticAudio, diagnosticShortcut, diagnosticKeys, diagnosticLog;
    private TextBlock? diagnosticAdapter, diagnosticPaired, diagnosticCapture, diagnosticCable, diagnosticDriver, diagnosticPrivacy, diagnosticSpeech;
    private Button? useCable;
    private Expander? diagnosticDetails, diagnosticLogSection;
    private bool diagnosticProbing;
    private bool? captureCableAvailable;
    private readonly DispatcherTimer diagnosticTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    private TextBlock DiagnosticText(string text, bool secondary = false)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (secondary) block.Style = (Style)Root.Resources["Small"];
        return block;
    }

    private Grid DiagnosticRow(string title, TextBlock status, params UIElement[] actions)
    {
        var row = Columns(20,1,2,-116);
        row.MinHeight = 48;
        row.BorderThickness = new Thickness(0,0,0,1);
        row.BorderBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(38,128,128,128));
        row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        status.VerticalAlignment = VerticalAlignment.Center;
        status.HorizontalAlignment = HorizontalAlignment.Left;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.TextWrapping = TextWrapping.NoWrap;
        Grid.SetColumn(status, 1);
        row.Children.Add(status);
        var options = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 4 };
        foreach (var action in actions) options.Children.Add(action);
        Grid.SetColumn(options, 2);
        row.Children.Add(options);
        return row;
    }

    private static UIElement ExpanderHeading(string title, string icon)
    {
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, MinHeight = 66, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(new FontIcon { Glyph = icon, FontSize = 18, VerticalAlignment = VerticalAlignment.Center });
        heading.Children.Add(new TextBlock { Text = title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        return heading;
    }

    private HyperlinkButton DiagnosticSettings(string label, string target)
    {
        var button = new HyperlinkButton { Content = label, Tag = target, Padding = new Thickness(0, 4, 12, 4) };
        button.Click += OpenSettings;
        return button;
    }

    private void InitDiagnostics()
    {
        diagnosticConnection = DiagnosticText("待检查", true);
        diagnosticAudio = DiagnosticText("待检查", true);
        diagnosticShortcut = DiagnosticText("待检查", true);
        diagnosticKeys = DiagnosticText("待检查", true);
        diagnosticLog = DiagnosticText("暂无运行日志。", true);
        diagnosticAdapter = DiagnosticText("待检查", true);
        diagnosticPaired = DiagnosticText("待检查", true);
        diagnosticCapture = DiagnosticText("待检查", true);
        diagnosticCable = DiagnosticText("待检查", true);
        diagnosticDriver = DiagnosticText("待检查", true);
        diagnosticPrivacy = DiagnosticText("待检查", true);
        diagnosticSpeech = DiagnosticText("需手动测试", true);

        var manager = new HyperlinkButton { Content = "设备管理器", Padding = new Thickness(0, 4, 12, 4) };
        manager.Click += OpenDeviceManager;
        useCable = new Button { Content = "选择 CABLE", IsEnabled = false };
        useCable.Click += SelectCable;
        var voice = new HyperlinkButton { Content = "语音设置" };
        voice.Click += ToVoice;
        var buttons = new HyperlinkButton { Content = "按键配置" };
        buttons.Click += ToButtons;
        var details = new StackPanel { Margin = new Thickness(40,0,0,0), Spacing = 2, HorizontalAlignment = HorizontalAlignment.Stretch };
        details.Children.Add(DiagnosticRow("设备连接", diagnosticConnection, DiagnosticSettings("蓝牙设置", "bluetooth")));
        details.Children.Add(DiagnosticRow("蓝牙适配器", diagnosticAdapter));
        details.Children.Add(DiagnosticRow("已配对设备", diagnosticPaired));
        details.Children.Add(DiagnosticRow("遥控器按键", diagnosticKeys, buttons));
        details.Children.Add(DiagnosticRow("语音输出", diagnosticAudio, voice));
        details.Children.Add(DiagnosticRow("录音设备", diagnosticCapture, DiagnosticSettings("声音设置", "sound")));
        details.Children.Add(DiagnosticRow("虚拟音频", diagnosticCable, useCable));
        details.Children.Add(DiagnosticRow("音频驱动", diagnosticDriver, manager));
        details.Children.Add(DiagnosticRow("快捷键", diagnosticShortcut));
        details.Children.Add(DiagnosticRow("麦克风权限", diagnosticPrivacy, DiagnosticSettings("权限设置", "privacy-microphone")));
        details.Children.Add(DiagnosticRow("Windows 听写", diagnosticSpeech, DiagnosticSettings("语音设置", "speech")));
        details.Children.Add(DiagnosticRow("应用管理", DiagnosticText("", true), DiagnosticSettings("应用设置", "appsfeatures")));
        diagnosticDetails = new Expander { Header = ExpanderHeading("系统详情", "\uE713"), Content = details, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch };
        CheckPage.Children.Add(diagnosticDetails);

        var open = new Button { Content = "打开文件夹", HorizontalAlignment = HorizontalAlignment.Right };
        open.Click += OpenFolder;
        var logs = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Stretch };
        logs.Children.Add(diagnosticLog);
        logs.Children.Add(open);
        diagnosticLogSection = new Expander { Header = ExpanderHeading("运行日志", "\uE7C3"), Content = logs, HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch };
        diagnosticLogSection.Expanding += (_, _) => Diagnostics();
        CheckPage.Children.Add(diagnosticLogSection);
        diagnosticTimer.Tick += (_, _) => { if (diagnosticLogSection.IsExpanded) Diagnostics(); };
        diagnosticTimer.Start();
        Closed += (_, _) => diagnosticTimer.Stop();
    }

    private void ExpandDiagnostics() {
        if (diagnosticDetails == null) return;
        diagnosticDetails.IsExpanded = true;
        _ = Root.DispatcherQueue.TryEnqueue(() => diagnosticDetails.StartBringIntoView());
    }

    private void ExpandLog() {
        if (diagnosticLogSection == null) return;
        diagnosticLogSection.IsExpanded = true;
        _ = Root.DispatcherQueue.TryEnqueue(() => diagnosticLogSection.StartBringIntoView());
    }

    private static string[] CableInputs(IEnumerable<string> names) => names
        .Where(n => string.Equals(n, "CABLE Input", StringComparison.OrdinalIgnoreCase)
            || (n.StartsWith("CABLE Input (", StringComparison.OrdinalIgnoreCase)
                && n.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase)))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private void SelectCable(object sender, RoutedEventArgs e)
    {
        var matches = CableInputs(devices);
        if (!audioChecked || matches.Length != 1) return;
        config["endpoint"] = matches[0];
        loadingAudio = true;
        try { Outputs.SelectedItem = matches[0]; }
        finally { loadingAudio = false; }
        SaveVoice();
        Diagnostics();
    }

    private static async Task<string[]> PairedRemotes()
    {
        var selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        var paired = await DeviceInformation.FindAllAsync(selector).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        string[] names = { "mi rc", "xiaomi bluetooth remote 2 pro", "小米蓝牙语音遥控器" };
        return paired.Where(d => names.Contains(d.Name.Trim(), StringComparer.OrdinalIgnoreCase)).Select(d => d.Name).ToArray();
    }

    private static async Task<(string,bool?)> RadioStatus()
    {
        var radios = await Radio.GetRadiosAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(8));
        var bluetooth = radios.Where(r => r.Kind == RadioKind.Bluetooth).ToArray();
        if (bluetooth.Length == 0) return ("未找到",null);
        if (bluetooth.Any(r => r.State == RadioState.On)) return ("已开启",true);
        if (bluetooth.All(r => r.State == RadioState.Off)) return ("已关闭",false);
        return ("状态未知",null);
    }

    private static async Task<(string, bool)> CaptureStatus()
    {
        var selector = MediaDevice.GetAudioCaptureSelector();
        var inputs = await DeviceInformation.FindAllAsync(selector).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        var enabled = inputs.Where(d => d.IsEnabled).ToArray();
        bool cable = enabled.Any(d => d.Name.StartsWith("CABLE Output", StringComparison.OrdinalIgnoreCase));
        bool dji = enabled.Any(d => d.Name.Contains("DJI", StringComparison.OrdinalIgnoreCase));
        string summary = $"{enabled.Length} 个可用" + (dji ? " · 含 DJI" : "");
        return (summary, cable);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo { public uint size; public Guid classId; public uint instance; public IntPtr reserved; }
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid id,string? enumerator,IntPtr hwnd,uint flags);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set,uint index,ref DeviceInfo item);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set,ref DeviceInfo item,uint prop,out uint type,byte[] data,uint size,out uint used);
    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint flags,out uint problem,uint instance,uint reserved);
    private static Task<(string,bool?)> CableDriverStatus()=>Task.Run<(string,bool?)>(()=>{
        var media=new Guid("4d36e96c-e325-11ce-bfc1-08002be10318");
        IntPtr set=SetupDiGetClassDevsW(ref media,null,IntPtr.Zero,2);
        if(set==new IntPtr(-1))return ("状态未知",null);
        var findings=new List<string>();
        try{
            var device=new DeviceInfo{size=(uint)Marshal.SizeOf<DeviceInfo>()};
            byte[] buffer=new byte[2048];
            for(uint i=0;SetupDiEnumDeviceInfo(set,i,ref device);i++){
                // SPDRP_FRIENDLYNAME, with SPDRP_DEVICEDESC for drivers that do not set it.
                if(!SetupDiGetDeviceRegistryPropertyW(set,ref device,12,out _,buffer,(uint)buffer.Length,out var used)
                    &&!SetupDiGetDeviceRegistryPropertyW(set,ref device,0,out _,buffer,(uint)buffer.Length,out used))continue;
                if(!Encoding.Unicode.GetString(buffer,0,(int)used).TrimEnd('\0').Equals("VB-Audio Virtual Cable",StringComparison.OrdinalIgnoreCase))continue;
                if(CM_Get_DevNode_Status(out var flags,out var code,device.instance,0)!=0)findings.Add("状态未知");
                else if(code!=0)findings.Add(code==10?"启动失败（代码 10）":$"异常（代码 {code}）");
                else findings.Add((flags&8)!=0?"正常运行":"未启动");
            }
        }finally{SetupDiDestroyDeviceInfoList(set);}
        bool? ok=findings.Contains("状态未知")?null:findings.Count>0&&findings.All(s=>s=="正常运行");
        return ((findings.Count==0?"未找到":string.Join("，",findings.GroupBy(s=>s).Select(g=>$"{g.Count()} 个{g.Key}"))),ok);
    });

    private async void OpenDeviceManager(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("devmgmt.msc") { UseShellExecute = true }); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (Root.XamlRoot != null)
                await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "无法打开设备管理器", Content = "请在 Windows 搜索中打开设备管理器。", CloseButtonText = "确定" }.ShowAsync();
        }
    }

    private static (string,bool?) PrivacyStatus()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone");
            using var desktop = key?.OpenSubKey("NonPackaged");
            static string Interpret(object? value) => value?.ToString()?.ToLowerInvariant() switch {
                "allow" => "允许", "deny" => "拒绝", _ => "未能读取"
            };
            var apps=Interpret(key?.GetValue("Value"));
            var host=Interpret(desktop?.GetValue("Value"));
            return ($"应用 {apps} · 桌面 {host}",apps=="拒绝"||host=="拒绝"?false:apps=="允许"&&host=="允许"?true:null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return ("状态未知",null); }
    }

    private async Task ProbeDiagnostics()
    {
        if (diagnosticProbing) return;
        diagnosticProbing = true;
        radioOk=driverOk=privacyOk=null;paired=null;
        diagnosticAdapter!.Text = "检查中";
        diagnosticPaired!.Text = "检查中";
        diagnosticCapture!.Text = "检查中";
        diagnosticCable!.Text = "检查中";
        captureCableAvailable = null;
        diagnosticDriver!.Text = "检查中";
        try
        {
            var radioTask = RadioStatus();
            var pairTask = PairedRemotes();
            var captureTask = CaptureStatus();
            var driverTask = CableDriverStatus();
            var privacyTask = Task.Run(PrivacyStatus);
            try { (diagnosticAdapter.Text,radioOk) = await radioTask; }
            catch (Exception) { diagnosticAdapter.Text = "检查失败"; }
            try {
                var remotes = await pairTask;
                paired=remotes.Length;
                diagnosticPaired.Text = remotes.Length switch {
                    0 => "未找到遥控器",
                    1 => "已找到 1 台",
                    _ => $"已找到 {remotes.Length} 台"
                };
            } catch (Exception) { diagnosticPaired.Text = "检查失败"; }
            try {
                var (summary, cableOutput) = await captureTask;
                diagnosticCapture.Text = summary;
                captureCableAvailable = cableOutput;
            } catch (Exception) {
                diagnosticCapture.Text = "检查失败";
                diagnosticCable.Text = "录音端状态未知";
            }
            try { (diagnosticDriver.Text,driverOk) = await driverTask; }
            catch (Exception) { diagnosticDriver.Text = "状态未知"; }
            (diagnosticPrivacy!.Text,privacyOk) = await privacyTask;
            diagnosticSpeech!.Text = "需手动测试";
        }
        finally { diagnosticProbing = false; Diagnostics(); if(!checking) RenderHealth(); }
    }

    private void Diagnostics()
    {
        if (diagnosticConnection == null || config == null) return;
        diagnosticConnection.Text = State.Text;
        string endpoint = config["endpoint"]?.ToString() ?? "";
        bool available = devices.Any(d => string.Equals(d, endpoint, StringComparison.OrdinalIgnoreCase));
        if (useCable != null) useCable.IsEnabled = audioChecked && CableInputs(devices).Length == 1;
        if (captureCableAvailable is bool cableOutput) {
            string render = !audioChecked ? "播放端尚未检查" : CableInputs(devices).Length switch {
                0 => "输入未找到", 1 => "输入可用", _ => "多个输入"
            };
            diagnosticCable!.Text = $"{render} · {(cableOutput ? "输出可用" : "输出未找到")}";
        }
        diagnosticAudio!.Text = !audioChecked ? "待检查"
            : available ? endpoint
            : "所选设备未找到";
        diagnosticShortcut!.Text = config["shortcut"]?.GetValue<bool>() == true
            ? $"{Label(config["hotkey"]!.ToString())} · {(config["mode"]?.ToString() == "hold" ? "按住" : "切换")}" : "已关闭";
        bool keyError = File.Exists(Path.Combine(Folder, "keys-error.txt"));
        diagnosticKeys!.Text = !running ? "连接后检查"
            : keyError ? "检测失败"
            : "请按键验证";

        if(diagnosticLogSection?.IsExpanded != true)return;
        try
        {
            string path = Path.Combine(Folder, "runtime.log");
            if (!File.Exists(path)) { diagnosticLog!.Text = "暂无运行日志。"; return; }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var recent = new Queue<string>();
            while (reader.ReadLine() is string line)
            {
                if (line.Length > 4096) continue;
                try {
                    using var item = JsonDocument.Parse(line);
                    var root = item.RootElement;
                    var when = DateTimeOffset.FromUnixTimeSeconds(root.GetProperty("time").GetInt64()).ToLocalTime();
                    string category = root.GetProperty("category").GetString() ?? "";
                    string message = root.GetProperty("message").GetString() ?? "";
                    recent.Enqueue($"{when:MM-dd HH:mm:ss}  {category}  {message}");
                    if (recent.Count > 8) recent.Dequeue();
                }
                catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or ArgumentOutOfRangeException) { }
            }
            diagnosticLog!.Text = recent.Count == 0 ? "暂无完整运行记录。" : string.Join("\n", recent);
        }
        catch (IOException) { diagnosticLog!.Text = "日志暂时不可读取，请稍后重试。"; }
        catch (UnauthorizedAccessException) { diagnosticLog!.Text = "日志文件无法访问，请检查文件权限。"; }
    }
}

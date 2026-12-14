using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Path=System.IO.Path;

namespace MiRemote;

public sealed partial class MainWindow
{
    private readonly string activityFile=Path.Combine(Folder,"activity.jsonl");
    private JsonObject activitySettings=new();
    private readonly List<JsonObject> activityItems=new();
    private StackPanel? activityList;
    private TextBox? activitySearch;
    private ComboBox? activityFilter;
    private long activityOffset;
    private string activityFragment="";
    private DispatcherTimer? activityTimer;
    private DispatcherTimer? activityRefreshTimer;
    private ActivityOverlay? activityOverlay;
    private long activityWatermark;
    private readonly HashSet<string> activitySeen=new();
    private readonly Queue<string> activitySeenOrder=new();
    private int activityLimit=30;
    private Button? activityMore;
    public bool OverlayEnabled => activitySettings["enabled"]?.GetValue<bool>() == true;

    private void InitActivity()
    {
        var path=Path.Combine(Folder,"activity-settings.json");
        if(File.Exists(path)) activitySettings=Read(path);
        else {
            var source=Path.Combine(Old,"config.json");
            var previous=File.Exists(source)?Read(source):new JsonObject();
            activitySettings=new JsonObject {
                ["enabled"]=previous["action_overlay_enabled"]?.GetValue<bool>()??false,
                ["duration_ms"]=previous["action_overlay_duration_ms"]?.GetValue<int>()??2000,
                ["show_button"]=previous["action_overlay_show_button"]?.GetValue<bool>()??true,
                ["show_action"]=previous["action_overlay_show_action"]?.GetValue<bool>()??true,
                ["show_app"]=previous["action_overlay_show_app"]?.GetValue<bool>()??true,
                ["cleared_at"]=0L
            };
            SaveActivitySettings();
        }
        capStyle=activitySettings["style"]?.GetValue<int>()??0;
        ReadActivityHistory();
        activityOffset=File.Exists(activityFile)?new FileInfo(activityFile).Length:0;
        BuildActivityPage();
        activityRefreshTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        activityRefreshTimer.Tick+=(_,_)=>{activityRefreshTimer.Stop();if(ActivityPage.Visibility==Visibility.Visible)RefreshActivity();};
        activityTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(75)};
        activityTimer.Tick+=(_,_)=>PollActivity();
        activityTimer.Start();
    }
    private void SaveActivitySettings()=>Write("activity-settings.json",activitySettings);
    private static string ItemText(JsonObject e,string name)=>e[name]?.ToString()??"";
    private static string ButtonText(string id)=>layout.FirstOrDefault(x=>x.id==id).name??id;
    private static string GestureText(string value)=>value switch {"double_click"=>"双击","long_press"=>"长按",_=>"单击"};
    private string ProfileText(string value)=>value.StartsWith("user_")?profiles["profiles"]!.AsArray().FirstOrDefault(p=>p!["id"]!.ToString()==value)?["name"]?.ToString()??"自定义应用":value switch {"global" or "default" or ""=>"通用","browser"=>"浏览器","cursor"=>"Cursor","codex"=>"Codex",_=>value};
    private static string ActionText(JsonObject e)
    {
        if(e["action"] is JsonValue v)return v.ToString();
        var action=e["action"] as JsonObject;
        var kind=action?["kind"]?.ToString()??"";
        return kind=="key_combo"?Label(Combo(action)):actions.GetValueOrDefault(kind,kind);
    }
    private static long Timestamp(JsonObject e)
    {
        if(long.TryParse(ItemText(e,"time"),out var t))return t;
        return DateTimeOffset.TryParse(ItemText(e,"timestamp"),out var date)?date.ToUnixTimeMilliseconds():0;
    }
    private static bool IsAfterClear(JsonObject e,long cutoff)=>Timestamp(e)>cutoff;
    private void ReadActivityHistory()
    {
        activityItems.Clear();
        long cutoff=activitySettings["cleared_at"]?.GetValue<long>()??0;
        var oldFile=Path.Combine(Old,"activity.json");
        if(File.Exists(oldFile)) {
            try {
                var old=Read(oldFile);
                if(old["events"] is JsonArray events) foreach(var node in events)
                    if(node is JsonObject e && IsAfterClear(e,cutoff)) activityItems.Add((JsonObject)e.DeepClone());
            } catch(IOException) {} catch(JsonException) {}
        }
        if(File.Exists(activityFile)) {
            try {
                using var fs=new FileStream(activityFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                using var reader=new StreamReader(fs);
                string? line;
                while((line=reader.ReadLine())!=null) AddActivityLine(line,cutoff,false);
            } catch(IOException) {}
        }
    }
    private void AddActivityLine(string line,long cutoff,bool show)
    {
        try {
            if(JsonNode.Parse(line) is not JsonObject e || !IsAfterClear(e,cutoff))return;
            long stamp=Timestamp(e);
            if(show && (stamp<activityWatermark || activitySeen.Contains(line)))return;
            if(activitySeen.Add(line))activitySeenOrder.Enqueue(line);
            if(activitySeenOrder.Count>2000)activitySeen.Remove(activitySeenOrder.Dequeue());
            activityWatermark=Math.Max(activityWatermark,stamp);
            activityItems.Add(e);
            if(activityItems.Count>2000)activityItems.RemoveRange(0,200);
            if(show && OverlayEnabled && (Opt("filter",0) switch{
                1=>e["action"]?["kind"]?.ToString()=="key_combo",2=>Outcome(e) is 2 or 3,3=>Outcome(e)==0,_=>true
            })) ShowActivityOverlay(e);
        } catch(JsonException) {}
    }
    private void PollActivity()
    {
        if(!File.Exists(activityFile))return;
        try {
            using var fs=new FileStream(activityFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(fs.Length<activityOffset){activityOffset=0;activityFragment="";}
            fs.Position=activityOffset;
            using var reader=new StreamReader(fs);
            string input=activityFragment+reader.ReadToEnd();
            activityOffset=fs.Position;
            var lines=input.Split('\n');
            activityFragment=lines[^1];
            long cutoff=activitySettings["cleared_at"]?.GetValue<long>()??0;
            foreach(var line in lines.Take(lines.Length-1))AddActivityLine(line,cutoff,true);
            if(lines.Length>1 && activityList!=null && ActivityPage.Visibility==Visibility.Visible && activityRefreshTimer?.IsEnabled==false)activityRefreshTimer.Start();
        } catch(IOException) {}
    }
    private void BuildActivityPage()
    {
        ActivityPage.Children.Clear();
        InitInsights();
        ActivityPage.Children.Add(new TextBlock{Text="活动记录",FontSize=18,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new Thickness(0,12,0,0)});
        activitySearch=new TextBox{PlaceholderText="搜索按键、动作、应用或结果",HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=160};
        activityFilter=new ComboBox{MinWidth=115};
        activityFilter.Items.Add("全部记录");activityFilter.Items.Add("正常响应");activityFilter.Items.Add("异常警告");activityFilter.Items.Add("未执行");activityFilter.Items.Add("测试预览");activityFilter.SelectedIndex=0;
        var clear=new Button();Symbol(clear,"\uE74D","清空记录");
        var tools=new Grid{ColumnSpacing=10};
        tools.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        tools.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});tools.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Grid.SetColumn(activitySearch,0);Grid.SetColumn(activityFilter,1);Grid.SetColumn(clear,2);
        tools.Children.Add(activitySearch);tools.Children.Add(activityFilter);tools.Children.Add(clear);
        ActivityPage.Children.Add(tools);
        activityList=new StackPanel{Spacing=0};ActivityPage.Children.Add(new Border{Style=(Style)Root.Resources["Card"],Child=activityList});
        activityMore=new Button{Content="加载更多",HorizontalAlignment=HorizontalAlignment.Center};
        activityMore.Click+=(_,_)=>{activityLimit+=30;RefreshActivity();};ActivityPage.Children.Add(activityMore);
        activitySearch.TextChanged+=(_,_)=>{activityLimit=30;RefreshActivity();};activityFilter.SelectionChanged+=(_,_)=>{activityLimit=30;RefreshActivity();};
        clear.Click+=async (_,_)=>{
            var d=new ContentDialog{XamlRoot=Root.XamlRoot,Title="清空活动记录？",Content="隐藏现有记录，保留原文件。",PrimaryButtonText="清空",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
            if(await d.ShowAsync()!=ContentDialogResult.Primary)return;
            activitySettings["cleared_at"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();SaveActivitySettings();activityItems.Clear();RefreshActivity();
        };
        RefreshActivity();
    }
    private void RefreshActivity()
    {
        if(activityList==null)return;
        activityList.Children.Clear();
        string query=activitySearch?.Text.Trim()??"";
        int filter=activityFilter?.SelectedIndex??0;
        var data=History(period);
        ShowInsights(data);
        int count=0;
        foreach(var e in data) {
            string button=ItemText(e,"button");if(button=="")button=ItemText(e,"button_id");
            string gesture=ItemText(e,"gesture");if(gesture=="")gesture=ItemText(e,"trigger");
            string profile=ItemText(e,"profile");if(profile=="")profile=ItemText(e,"app_name");
            string result=ItemText(e,"result");if(result=="")result=ItemText(e,"outcome_text");
            string action=ActionText(e);
            string text=$"{ButtonText(button)} · {GestureText(gesture)}    {ProfileText(profile)}\n{action}  ·  {result}";
            int status=Outcome(e);
            if(query.Length>0&&!text.Contains(query,StringComparison.OrdinalIgnoreCase))continue;
            if(filter==1&&status!=0||filter==2&&status is not (2 or 3)||filter==3&&status!=1||filter==4&&status!=4)continue;
            long timestamp=Timestamp(e);
            var row=new Grid{ColumnSpacing=10,Padding=new Thickness(0,7,0,7)};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(100)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            var timeText=new TextBlock{Text=timestamp>0?DateTimeOffset.FromUnixTimeMilliseconds(timestamp).ToLocalTime().ToString("MM-dd HH:mm:ss"):"—",Opacity=.65,FontSize=12};
            var keyText=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={KeyIcon(button,15),Copy(GestureText(gesture),13)}};
            Describe(keyText,ButtonText(button)+" · "+GestureText(gesture));
            var actionText=new TextBlock{Text=action+" · "+ProfileText(profile),TextTrimming=TextTrimming.CharacterEllipsis};
            var resultText=new TextBlock{Text=result,Opacity=.7,TextTrimming=TextTrimming.CharacterEllipsis};
            if(status==2||status==3){resultText.Foreground=Paint(Caution);resultText.Opacity=1;}
            Describe(resultText,result+"  "+Advice(e));
            Grid.SetColumn(keyText,1);Grid.SetColumn(actionText,2);Grid.SetColumn(resultText,3);
            row.Children.Add(timeText);row.Children.Add(keyText);row.Children.Add(actionText);row.Children.Add(resultText);
            activityList.Children.Add(row);if(++count>=activityLimit)break;
        }
        if(count==0)activityList.Children.Add(new TextBlock{Text="没有符合条件的记录",Opacity=.65});
        if(activityMore!=null)activityMore.Visibility=count>=activityLimit?Visibility.Visible:Visibility.Collapsed;
    }
    private void ShowActivityOverlay(JsonObject e)
    {
        string id=ItemText(e,"button");if(id=="")id=ItemText(e,"button_id");
        string gesture=ItemText(e,"gesture");if(gesture=="")gesture=ItemText(e,"trigger");
        string profile=ItemText(e,"profile");if(profile=="")profile=ItemText(e,"app_name");
        var selectedButton=layout.FirstOrDefault(k=>k.id==id);
        var key=Flag("show_button")?ButtonText(id)+"  ·  "+GestureText(gesture):"";
        var app=Flag("show_app")?ProfileText(profile):"";
        var action=Flag("show_action")?ActionText(e):"";
        if(key==""&&app==""&&action=="")key="RC003";
        if(ItemText(e,"result").Contains("未执行")&&action!="")app=app==""?"预设 · 未执行":app+"  ·  未执行";
        activityOverlay??=new ActivityOverlay();
        activityOverlay.Show(key,app,action,selectedButton.x,selectedButton.y,selectedButton.size,Root.XamlRoot?.RasterizationScale??1,Math.Clamp(activitySettings["duration_ms"]?.GetValue<int>()??2000,800,8000),capStyle,Dark,Accent,
            Opt("scale",100),Opt("opacity",94),Opt("placement",0),systemColors.AnimationsEnabled?Opt("motion",2):0,
            Flag("remote"),Flag("modifiers"),Opt("rounding",7),Flag("contrast",false),Flag("trail",false),Opt("modifier_tone",0),Opt("border",1),Flag("shadow"));
    }
}

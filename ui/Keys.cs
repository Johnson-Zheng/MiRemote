using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Path=System.IO.Path;

namespace MiRemote;

public sealed partial class MainWindow
{
    private static readonly (string id,string name,int x,int y,int size)[] layout={
        ("power","电源",362,153,33),("mic","麦克风",437,153,33),
        ("up","向上",400,198,29),("left","向左",353,244,29),("ok","确认",400,244,61),
        ("right","向右",447,244,29),("down","向下",400,291,29),
        ("back","返回",370,334,46),("home","主页",370,388,46),("menu","菜单",370,442,46),
        ("tv","电视",430,442,46),("volume_up","音量 +",430,334,46),("volume_down","音量 −",430,388,46)
    };
    private static readonly Dictionary<string,string> actions=new(){
        ["key_combo"]="自定义快捷键",["escape"]="退出 (Esc)",["return"]="确认 (Enter)",
        ["delete_backward"]="退格",["arrow_up"]="↑ 上",["arrow_down"]="↓ 下",
        ["arrow_left"]="← 左",["arrow_right"]="→ 右",["app_switcher"]="切换窗口",
        ["context_menu"]="右键菜单",["show_desktop"]="显示桌面",["play_pause"]="播放 / 暂停",
        ["system_volume_up"]="调高音量",["system_volume_down"]="调低音量",
        ["system_volume_mute"]="静音",["open_cursor"]="打开 Cursor",["open_codex"]="打开 Codex",["disabled"]="不追加动作",
        ["voice"]="语音输入",["open_remote_mic"]="打开小米遥控器",["open_claude"]="打开 Claude",
        ["open_cmux"]="打开 cmux",["open_wechat"]="打开微信",["open_slack"]="打开 Slack",
        ["open_wecom"]="打开企业微信",["open_netease_music"]="打开网易云音乐",["open_chrome"]="打开 Chrome",
        ["open_edge"]="打开 Edge",["open_zed"]="打开 Zed"
    };
    private static readonly string[] gestures={"single_click","double_click","long_press"};
    private int scene,selected=8,gesture;
    private JsonObject SelectedMap=>scene==0?bindings:profiles["profiles"]![scene-1]!.AsObject();
    private string SelectedId=>layout[selected].id;
    private static readonly Brush Clear=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    private readonly List<(Button label,ContentControl sub,Ellipse ring,Polyline line)> targets=new();
    private readonly List<Button> sceneButtons=new();
    private static readonly string[] gestureNames={"单击","双击","长按"};
    private static readonly (bool left,int y)[] positions={
        (true,46),(false,46),(true,124),(true,201),(false,201),(false,124),(true,278),
        (true,355),(true,432),(true,509),(false,432),(false,278),(false,355)
    };
    private void InitKeys()
    {
        BoardImage.Source=Remote.Source=new BitmapImage(new Uri(RemoteArtwork));
        BuildScenes();
        for(int i=0;i<layout.Length;i++){
            var key=layout[i];
            int index=i;
            var (left,y)=positions[i];
            double x=key.x-115,cy=key.y-94;
            var line=new Polyline{StrokeThickness=1.6,IsHitTestVisible=false};
            double edge=left?166:404,rail=left?188:382;
            // Route the vertical arrows around the outside of the D-pad.
            if(i==2){rail=206;}
            if(i==5){rail=368;}
            line.Points.Add(new Windows.Foundation.Point(edge,y));
            line.Points.Add(new Windows.Foundation.Point(rail,y));
            double endY=key.id=="ok"?cy+19:cy;
            double endX=key.id=="ok"?x+23:x+(left?-1:1)*key.size*0.48;
            line.Points.Add(new Windows.Foundation.Point(left?218:352,endY));
            line.Points.Add(new Windows.Foundation.Point(endX,endY));
            Board.Children.Add(line);
            var sub=new ContentControl{HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center};
            var row=Columns(9,0,1);
            Put(row,0,KeyIcon(key.id,19));
            Put(row,1,new StackPanel{Spacing=1,Children={Copy(key.name,15,true),sub}});
            var label=new Button{Padding=new Thickness(9,3,9,3),Width=152,Height=62,CornerRadius=new CornerRadius(12),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=row};
            Canvas.SetLeft(label,left?14:404);Canvas.SetTop(label,y-31);
            Board.Children.Add(label);
            var ring=new Ellipse{Width=key.size,Height=key.size,Fill=Clear,StrokeThickness=3};
            Canvas.SetLeft(ring,x-key.size/2.0);Canvas.SetTop(ring,cy-key.size/2.0);
            Canvas.SetZIndex(ring,2);
            Board.Children.Add(ring);
            var mini=new Ellipse{Width=key.size,Height=key.size,Fill=Clear};
            Canvas.SetLeft(mini,x-key.size/2.0-210);Canvas.SetTop(mini,cy-key.size/2.0-18);
            Photo.Children.Add(mini);
            label.Click+=(_,_)=>SelectButton(index);
            ring.Tapped+=(_,_)=>SelectButton(index);
            mini.Tapped+=(_,_)=>{Menu.SelectedItem=Buttons;SelectButton(index);};
            ToolTipService.SetToolTip(mini,key.name);
            ToolTipService.SetToolTip(ring,key.name);
            targets.Add((label,sub,ring,line));
            label.PointerEntered+=(_,_)=>Highlight(index,true);
            label.PointerExited+=(_,_)=>Highlight(index,false);
            ring.PointerEntered+=(_,_)=>Highlight(index,true);
            ring.PointerExited+=(_,_)=>Highlight(index,false);
        }
        Workbench.SizeChanged+=(_,e)=>ToolsColumn.Width=new GridLength(e.NewSize.Width<840?265:310);
        Board.ActualThemeChanged+=(_,_)=>{if(ready)ShowKey();};
    }
    private void Highlight(int i,bool hover)
    {
        var (label,sub,ring,line)=targets[i];
        bool focus=selected==i;
        bool dark=Board.ActualTheme==ElementTheme.Dark;
        line.Stroke=focus||hover?Paint(Accent):Paint(Ink,95);
        line.StrokeThickness=focus?3:1.4;
        ring.Stroke=focus||hover?Paint(i<2?Microsoft.UI.Colors.Black:Microsoft.UI.Colors.White):Clear;
        ring.Fill=focus||hover?Paint(Accent,82):Clear;
        label.Background=focus?Paint(Accent,34):Paint(Microsoft.UI.Colors.White,dark?(byte)14:(byte)238);
        label.BorderBrush=focus||hover?Paint(Accent):Paint(Ink,34);
        label.BorderThickness=new Thickness(focus?2:1);
        label.Foreground=Paint(focus?Accent:Ink);
        sub.Opacity=focus?1:0.84;
    }
    private void SelectButton(int i){
        selected=i;
        SearchAction.Text="";
        ShowKey();
        Reveal(targets[i].label,true);Reveal(KeyName,true);Reveal(CurrentAction,true);
    }
    private void BuildScenes()
    {
        Scenes.Children.Clear();
        sceneButtons.Clear();
        for(int i=0;i<=profiles["profiles"]!.AsArray().Count;i++){
            int index=i;
            var profile=i==0?null:profiles["profiles"]![i-1];
            string name=i==0?"通用":profile!["name"]?.ToString()??ProfileText(profile["id"]!.ToString());
            var b=new Button{Padding=new Thickness(12,7,12,7),MaxWidth=180,CornerRadius=new CornerRadius(6),
                Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=7,Children={
                    new FontIcon{Glyph=profile?["id"]?.ToString() switch {null=>"\uE80A","cursor"=>"\uE943","codex"=>"\uE756","browser"=>"\uE774",_=>"\uECAA"},FontSize=15},
                    new TextBlock{Text=name,MaxWidth=131,TextTrimming=TextTrimming.CharacterEllipsis}}}};
            b.Click+=(_,_)=>{scene=index;SearchAction.Text="";ShowKey();Reveal(CurrentAction,true);};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,name);
            ToolTipService.SetToolTip(b,i==0?"所有应用的默认设置":string.Join("、",profile!["executables"]!.AsArray().Select(v=>v!.ToString())));
            sceneButtons.Add(b);
            Scenes.Children.Add(b);
        }
    }
    private async void AddProfile(object s,RoutedEventArgs e)
    {
        var picker=new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".exe");
        var file=await picker.PickSingleFileAsync();
        if(file==null)return;
        var rows=profiles["profiles"]!.AsArray();
        int i=0;
        foreach(var row in rows){
            i++;
            if(row!["executables"]!.AsArray().Any(x=>x!.ToString().Equals(file.Name,StringComparison.OrdinalIgnoreCase))){
                scene=i;ShowKey();return;
            }
        }
        rows.Add(new JsonObject{["name"]=file.DisplayName,["id"]="user_"+Guid.NewGuid().ToString("N"),
            ["executables"]=new JsonArray(file.Name),["bindings"]=new JsonObject(),["secondary_bindings"]=new JsonObject()});
        Write("app_profiles.json",profiles);
        scene=rows.Count;
        BuildScenes();
        ShowKey();
        Scenes.UpdateLayout();
        sceneButtons[scene].StartBringIntoView();
    }
    private static string Label(string tokens)=>string.Join(" + ",tokens.Split('+').Select(t=>t.Trim().ToLowerInvariant() switch{
        "lctrl"=>"左 Ctrl","rctrl"=>"右 Ctrl","lalt"=>"左 Alt","ralt"=>"右 Alt","lshift"=>"左 Shift","rshift"=>"右 Shift",
        "lwin"=>"左 Win","rwin"=>"右 Win","escape"=>"Esc","media_play_pause"=>"播放 / 暂停","volume_up"=>"音量 +","volume_down"=>"音量 −","pageup"=>"Page Up","pagedown"=>"Page Down",
        var x when x.Length>0=>char.ToUpperInvariant(x[0])+x[1..],_=>""
    }));
    private static string Combo(JsonNode? a)=>a?["keys"] is JsonArray k?string.Join("+",k.Select(v=>v!.ToString())):"";
    private JsonNode? Binding(JsonObject map,string id,int g)=>g==0?map["bindings"]?[id]:map["secondary_bindings"]?[id]?[gestures[g]];
    private static string DisplayAction(JsonNode? a)
    {
        string kind=a?["kind"]?.ToString()??"";
        return kind switch {""=>"未设置","key_combo"=>Label(Combo(a)),_=>actions.GetValueOrDefault(kind,kind)};
    }
    private void Indicate(Button b,bool on)
    {
        if(on){b.Background=Paint(Accent);b.Foreground=Paint(OnAccent);b.BorderBrush=Paint(Accent);}
        else {b.ClearValue(Control.BackgroundProperty);b.ClearValue(Control.ForegroundProperty);b.ClearValue(Control.BorderBrushProperty);}
    }
    private void ShowKey()
    {
        bool remap=config["remap"]!.GetValue<bool>();
        bool auto=profiles["enabled"]!.GetValue<bool>();
        RemapDot.Fill=Paint(remap?Good:Ink,remap?(byte)255:(byte)100);
        if(!Equals(Menu.SelectedItem,Buttons))return;
        for(int i=0;i<sceneButtons.Count;i++)
            Indicate(sceneButtons[i],i==scene);
        for(int i=0;i<layout.Length;i++){
            var (b,sub,_,_)=targets[i];
            string id=layout[i].id;
            string desc=id=="mic"?"语音输入":DisplayAction(Binding(SelectedMap,id,gesture)??Binding(bindings,id,gesture));
            sub.Content=testing?Copy("× "+counts[i],15,true):ActionGraphic(id=="mic"?bindings["bindings"]!["mic"]:Binding(SelectedMap,id,gesture)??Binding(bindings,id,gesture),true);
            ToolTipService.SetToolTip(b,$"{layout[i].name}  ·  {desc}");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,layout[i].name+" "+desc);
            Highlight(i,false);
        }
        KeyName.Content=testing?Copy("按键检测",18,true):new StackPanel{Orientation=Orientation.Horizontal,Spacing=9,Children={KeyIcon(SelectedId,19),Copy(layout[selected].name,18,true)}};
        Describe(KeyName,testing?"按键检测":layout[selected].name);
        Symbol(TestButton,testing?"\uE71A":"\uE9D9",testing?"结束检测":"检测按键");
        TestButton.IsEnabled=running;
        TestPanel.Visibility=testing?Visibility.Visible:Visibility.Collapsed;
        ActionsPanel.Visibility=!testing&&SelectedId!="mic"?Visibility.Visible:Visibility.Collapsed;
        MicLink.Visibility=!testing&&SelectedId=="mic"?Visibility.Visible:Visibility.Collapsed;
        MicStatus.Text=voiceSummary;
        if(testing)return;
        bool limited=SelectedId is "back" or "volume_up" or "volume_down";
        bool seenKey=activityItems.Any(e=>ItemText(e,"button")==SelectedId);
        KeyStatus.Text=limited&&!seenKey?"此键可能未上报，请先检测":!remap?"映射已关闭，仅保存配置":scene!=0&&!auto?"自动切换已关闭":"";
        var current=Binding(SelectedMap,SelectedId,gesture);
        var effective=current??Binding(bindings,SelectedId,gesture);
        CurrentAction.Content=ActionGraphic(effective);
        ActionSource.Text=(scene==0?"通用设置":current==null?"沿用通用":"此应用专用")+"  ·  "+gestureNames[gesture];
        var tabs=new[]{Single,Double,Long};
        for(int i=0;i<3;i++){
            Indicate(tabs[i],i==gesture);
            tabs[i].Padding=new Thickness(4,5,4,5);
            tabs[i].Content=Copy(new[]{"•  ","••  ","━  "}[i]+gestureNames[i],13,true);
            Describe(tabs[i],gestureNames[i]+"  ·  "+DisplayAction(Binding(SelectedMap,SelectedId,i)??Binding(bindings,SelectedId,i)));
        }
        FillActions();
    }
    private void Gesture(object sender,RoutedEventArgs e){
        gesture=int.Parse((string)((Button)sender).Tag);
        SearchAction.Text="";ShowKey();Reveal(CurrentAction,true);
    }
    private void FilterActions(object s,TextChangedEventArgs e){if(ready)FillActions();}
    private void FillActions()
    {
        ActionList.Items.Clear();
        var current=Binding(SelectedMap,SelectedId,gesture);
        string active=current?["kind"]?.ToString()??"inherit";
        string q=SearchAction.Text.Trim();
        void Row(string id,string name,string icon){
            if(q.Length!=0&&!name.Contains(q,StringComparison.OrdinalIgnoreCase)&&!id.Contains(q,StringComparison.OrdinalIgnoreCase))return;
            var row=new StackPanel{Tag=id,Orientation=Orientation.Horizontal,Spacing=10,Children={
                new FontIcon{Glyph=active==id?"\uE73E":id.StartsWith("open_")?icon:KeyGlyph(id),FontSize=15,Foreground=active==id?Paint(Accent):State.Foreground},
                new TextBlock{Text=id.StartsWith("arrow_")?"方向"+name.Trim()[^1]:name,VerticalAlignment=VerticalAlignment.Center,FontWeight=active==id?Microsoft.UI.Text.FontWeights.SemiBold:Microsoft.UI.Text.FontWeights.Normal}}};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row,name);
            ActionList.Items.Add(row);
        }
        if(scene>0||gesture>0)Row("inherit",scene>0?"沿用通用":"移除手势","\uE7A7");
        Row("key_combo","录制或输入快捷键","\uE765");
        foreach(var pair in actions.OrderByDescending(x=>x.Key==active)){
            if(pair.Key is "voice" or "key_combo")continue;
            Row(pair.Key,pair.Value,pair.Key.StartsWith("open_")?"\uE8A7":pair.Key.StartsWith("system_")?"\uE767":"\uE8AB");
        }
        if(ActionList.Items.Count==0)ActionList.Items.Add(new TextBlock{Text="没有匹配的动作",Style=(Style)Root.Resources["Small"]});
    }
    private async void ApplyAction(object sender,ItemClickEventArgs e){
        if(e.ClickedItem is not StackPanel row)return;
        var kind=(string)row.Tag;
        if(kind=="key_combo"){await Edit(gesture);return;}
        SaveAction(kind,Array.Empty<string>());
    }
    private void SaveAction(string kind,string[] keys)
    {
        var map=SelectedMap;
        var group=gesture==0?map["bindings"]!.AsObject():((map["secondary_bindings"]??=new JsonObject())[SelectedId]??=new JsonObject()).AsObject();
        string field=gesture==0?SelectedId:gestures[gesture];
        if(kind=="inherit"){
            group.Remove(field);
            if(gesture!=0&&group.Count==0)map["secondary_bindings"]!.AsObject().Remove(SelectedId);
        }else group[field]=new JsonObject{["kind"]=kind,["keys"]=JsonSerializer.SerializeToNode(keys)};
        Write(scene>0?"app_profiles.json":"key_bindings.json",scene>0?profiles:bindings);
        SearchAction.Text="";
        ShowKey();
    }
    private async void MappingOptions(object sender,RoutedEventArgs e){
        var remap=new ToggleSwitch{IsOn=config["remap"]!.GetValue<bool>()};
        var auto=new ToggleSwitch{IsOn=profiles["enabled"]!.GetValue<bool>()};
        var guard=new ToggleSwitch{IsOn=config["f5_guard"]?.GetValue<bool>()==true};
        var stack=new StackPanel{Spacing=4,MaxWidth=450,Children={
            new SettingsCard{Header="按键映射",Description="原生按键可能同时生效。",Content=remap},
            new SettingsCard{Header="按应用切换场景",Content=auto},
            new SettingsCard{Header="麦克风防连发",Description="按住时占用键盘 F5，最长 12 秒。",Content=guard}}};
        bool custom=scene>0&&SelectedMap.ContainsKey("name");
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="映射选项",Content=stack,PrimaryButtonText="保存",SecondaryButtonText=custom?"移除此场景":"",CloseButtonText="取消"};
        var answer=await dialog.ShowAsync();
        if(answer==ContentDialogResult.Secondary){
            var remove=new ContentDialog{XamlRoot=Root.XamlRoot,Title="移除 "+SelectedMap["name"]+" 的自定义场景？",Content="该应用将恢复使用通用映射。",PrimaryButtonText="移除",CloseButtonText="取消"};
            if(await remove.ShowAsync()!=ContentDialogResult.Primary)return;
            profiles["profiles"]!.AsArray().RemoveAt(scene-1);
            scene=0;BuildScenes();
        }else if(answer==ContentDialogResult.Primary){
            config["remap"]=remap.IsOn;
            config["f5_guard"]=guard.IsOn;
            profiles["enabled"]=auto.IsOn;
            Write("settings.json",config);
        }else return;
        Write("app_profiles.json",profiles);ShowKey();
    }
    private bool testing;
    private long until,seen;
    private readonly int[] counts=new int[layout.Length];
    private void Detect(object s,RoutedEventArgs e){
        if(testing){StopTest();return;}
        Array.Clear(counts);
        until=DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeMilliseconds();
        Write("detect.json",new JsonObject{["until"]=until});
        testing=true;
        TestRows.Children.Clear();
        foreach(var key in layout){
            var testRow=Columns(10,1,0);
            Put(testRow,0,new StackPanel{Orientation=Orientation.Horizontal,Spacing=8,Children={KeyIcon(key.id,16),Copy(key.name,14)}});Put(testRow,1,Copy("等待按下",13));
            Describe(testRow,key.name);
            TestRows.Children.Add(testRow);
        }
        ShowKey();ShowLastKey();
    }
    private void StopTest(){
        if(!testing)return;
        testing=false;
        Write("detect.json",new JsonObject{["until"]=0});
        ShowKey();
        bool missing=layout.Where((k,i)=>counts[i]==0).Select(k=>k.id).ToHashSet().SetEquals(new[]{"back","volume_up","volume_down"});
        KeyStatus.Text=missing?"识别 10 / 13 · 返回和音量键未上报":$"本次已识别 {counts.Count(n=>n>0)} / 13 个按键";
    }
    private void ShowLastKey(){
        TestButton.IsEnabled=running;
        if(!testing)return;
        var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if(!running||now>=until){StopTest();return;}
        KeyStatus.Text="检测中 · 仅暂停映射";
        TestSummary.Text=$"已识别 {counts.Count(n=>n>0)} / 13  ·  剩余 {(until-now+999)/1000} 秒";
        string path=Path.Combine(Folder,"last_key.json");
        if(!File.Exists(path))return;
        JsonObject item;
        try{item=Read(path);}catch(IOException){return;}catch(JsonException){return;}
        long stamp=item["time"]!.GetValue<long>();
        if(stamp<until-120000||stamp==seen||item["counts"] is not JsonObject results)return;
        seen=stamp;
        for(int i=0;i<layout.Length;i++){
            counts[i]=results[layout[i].id]?.GetValue<int>()??0;
            ((TextBlock)((Grid)TestRows.Children[i]).Children[1]).Text=counts[i]==0?"等待按下":counts[i]+" 次";
            if(item["button"]!.ToString()==layout[i].id)selected=i;
        }
        ShowKey();
    }
    private async void RestoreBindings(object sender,RoutedEventArgs e)
    {
        var pick=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        pick.Items.Add("导航方案（含主页双击和长按）");
        pick.Items.Add("首次导入的方案");
        if(File.Exists(Path.Combine(Folder,"before-restore.json")))pick.Items.Add("上次恢复前的方案");
        pick.SelectedIndex=0;
        var d=new ContentDialog{XamlRoot=Root.XamlRoot,Title="恢复通用按键",PrimaryButtonText="恢复",CloseButtonText="取消",
            Content=new StackPanel{Spacing=12,Children={pick,new TextBlock{Text="自动备份通用设置，保留应用设置。",TextWrapping=TextWrapping.Wrap}}}};
        if(await d.ShowAsync()!=ContentDialogResult.Primary)return;
        var next=Read(pick.SelectedIndex switch{0=>Path.Combine(Presets,"navigation.json"),1=>Path.Combine(Folder,"previous.json"),_=>Path.Combine(Folder,"before-restore.json")});
        Write("before-restore.json",bindings);
        bindings=next;
        Write("key_bindings.json",bindings);
        scene=0;
        ShowKey();
    }

    private static readonly Dictionary<int,string> token=new(){
        [8]="backspace",[9]="tab",[13]="enter",[27]="escape",[32]="space",[33]="pageup",[34]="pagedown",
        [35]="end",[36]="home",[37]="left",[38]="up",[39]="right",[40]="down",[45]="insert",[46]="delete",
        [91]="lwin",[92]="rwin",[160]="lshift",[161]="rshift",[162]="lctrl",[163]="rctrl",[164]="lalt",[165]="ralt",
        [19]="pause",[20]="caps_lock",[44]="print_screen",[93]="apps",[144]="num_lock",[145]="scroll_lock",
        [166]="browser_back",[167]="browser_forward",[173]="volume_mute",[174]="volume_down",[175]="volume_up",
        [176]="media_next",[177]="media_previous",[178]="media_stop",[179]="media_play_pause",
        [186]="semicolon",[187]="equals",[188]="comma",[189]="minus",[190]="period",[191]="slash",[192]="backtick",
        [219]="left_bracket",[220]="backslash",[221]="right_bracket",[222]="quote",
        [106]="numpad_multiply",[107]="numpad_add",[109]="numpad_subtract",[110]="numpad_decimal",[111]="numpad_divide"
    };
    private static readonly string[] mods={"ctrl","shift","alt","win","lctrl","rctrl","lshift","rshift","lalt","ralt","lwin","rwin"};
    private async void EditVoiceKey(object sender,RoutedEventArgs e)=>await Edit(-1);
    private async System.Threading.Tasks.Task Edit(int g)
    {
        bool voice=g<0;
        var old=voice?null:Binding(SelectedMap,SelectedId,g)??Binding(bindings,SelectedId,g);
        var input=new TextBox{Text=voice?config["hotkey"]!.ToString():Combo(old),PlaceholderText="例如 ctrl+shift+tab",Header="组合键"};
        var record=new Button();Symbol(record,"\uE7C8","录制快捷键");
        var preview=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var special=new ComboBox{PlaceholderText="添加特殊键或媒体键",HorizontalAlignment=HorizontalAlignment.Stretch};
        var extras=token.Values.Concat(Enumerable.Range(1,24).Select(i=>"f"+i)).Concat(Enumerable.Range(0,10).Select(i=>"numpad"+i)).ToArray();
        special.ItemsSource=extras.Select(x=>Label(x)+"  ·  "+x).ToArray();
        special.SelectionChanged+=(_,_)=>{
            if(special.SelectedIndex<0)return;
            string add=extras[special.SelectedIndex];
            var modifiers=input.Text.ToLowerInvariant().Split('+',StringSplitOptions.TrimEntries).Where(x=>mods.Contains(x));
            input.Text=string.Join("+",modifiers.Append(add).Distinct());
            special.SelectedIndex=-1;
        };
        var box=new StackPanel{Spacing=10,Children={input,record,special,preview,new TextBlock{Text="系统快捷键请手动输入。",Style=(Style)Root.Resources["Small"]}}};
        var d=new ContentDialog{XamlRoot=Root.XamlRoot,Title=voice?"语音快捷键":$"{layout[selected].name} · {new[]{"单击","双击","长按"}[g]}",
            Content=new StackPanel{Spacing=12,MinWidth=280,Children={box}},PrimaryButtonText="保存",CloseButtonText="取消"};
        string[] keys=Array.Empty<string>();
        bool recording=false;
        var pressed=new List<string>();
        void Validate(){
            keys=input.Text.ToLowerInvariant().Split('+',StringSplitOptions.TrimEntries);
            bool valid=keys.All(x=>mods.Contains(x)||token.ContainsValue(x)||(x.Length==1&&char.IsAsciiLetterOrDigit(x[0]))||
                (x.StartsWith("f")&&int.TryParse(x[1..],out int n)&&n>=1&&n<=24&&x=="f"+n||x.Length==7&&x.StartsWith("numpad")&&char.IsAsciiDigit(x[6])||x.Length==5&&x.StartsWith("vk_")&&byte.TryParse(x[3..],System.Globalization.NumberStyles.HexNumber,null,out byte code)&&code is >0 and <255))&&
                keys.Length<=8&&keys.Count(x=>!mods.Contains(x))<=1&&keys.Distinct().Count()==keys.Length&&
                !keys.Any(x=>x.Length>1&&mods.Contains(x)&&keys.Contains(x[1..]));
            preview.Text=valid?Label(string.Join("+",keys)):"仅支持一个非修饰键";
            d.IsPrimaryButtonEnabled=valid&&!recording;
        }
        void Finish(){
            recording=false;
            Symbol(record,"\uE7C8","录制快捷键");
            Validate();
        }

        input.TextChanged+=(_,_)=>Validate();
        record.Click+=(_,_)=>{
            if(recording){Finish();return;}
            pressed.Clear();recording=true;record.Focus(FocusState.Programmatic);
            record.Content="请按下组合键…";
            Validate();
        };
        record.LostFocus+=(_,_)=>Finish();
        record.PreviewKeyDown+=(_,e)=>{
            if(!recording)return;
            e.Handled=true;
            int code=(int)e.OriginalKey;
            string? k=code switch{
                16=>e.KeyStatus.ScanCode==54?"rshift":"lshift",17=>e.KeyStatus.IsExtendedKey?"rctrl":"lctrl",
                18=>e.KeyStatus.IsExtendedKey?"ralt":"lalt",>=48 and <=57 or >=65 and <=90=>char.ToLowerInvariant((char)code).ToString(),
                >=96 and <=105=>"numpad"+(code-96),>=112 and <=135=>"f"+(code-111),_=>token.GetValueOrDefault(code)
            };
            if(k==null){input.Text="";Finish();return;}
            if(!pressed.Contains(k))pressed.Add(k);
            input.Text=string.Join("+",pressed);
        };
        record.PreviewKeyUp+=(_,e)=>{if(recording&&pressed.Count>0){e.Handled=true;Finish();}};
        Validate();
        if(await d.ShowAsync()!=ContentDialogResult.Primary)return;
        keys=keys.OrderBy(x=>!mods.Contains(x)).ToArray();
        if(voice){config["hotkey"]=string.Join("+",keys);SaveVoice();return;}
        SaveAction("key_combo",keys);
    }
}

using CommunityToolkit.WinUI.Controls;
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
    private string activeScheme="";
    private JsonObject Snapshot()=>new(){["keys"]=bindings.DeepClone(),["profiles"]=profiles.DeepClone()};
    private int Opt(string key,int initial)=>activitySettings[key]?.GetValue<int>()??initial;
    private bool Flag(string key,bool initial=true)=>activitySettings[key]?.GetValue<bool>()??initial;
    private void PreviewOverlay(object sender,RoutedEventArgs e)=>ShowActivityOverlay(new JsonObject{
        ["button"]="home",["gesture"]="single_click",["profile"]="cursor",
        ["action"]=new JsonObject{["kind"]="key_combo",["keys"]=new JsonArray("ctrl","k")},["result"]="预览"});
    private void BuildDesign(){
        DesignPage.Children.Clear();
        void Group(string title,int margin=18){
            var text=Copy(title,14,true);text.Margin=new Thickness(2,margin,0,6);
            DesignPage.Children.Add(text);
        }
        Group("配置方案",4);
        var options=Columns(8,1,0,0);options.Width=320;
        var select=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch,PlaceholderText="选择按键方案"};
        var storePath=Path.Combine(Folder,"schemes.json");
        JsonObject saved=File.Exists(storePath)?Read(storePath):new();
        var sets=new Dictionary<string,JsonObject>();
        foreach(var preset in new[]{("导航方案","navigation.json"),("基础方案","base.json")}){
            var snap=Snapshot();snap["keys"]=Read(Path.Combine(Presets,preset.Item2));
            sets.Add(preset.Item1,snap);
        }
        foreach(var entry in saved)sets.Add(entry.Key,entry.Value!.AsObject());
        string undo=Path.Combine(Folder,"undo-scheme.json");
        if(File.Exists(undo))sets.Add("切换前的方案",Read(undo));
        foreach(var key in sets.Keys)select.Items.Add(key);
        var current=Snapshot();
        activeScheme=sets.FirstOrDefault(x=>JsonNode.DeepEquals(x.Value,current)).Key??"当前自定义";
        if(sets.ContainsKey(activeScheme))select.SelectedItem=activeScheme;
        var apply=new Button{IsEnabled=false};Symbol(apply,"\uE73E","应用所选方案");
        var save=new Button();Symbol(save,"\uE792","另存为新方案");
        select.SelectionChanged+=(_,_)=>apply.IsEnabled=select.SelectedItem is string name&&name!=activeScheme;
        apply.Click+=(_,_)=>{
            string name=(string)select.SelectedItem;
            var next=sets[name];
            Write("undo-scheme.json",Snapshot());
            bindings=next["keys"]!.AsObject();
            profiles=next["profiles"]!.AsObject();
            Write("key_bindings.json",bindings);
            Write("app_profiles.json",profiles);
            scene=0;gesture=0;BuildScenes();BuildDesign();
        };
        save.Click+=async (_,_)=>{
            var field=new TextBox{Header="方案名称",MaxLength=32};
            var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title="保存当前按键方案",Content=field,
                PrimaryButtonText="保存",CloseButtonText="取消",IsPrimaryButtonEnabled=false};
            field.TextChanged+=(_,_)=>{
                string name=field.Text.Trim();
                dialog.IsPrimaryButtonEnabled=name.Length>0&&!sets.Keys.Contains(name,StringComparer.OrdinalIgnoreCase)&&name!="当前自定义"&&name!="切换前的方案";
            };
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
            saved[field.Text.Trim()]=Snapshot();
            Write("schemes.json",saved);BuildDesign();
        };
        Put(options,0,select);Put(options,1,apply);Put(options,2,save);
        DesignPage.Children.Add(new SettingsCard{Header="按键方案",HeaderIcon=Icon("\uE8B7",20),
            Description=sets.ContainsKey(activeScheme)?null!:"自定义",Content=options});
        Group("键帽样式");
        var styles=Columns(8,1,1,1,1,1,1);
        string[] names={"立体","描边","极简","复古","胶囊","终端"};
        void HighlightStyle(){
            for(int i=0;i<styles.Children.Count;i++){
                var b=(Button)styles.Children[i];
                bool on=i==capStyle;
                if(on){b.BorderBrush=Paint(Accent);b.Background=Paint(Accent,25);}
                else {b.ClearValue(Control.BorderBrushProperty);b.ClearValue(Control.BackgroundProperty);}
                AutomationProperties.SetName(b,names[i]+(on?"，已选择":""));
            }
        }
        for(int i=0;i<names.Length;i++){
            int option=i;
            var sample=Caps("ctrl+k",i);
            sample.HorizontalAlignment=HorizontalAlignment.Center;
            sample.Height=38;
            var label=Copy(names[i],13,true);label.HorizontalAlignment=HorizontalAlignment.Center;
            var b=new Button{HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                CornerRadius=new CornerRadius(9),Height=102,BorderThickness=new Thickness(1.5),Padding=new Thickness(5),
                Content=new StackPanel{Spacing=9,Children={sample,label}}};
            b.Click+=(_,_)=>{
                capStyle=option;
                activitySettings["style"]=option;SaveActivitySettings();
                UpdateVoice();HighlightStyle();Reveal(sample,true);
            };
            Put(styles,i,b);
        }
        HighlightStyle();
        DesignPage.Children.Add(styles);
        Group("屏幕提示");
        ToggleSwitch Switch(string title,string key,bool initial=true){
            var toggle=new ToggleSwitch{IsOn=Flag(key,initial)};
            AutomationProperties.SetName(toggle,title);
            toggle.Toggled+=(_,_)=>{activitySettings[key]=toggle.IsOn;SaveActivitySettings();};
            return toggle;
        }
        var enabled=Switch("显示按键提示","enabled",false);
        var filter=new ComboBox{Width=152,ItemsSource=new[]{"全部按键","仅组合键","仅异常","仅已执行"},SelectedIndex=Opt("filter",0),IsEnabled=enabled.IsOn};
        AutomationProperties.SetName(filter,"显示条件");
        filter.SelectionChanged+=(_,_)=>{if(filter.SelectedIndex>=0){activitySettings["filter"]=filter.SelectedIndex;SaveActivitySettings();}};
        enabled.Toggled+=(_,_)=>filter.IsEnabled=enabled.IsOn;
        DesignPage.Children.Add(new SettingsCard{Header="显示按键提示",HeaderIcon=Icon("\uE7F4",20),
            Content=new StackPanel{Orientation=Orientation.Horizontal,Spacing=16,Children={filter,enabled}}});
        SettingsExpander Section(string title,string glyph){
            var section=new SettingsExpander{Header=title,HeaderIcon=Icon(glyph,20)};
            DesignPage.Children.Add(section);
            return section;
        }
        void Choice(SettingsExpander parent,string title,string key,int initial,params string[] choices){
            var pick=new ComboBox{Width=190,ItemsSource=choices,SelectedIndex=Opt(key,initial)};
            AutomationProperties.SetName(pick,title);
            pick.SelectionChanged+=(_,_)=>{if(pick.SelectedIndex>=0){activitySettings[key]=pick.SelectedIndex;SaveActivitySettings();}};
            parent.Items.Add(new SettingsCard{Header=title,Content=pick});
        }
        void Range(SettingsExpander parent,string title,string key,int initial,int min,int max,string unit,int multiple=1){
            var control=Columns(12,1,-64);control.Width=320;
            var slider=new Slider{Minimum=min,Maximum=max,StepFrequency=1,SmallChange=1,Value=Opt(key,initial)/multiple};
            AutomationProperties.SetName(slider,title);
            var value=Copy(slider.Value+unit);value.HorizontalAlignment=HorizontalAlignment.Right;
            slider.ValueChanged+=(_,e)=>{
                value.Text=e.NewValue+unit;
                activitySettings[key]=(int)e.NewValue*multiple;SaveActivitySettings();
            };
            Put(control,0,slider);Put(control,1,value);
            parent.Items.Add(new SettingsCard{Header=title,Content=control});
        }
        var position=Section("位置与动画","\uE7F8");
        Choice(position,"屏幕位置","placement",0,"底部居中","左下角","右下角","顶部居中");
        Choice(position,"过渡动画","motion",2,"无","淡入淡出","上浮回落");
        Range(position,"停留时间","duration_ms",2000,1,8," 秒",1000);
        var size=Section("尺寸与配色","\uE790");
        Range(size,"缩放","scale",100,75,150,"%");
        Range(size,"不透明度","opacity",94,35,100,"%");
        Range(size,"外框粗细","border",1,0,4," px");
        Range(size,"键帽圆角","rounding",7,0,14," px");
        size.Items.Add(new SettingsCard{Header="键帽阴影",Content=Switch("键帽阴影","shadow")});
        Choice(size,"修饰键颜色","modifier_tone",0,"系统强调色","蓝色","绿色","琥珀色");
        size.Items.Add(new SettingsCard{Header="高对比度",Content=Switch("高对比度","contrast",false)});
        var contents=Section("显示内容","\uE8FD");
        foreach(var (title,key) in new[]{("遥控器","remote"),("按键与手势","show_button"),("绑定动作","show_action"),("修饰键","modifiers"),("应用名称","show_app"),("最近两次按键","trail")})
            contents.Items.Add(new SettingsCard{Header=title,Content=Switch(title,key,key!="trail")});
    }
}

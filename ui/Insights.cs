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
    private int period=7;
    private readonly StackPanel insights=new(){Spacing=14};
    private readonly List<Button> periods=new();
    private readonly TextBlock interval=new(){VerticalAlignment=VerticalAlignment.Center,Opacity=.72,FontSize=13};
    private void InitInsights(){
        var box=Columns(8,1,0);
        var group=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        foreach(var (days,name) in new[]{(1,"今天"),(7,"近 7 天"),(30,"近 30 天"),(0,"全部")}){
            var b=new Button{Content=name,Tag=days,Padding=new Thickness(14,6,14,6),CornerRadius=new CornerRadius(9)};
            b.Click+=(_,_)=>{period=days;activityLimit=30;RefreshActivity();};
            periods.Add(b);group.Children.Add(b);
        }
        Put(box,0,interval);Put(box,1,group);
        ActivityPage.Children.Add(box);ActivityPage.Children.Add(insights);
    }
    private void ShowInsights(List<JsonObject> all){
        insights.Children.Clear();
        foreach(var b in periods)Indicate(b,(int)b.Tag==period);
        static DateTime Stamp(JsonObject item)=>DateTimeOffset.FromUnixTimeMilliseconds(Timestamp(item)).LocalDateTime;
        var data=all.Where(e=>Outcome(e)!=4).ToList();
        var bad=data.Where(e=>Outcome(e) is 2 or 3).ToList();
        var dates=data.Select(e=>Stamp(e).Date).Distinct().Order().ToList();
        var end=DateTime.Today;
        var start=period==0?(dates.Count==0?end:dates.First()):end.AddDays(1-period);
        interval.Text=$"{start:MM/dd}  –  {end:MM/dd}    ·    有记录 {dates.Count} 天";
        Describe(interval,$"按本机保存的记录统计，排除 {all.Count-data.Count} 条测试与预览。");
        var metrics=Columns(12,1,1,1,1);
        bool zoom=data.Count>1&&dates.Count==1&&(Stamp(data[0])-Stamp(data[^1])).TotalMinutes<60;
        var origin=zoom?Stamp(data[^1]).AddSeconds(-Stamp(data[^1]).Second).AddMilliseconds(-Stamp(data[^1]).Millisecond):start;
        int minutes=zoom?(int)(Stamp(data[0])-origin).TotalMinutes+1:0;
        int buckets=zoom?Math.Clamp(((minutes+3)/4)*4,12,60):24;
        int bins=zoom?buckets:period==1?24:Math.Min(30,(end-start).Days+1);
        int Bin(JsonObject item)=>zoom?(int)(Stamp(item)-origin).TotalMinutes:period==1?Stamp(item).Hour:(Stamp(item).Date-start).Days*bins/((end-start).Days+1);
        void Metric(int i,string label,string glyph,Color color,List<JsonObject> subset,bool unique=false){
            var head=Columns(6,1,0);
            Put(head,0,Copy(label,13,true,.72));Put(head,1,Badge(glyph,color,27));
            var trace=new Polyline{Stroke=Paint(color),StrokeThickness=2,StrokeLineJoin=PenLineJoin.Round};
            var fill=new Polygon{Fill=Paint(color,22)};
            var plot=new Canvas{Height=27};
            plot.Children.Add(fill);plot.Children.Add(trace);
            int Count(IEnumerable<JsonObject> items)=>unique?items.Select(UsageKey).Distinct().Count():items.Count();
            var groups=subset.GroupBy(Bin).ToDictionary(g=>g.Key,g=>Count(g));
            var numbers=Enumerable.Range(0,bins).Select(n=>groups.GetValueOrDefault(n)).ToArray();
            var peak=Math.Max(1,numbers.Max());
            plot.SizeChanged+=(_,args)=>{
                trace.Points.Clear();fill.Points.Clear();fill.Points.Add(new(0,27));
                for(int j=0;j<Math.Max(2,numbers.Length);j++){
                    var point=new Windows.Foundation.Point(j*args.NewSize.Width/Math.Max(1,numbers.Length-1),25-22*numbers[Math.Min(j,numbers.Length-1)]/(double)peak);
                    trace.Points.Add(point);fill.Points.Add(point);
                }
                fill.Points.Add(new(args.NewSize.Width,27));
            };
            var number=Copy(Count(subset).ToString("N0"),29,true);
            var metric=Surface(new StackPanel{Spacing=4,Children={head,number,plot}},14);
            Describe(metric,label+"  ·  "+(zoom?"分分钟统计":period==1?"分小时统计":"按日期统计")+"  ·  "+string.Join(" / ",numbers));
            Put(metrics,i,metric);
        }
        Metric(0,"按键次数","\uE765",Blue,data);
        Metric(1,"语音触发","\uE720",Good,data.Where(x=>UsageKey(x)=="mic").ToList());
        Metric(2,"使用键数","\uE8A9",Dark?Color.FromArgb(255,231,162,211):Color.FromArgb(255,167,64,124),data,true);
        Metric(3,"异常事件","\uE7BA",Caution,bad);
        insights.Children.Add(metrics);

        var charts=Columns(14,1.4,1);
        var chart=new StackPanel{Spacing=9};
        string Mark(int i)=>zoom?origin.AddMinutes(i).ToString("HH:mm"):$"{i:00}:00";
        var hourCounts=Enumerable.Range(0,buckets).Select(i=>data.Count(e=>(zoom?Bin(e):Stamp(e).Hour)==i)).ToArray();
        int high=hourCounts.Max();
        var chartTitle=Columns(6,1,0);
        Put(chartTitle,0,Copy(zoom?$"{origin:MM/dd}  ·  分钟分布":"活跃时段",17,true));
        Put(chartTitle,1,Copy(high==0?"暂无活动":$"高峰 {Mark(Array.IndexOf(hourCounts,high))}  ·  {high} 次",12,false,.7));
        chart.Children.Add(chartTitle);
        var strip=Columns(4,Enumerable.Repeat(1d,buckets).ToArray());
        for(int i=0;i<buckets;i++){
            var track=new Grid{Height=120};
            track.Children.Add(new Border{Background=Paint(Ink,11),CornerRadius=new CornerRadius(5)});
            if(hourCounts[i]>0)track.Children.Add(new Border{Background=Paint(Blue),CornerRadius=new CornerRadius(5),
                VerticalAlignment=VerticalAlignment.Bottom,Height=Math.Max(4,120.0*hourCounts[i]/high)});
            Describe(track,$"{Mark(i)}  ·  {hourCounts[i]} 次");
            Put(strip,i,track);
        }
        chart.Children.Add(strip);
        var labels=Columns(0,1,1,1,1,0);
        for(int i=0;i<=4;i++)Put(labels,i,Copy(Mark(i*buckets/4),11,false,.6));
        chart.Children.Add(labels);
        Put(charts,0,Surface(chart,18));
        var rank=new StackPanel{Spacing=9};
        rank.Children.Add(Copy("常用按键",17,true));
        var tops=data.GroupBy(UsageKey).OrderByDescending(x=>x.Count()).Take(5).ToList();
        if(tops.Count==0)rank.Children.Add(Copy("此时段没有按键记录",13,false,.6));
        foreach(var group in tops){
            var row=Columns(10,-28,1,-32);
            Put(row,0,KeyIcon(group.Key,16));
            var bar=Columns(0,group.Count(),tops[0].Count()-group.Count());
            var rail=new Grid{VerticalAlignment=VerticalAlignment.Center,Height=7};
            rail.Children.Add(new Border{Background=Paint(Ink,16),CornerRadius=new CornerRadius(4)});
            Put(bar,0,new Border{Background=Paint(Good),CornerRadius=new CornerRadius(4)});
            rail.Children.Add(bar);
            Put(row,1,rail);
            var n=Copy(group.Count().ToString(),14,true);n.HorizontalAlignment=HorizontalAlignment.Right;
            Put(row,2,n);
            Describe(row,ButtonText(group.Key)+"  ·  "+group.Count()+" 次");
            rank.Children.Add(row);
        }
        Put(charts,1,Surface(rank,18));insights.Children.Add(charts);
        var alerts=Columns(12,0,1,0);
        Put(alerts,0,Badge(bad.Count>0?"\uE7BA":"\uE9D9",bad.Count>0?Caution:Good));
        string labelText=bad.Count>0?$"{bad.Count} 次异常  ·  "+Advice(bad[0]):data.Count==0?"没有可分析的按键活动":"未发现按键执行异常";
        var detail=new StackPanel{Spacing=2};
        detail.Children.Add(Copy(labelText,14,true));
        detail.Children.Add(Copy($"未执行 {data.Count(x=>Outcome(x)==1)} 次  ·  已排除 {all.Count-data.Count} 条测试与预览",12,false,.65));
        Put(alerts,1,detail);
        var inspect=new Button{Padding=new Thickness(9,7,9,7)};Symbol(inspect,"\uE71C","筛选异常记录");
        inspect.Click+=(_,_)=>{activitySearch!.Text="";activityFilter!.SelectedIndex=2;activityFilter.StartBringIntoView();};
        Put(alerts,2,inspect);
        insights.Children.Add(Surface(alerts,13));
    }
}

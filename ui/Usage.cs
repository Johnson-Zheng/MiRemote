using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace MiRemote;

public sealed partial class MainWindow
{
    // 0 = normal, 1 = intentionally skipped, 2 = failure,
    // 3 = warning, 4 = test/preview, 5 = unknown.
    private static int Outcome(JsonObject e)
    {
        string old = ItemText(e, "outcome");
        string text = ItemText(e, "result");
        if (old == "preview" || text.Contains("检测模式", StringComparison.Ordinal)) return 4;
        if (text.Contains("F5抑制注册失败", StringComparison.Ordinal)) return 3;
        if (old == "invalid" || text.StartsWith("打开应用失败", StringComparison.Ordinal)
            || text.StartsWith("快捷键仅发送", StringComparison.Ordinal)
            || text == "快捷键或动作不受支持" || text == "快捷键格式无效"
            || text == "找不到已支持的应用") return 2;
        if (old == "blocked" || old == "cancelled" || text == "映射关闭，未执行"
            || text == "未配置动作" || text == "前台窗口已变化，未执行"
            || text == "设置已变化，未执行") return 1;
        if (old == "applied" || old == "native" || old == "voice"
            || text == "使用系统原生按键" || text == "已发送快捷键" || text == "已请求打开应用"
            || text.StartsWith("语音由蓝牙处理", StringComparison.Ordinal)) return 0;
        return 5;
    }

    private static string Advice(JsonObject e)
    {
        string text = ItemText(e, "result");
        if (text.Contains("F5抑制注册失败", StringComparison.Ordinal))
            return "F5 热键可能被其他程序占用，关闭冲突程序后重试。";
        if (text == "找不到已支持的应用" || text.StartsWith("打开应用失败", StringComparison.Ordinal))
            return "检查应用是否已安装及其启动入口。";
        if (text.StartsWith("快捷键仅发送", StringComparison.Ordinal))
            return "检查目标窗口权限后重试，并确认修饰键已释放。";
        if (ItemText(e, "outcome") == "invalid" || text == "快捷键格式无效" || text == "快捷键或动作不受支持")
            return "检查按键映射和快捷键格式。";
        return "";
    }

    private static string UsageKey(JsonObject e)
    {
        string key = ItemText(e, "button");
        return string.IsNullOrWhiteSpace(key) ? ItemText(e, "button_id") : key;
    }

    private static string UsageGesture(JsonObject e)
    {
        string gesture = ItemText(e, "gesture");
        return string.IsNullOrWhiteSpace(gesture) ? ItemText(e, "trigger") : gesture;
    }

    private List<JsonObject> History(int days)
    {
        if (days != 0 && days != 1 && days != 7 && days != 30) return new();
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long start = days == 0 ? 1 : new DateTimeOffset(DateTime.Today.AddDays(1 - days)).ToUnixTimeMilliseconds();
        return activityItems.Where(e => { long t = Timestamp(e); return t >= start && t <= now; })
            .OrderByDescending(Timestamp).ToList();
    }
}

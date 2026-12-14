using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

// Read only this launch's log. LARP's initial queue is not a fixed total:
// new variants may be added while the title is loading.
internal sealed class PipelineProgress
{
    long offset;
    string fragment = "";
    TimeSpan? lastReport;
    int? lastCount;
    string message = "";
    bool menuReady;
    public bool Ready { get; private set; }
    public string Text { get; private set; } = "";

    internal void Poll(string path, TimeSpan elapsed = default)
    {
        if (Ready) return;
        LocalFiles.NoLinks(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = file.Length;
        if (offset == size) { UpdateText(elapsed); return; }
        if (size < offset || size - offset > 512 * 1024)
        {
            offset = Math.Max(0, size - 512 * 1024);
            fragment = message = "";
            lastCount = null;
            lastReport = null;
            menuReady = false;
        }
        file.Position = offset;
        var bytes = new byte[size - offset];
        file.ReadExactly(bytes);
        offset = size;
        var lines = (fragment + Encoding.UTF8.GetString(bytes)).Split('\n');
        fragment = lines[^1].Length <= 8192 ? lines[^1] : "";
        for (int i = 0; i < lines.Length - 1; i++)
        {
            var line = lines[i];
            if (line.Contains('\x1b')) line = Regex.Replace(line, @"\x1b\[[0-9;]*m", "");
            // An initial run queues another batch after the player continues
            // from the menu. Both markers may arrive in a single log read.
            if (line.Contains("larp_gpu::pipeline::make: pipelines: the title's render phases are built"))
            {
                Ready = true;
                Text = "场景图形管线已就绪。";
                return;
            }
            if (line.Contains("larp_gpu::pipeline::make: pipelines: every queued one is made, the title gets its input"))
            {
                menuReady = true;
                lastCount = null;
                lastReport = elapsed;
                message = "";
                continue;
            }
            if (line.Contains("larp_gpu::pipeline::make:") && line.Contains(" queued=") &&
                int.TryParse(Regex.Match(line, @" queued=([0-9]{1,9})\b").Groups[1].Value, out int queued) && queued > 0)
            {
                lastReport = elapsed;
                lastCount = null;
                message = $"{QueueName}已排队 {queued:N0} 条";
            }
            if (line.Contains("larp_gpu::host:") && line.Contains(" being made)") &&
                int.TryParse(Regex.Match(line, @"\(([0-9]{1,9}) being made\)").Groups[1].Value, out int count))
            {
                if (count == 0 && message.Length == 0) continue;
                lastReport = elapsed;
                message = count == 0 ? $"{QueueName}队列暂时为空" : $"{QueueName}待处理 {count:N0} 条";
                if (count > 0 && lastCount is int previous && count != previous)
                    message += count < previous ? $"（比上次少 {previous-count:N0} 条）" : $"（比上次多 {count-previous:N0} 条）";
                lastCount = count;
            }
        }
        UpdateText(elapsed);
    }

    string QueueName => menuReady ? "场景图形管线" : "图形管线";

    void UpdateText(TimeSpan elapsed)
    {
        if (lastReport is not { } reported) { Text = ""; return; }
        if (menuReady && message.Length == 0)
        {
            // The player can stay at the menu indefinitely without a stall.
            Text = elapsed - reported < TimeSpan.FromSeconds(8)
                ? "菜单已可接收输入。首次进入场景时可能还需编译图形管线。" : "";
            return;
        }
        // The engine usually reports every five seconds. A silent log cannot
        // distinguish a lengthy compile from a stall or an explicit log filter.
        if (elapsed - reported >= TimeSpan.FromSeconds(45))
        {
            Text = $"上次报告{message}。超过 45 秒未收到新进度，可打开运行日志查看。";
            return;
        }
        var duration = elapsed.TotalMinutes >= 1 ? $"启动已用 {(int)elapsed.TotalMinutes} 分钟 · " : "";
        string note = lastCount != 0 ? "。编译期间按键可能暂时无响应。" :
            menuReady ? "，等待引擎确认场景管线已就绪。" : "，等待引擎确认可以接收输入。";
        Text = duration + message + note;
    }
}

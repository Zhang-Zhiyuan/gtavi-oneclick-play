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
            var line = lines[i].Replace("tequila_gpu::", "larp_gpu::", StringComparison.Ordinal)
                .Replace("xbox_gpu::", "larp_gpu::", StringComparison.Ordinal)
                .Replace("clancy_gpu::", "larp_gpu::", StringComparison.Ordinal);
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

// During shader compilation several engines can leave "Americas" in
// the window title for minutes. Read only new data from this worker's log.
// The host rate is the base rate, never the number of generated frames.
internal sealed class HostFrameLog(string path)
{
    static readonly Regex Sample = new(
        @"\b(?:larp|tequila|xbox|clancy)_gpu::host:\s+([0-9]+(?:\.[0-9]+)?) fps, ([0-9]+(?:\.[0-9]+)?) ms/frame(?: .*?)?, ([0-9]+) draws/frame(?:;|\r?$)",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    long position, nextRead, expires;
    string fragment = "";
    string? rate;

    internal string? Read() => Read(Environment.TickCount64);
    internal string? Read(long now)
    {
        if (now < nextRead) return now < expires ? rate : null;
        nextRead = now + 1000;
        try
        {
            LocalFiles.NoLinks(path);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long size = file.Length;
            if (size < position || size - position > 65536)
            {
                position = Math.Max(0, size - 65536);
                fragment = "";
                rate = null;
            }
            if (size > position)
            {
                file.Position = position;
                var bytes = new byte[size - position];
                file.ReadExactly(bytes);
                position = size;
                var lines = (fragment + Encoding.UTF8.GetString(bytes)).Split('\n');
                fragment = lines[^1].Length <= 4096 ? lines[^1] : "";
                for (int i = lines.Length - 2; i >= 0; --i)
                {
                    string line = lines[i];
                    if (!line.Contains(" draws/frame")) continue;
                    if (line.Contains('\x1b')) line = Regex.Replace(line, @"\x1b\[[0-9;]*m", "");
                    var match = Sample.Match(line);
                    if (!match.Success) continue;
                    rate = int.TryParse(match.Groups[3].Value, out var draws) && draws > 0
                        ? $"基础帧率  {match.Groups[1].Value} FPS   {match.Groups[2].Value} ms" : null;
                    expires = now + 12000;
                    break;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            rate = null;
        }
        return now < expires ? rate : null;
    }
}

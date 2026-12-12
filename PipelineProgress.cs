using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

// Read only this launch's log. LARP's initial queue is not a fixed total:
// new variants may be added while the title is loading.
internal sealed class PipelineProgress
{
    long offset;
    string fragment = "";
    public bool Ready { get; private set; }
    public string Text { get; private set; } = "";

    internal void Poll(string path)
    {
        if (Ready) return;
        LocalFiles.NoLinks(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = file.Length;
        if (offset == size) return;
        if (size < offset || size - offset > 512 * 1024)
        {
            offset = Math.Max(0, size - 512 * 1024);
            fragment = Text = "";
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
            if (line.Contains("larp_gpu::pipeline::make: pipelines: every queued one is made, the title gets its input"))
            {
                Ready = true;
                Text = "图形管线已就绪，游戏开始接收输入。";
                return;
            }
            if (line.Contains("larp_gpu::pipeline::make:") && line.Contains(" queued=") &&
                int.TryParse(Regex.Match(line, @" queued=([0-9]{1,9})\b").Groups[1].Value, out int queued) && queued > 0)
                Text = $"正在准备图形管线，已排队 {queued:N0} 条。加载期间按键可能暂时无响应。";
            if (line.Contains("larp_gpu::host:") && line.Contains(" being made)") &&
                int.TryParse(Regex.Match(line, @"\(([0-9]{1,9}) being made\)").Groups[1].Value, out int count))
            {
                if (count > 0) Text = $"引擎上次报告还有 {count:N0} 条图形管线待处理，加载期间按键可能暂时无响应。";
                else if (Text.Length > 0) Text = "图形管线正在收尾，等待游戏确认可以接收输入。";
            }
        }
    }
}

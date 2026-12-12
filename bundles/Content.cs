using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LarpRuntimeBundles;

// Only installation loads this assembly. Identical compressed members share storage.
public static class Content
{
#if LARP_OFFLINE
    public const bool Included = true;
#else
    public const bool Included = false;
#endif
    public static Stream Open(string name) => typeof(Content).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidDataException("启动器缺少内置资源 " + name);

    public static async Task CopyLarp(string asset, long size, Stream output, CancellationToken ct)
    {
        using var index = Open("larp-index.json");
        var files = JsonSerializer.Deserialize<Dictionary<string, int[][]>>(index);
        if (files == null || !files.TryGetValue(asset, out var chunks))
            throw new InvalidDataException("找不到内置完整包 " + asset);
        using var input = Open("larp.bin");
        var buffer = new byte[131072];
        foreach (var range in chunks)
        {
            if (range is not [>= 0, > 0] || range[0] > input.Length - range[1] || range[1] > size)
                throw new InvalidDataException("内置包索引无效。");
            input.Position = range[0];
            size -= range[1];
            for (int left = range[1]; left > 0;)
            {
                ct.ThrowIfCancellationRequested();
                int count = input.Read(buffer, 0, System.Math.Min(left, buffer.Length));
                if (count == 0) throw new EndOfStreamException();
                await output.WriteAsync(buffer, 0, count, ct).ConfigureAwait(false);
                left -= count;
            }
        }
        if (size != 0) throw new InvalidDataException("内置完整包大小异常。");
    }
}

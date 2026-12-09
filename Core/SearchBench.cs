using System.Diagnostics;
using QuickFind.Platform;

namespace QuickFind.Core;

/// <summary>命令行基准：验证紧凑索引的查询延迟、结果正确性与常驻内存。</summary>
public static class SearchBench
{
    public static void RunSynthetic(int count)
    {
        var sw = Stopwatch.StartNew();
        var snap = new IndexSnapshot(count);
        var dirs = new string[Math.Max(1, count / 30)];
        for (int i = 0; i < dirs.Length; i++)
            dirs[i] = $"C:\\Synthetic\\Group{i % 512:D3}\\Project{i % 97:D2}";
        string[] exts = ["", ".pdf", ".docx", ".txt", ".exe", ".png"];
        for (int i = 0; i < count; i++)
        {
            string name = i % 10 == 0
                ? $"文档{i:D7}资料.pdf"
                : $"document_{i:D7}.{(i % 5 == 0 ? "txt" : "pdf")}";
            string py = i % 10 == 0 ? $"wendang{i}" : "";
            string pyf = i % 10 == 0 ? $"wendangziliao{i}" : "";
            snap.Add(name, py, pyf, i % dirs.Length, (ushort)(i % exts.Length), false, i, 0);
        }
        snap.Complete(count);
        snap.Dirs = dirs;
        snap.Exts = exts;
        var searcher = new SearchEngine(snap,
            new System.Collections.Concurrent.ConcurrentDictionary<string, (int, long)>());
        App.LogDiag($"SCALE built={count} in {sw.ElapsedMilliseconds}ms " +
                    $"approx={searcher.ApproxBytes / 1048576}MB " +
                    $"managed={GC.GetTotalMemory(false) / 1048576}MB ws={Environment.WorkingSet / 1048576}MB");

        foreach (var q in new[] { "document_", "0001234", "pdf", "文档", "wendang" })
        {
            var sw2 = Stopwatch.StartNew();
            var r = searcher.Search(q, 100);
            sw2.Stop();
            App.LogDiag($"SCALE q=\"{q}\" {sw2.ElapsedMilliseconds}ms hits={r.Count}");
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        App.LogDiag($"SCALE done managed={GC.GetTotalMemory(false) / 1048576}MB " +
                    $"ws={Environment.WorkingSet / 1048576}MB");
    }

    public static void Run(SearchEngine searcher, bool cold = false)
    {
        string[] queries =
        [
            "a", "pdf", "readme", "chengji", "项目", "doc: report",
            "file: config", "screenshot", "图片", "app: code",
        ];

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        App.LogDiag($"BENCH mem managed={GC.GetTotalMemory(false) / 1048576}MB " +
                    $"ws={Environment.WorkingSet / 1048576}MB approx={searcher.ApproxBytes / 1048576}MB " +
                    $"rows={searcher.Total}");

        if (cold)
        {
            MemoryTrimmer.TrimWorkingSet();
            App.LogDiag($"BENCH cold trim ws={Environment.WorkingSet / 1048576}MB");
        }

        foreach (var q in queries)
        {
            try
            {
                // 预热一次，随后取 3 次中最快值。
                var warm = searcher.Search(q, 100);
                var sw = Stopwatch.StartNew();
                List<SearchHit> best = warm;
                long bestMs = long.MaxValue;
                for (int i = 0; i < 3; i++)
                {
                    sw.Restart();
                    var r = searcher.Search(q, 100);
                    sw.Stop();
                    if (sw.ElapsedMilliseconds < bestMs)
                    {
                        bestMs = sw.ElapsedMilliseconds;
                        best = r;
                    }
                }
                string top = best.Count == 0
                    ? "(无)"
                    : string.Join(" | ", best.Take(3).Select(h => $"{h.Score:0} {h.Path}"));
                App.LogDiag($"BENCH q=\"{q}\" {bestMs}ms hits={best.Count} top={top}");
            }
            catch (Exception ex)
            {
                App.LogDiag($"BENCH q=\"{q}\" FAILED {ex.Message}");
            }
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        App.LogDiag($"BENCH done managed={GC.GetTotalMemory(false) / 1048576}MB " +
                    $"ws={Environment.WorkingSet / 1048576}MB");
    }
}

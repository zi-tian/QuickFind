using System.Collections.Concurrent;

namespace QuickFind.Core;

/// <summary>紧凑索引与搜索语义的快速回归测试，不依赖真实索引库。</summary>
public static class SearchSelfTest
{
    public static void Run()
    {
        var dirs = new List<string>
        {
            "", @"C:\Docs", @"C:\Project\Docs", @"C:\Users\me", @"D:\School",
            @"C:\Program Files\App", @"C:\Downloads",
            @"C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Code",
        };
        string[] exts = ["", ".pdf", ".md", ".xlsx", ".exe", ".txt", ".docx", ".lnk"];
        var snap = new IndexSnapshot(16);

        void Add(string name, string dir, string py, string pyf, string ext, bool isDir = false)
        {
            int dirId = dirs.IndexOf(dir);
            if (dirId < 0) dirId = 0;
            int extId = Array.IndexOf(exts, ext);
            if (extId < 0) extId = 0;
            snap.Add(name, py, pyf, dirId, (ushort)extId, isDir, 1024, DateTime.UtcNow.Ticks);
        }

        Add("报告.pdf", @"C:\Docs", "bg", "baogao", ".pdf");
        Add("README.md", @"C:\Project\Docs", "", "", ".md");
        Add("成绩单.xlsx", @"D:\School", "cjd", "chengjidan", ".xlsx");
        Add("setup.exe", @"C:\Program Files\App", "", "", ".exe");
        Add("notes.txt", @"C:\Downloads", "", "", ".txt");
        Add("2024年度总结.docx", @"C:\Docs", "", "", ".docx");
        Add("文档.docx", @"C:\Docs", "wd", "wendang", ".docx");
        Add("Visual Studio Code.lnk", dirs[^1], "", "", ".lnk");
        Add("Docs", @"C:\Project", "", "", "", true);
        Add("Downloads", @"C:\Users\me", "", "", "", true);
        snap.Complete(snap.Count);
        snap.Dirs = dirs.ToArray();
        snap.Exts = exts;

        var searcher = new SearchEngine(snap,
            new ConcurrentDictionary<string, (int, long)>());

        int failed = 0;
        void Check(string query, string? expectedFirst, int expectedHits = -1,
            string? scope = null, SearchFilter filter = default)
        {
            var hits = searcher.Search(query, 50, scope, filter);
            string first = hits.Count > 0 ? hits[0].Name : "(无)";
            bool ok = (expectedFirst == null || first == expectedFirst)
                      && (expectedHits < 0 || hits.Count == expectedHits);
            if (!ok) failed++;
            App.LogDiag($"SELFTEST {(ok ? "PASS" : "FAIL")} q=\"{query}\" " +
                        $"first=\"{first}\" hits={hits.Count}" +
                        (ok ? "" : $" expected=\"{expectedFirst}\" n={expectedHits}"));
        }

        Check("chengji", "成绩单.xlsx");
        Check("cjd", "成绩单.xlsx");
        Check("文档", "文档.docx");
        Check("wendang", "文档.docx");
        Check("baogao", "报告.pdf");
        Check("downloads", "Downloads", 2); // 目录自身 + notes.txt 仅目录命中
        Check("pdf", "报告.pdf");
        Check("doc: docx", "文档.docx", 2);
        Check("folder: docs", "Docs");
        Check("file: readme", "README.md", 1);
        Check("visual code", "Visual Studio Code.lnk");
        Check("app: code", "Visual Studio Code.lnk");
        Check("readme", "README.md");
        Check("2024", "2024年度总结.docx");
        Check("me", "README.md");

        App.LogDiag(failed == 0 ? "SELFTEST ALL PASS" : $"SELFTEST FAILED {failed}");
    }
}

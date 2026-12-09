using System.Collections.Concurrent;
using System.Text;

namespace QuickFind.Core;

/// <summary>
/// 内存索引检索引擎：直接扫描 UTF-8 字节池，避免为每个条目创建字符串。
/// 只有命中并进入结果集的条目才解码名称/路径，降低大索引的分配压力。
/// </summary>
public sealed class SearchEngine
{
    private readonly IndexSnapshot _s;
    private readonly ConcurrentDictionary<string, (int Hits, long Last)> _usage;
    private readonly ulong[] _dirFilters;

    public SearchEngine(IndexSnapshot snapshot, ConcurrentDictionary<string, (int, long)> usage)
    {
        _s = snapshot;
        _usage = usage;
        _dirFilters = new ulong[snapshot.Dirs.Length];
        for (int i = 0; i < snapshot.Dirs.Length; i++)
            _dirFilters[i] = IndexSnapshot.GramFilter(snapshot.Dirs[i]);
    }

    public int Total => _s.Count;
    public long ApproxBytes => _s.ApproxBytes;

    public List<SearchHit> Search(string query, int limit, string? scope = null,
        SearchFilter filter = default)
    {
        var raw = query.Trim();
        if (raw.Length == 0) return new List<SearchHit>();
        if (limit <= 0) limit = 1;

        bool dirsOnly = false, filesOnly = false;
        HashSet<string>? extFilter = null;
        var terms = new List<string>();
        foreach (var token in raw.ToLowerInvariant().Split(' ',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryReadFilter(token, out var kind, out var rest))
            {
                switch (kind)
                {
                    case "folder": dirsOnly = true; break;
                    case "file": filesOnly = true; break;
                    case "doc": extFilter = FileKindSets.Doc; break;
                    case "pic": extFilter = FileKindSets.Picture; break;
                    case "video": extFilter = FileKindSets.Video; break;
                    case "audio": extFilter = FileKindSets.Audio; break;
                    case "app": extFilter = FileKindSets.App; break;
                }
                if (rest.Length > 0) terms.Add(rest);
                continue;
            }
            terms.Add(token);
        }

        if (terms.Count == 0) return new List<SearchHit>();
        if (filter == default) filter = SearchFilter.None;
        string ql = string.Join(" ", terms);
        string[] termTexts = terms.ToArray();
        byte[] q = Encoding.UTF8.GetBytes(ql);
        byte[][] tokenBytes = new byte[terms.Count][];
        ulong[] tokenMasks = new ulong[terms.Count];
        for (int i = 0; i < terms.Count; i++)
        {
            tokenBytes[i] = Encoding.UTF8.GetBytes(terms[i]);
            tokenMasks[i] = IndexSnapshot.GramMask(terms[i]);
        }
        bool ascii = IsAsciiToken(ql);
        bool scoped = !string.IsNullOrEmpty(scope);

        int count = _s.Count;
        if (count == 0) return new List<SearchHit>();

        int threads = Math.Clamp(Environment.ProcessorCount, 1, 8);
        var bag = new List<SearchHit>(256);
        var gate = new object();
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long nowTicks = DateTime.UtcNow.Ticks;
        // 先按基础分保留 4 倍候选，再对少量候选应用使用频率加成。
        // 这样扫描阶段完全不需要构造路径/名称字符串，短关键词也不会产生几十万次分配。
        int heapLimit = Math.Max(limit * 4, 64);

        Parallel.For(0, threads, t =>
        {
            var heap = new PriorityQueue<int, double>();
            for (int i = t; i < count; i += threads)
            {
                bool isDir = _s.IsDirAt(i);
                if (dirsOnly && !isDir) continue;
                if (filesOnly && isDir) continue;
                string ext = _s.ExtAt(i);
                if (extFilter != null && !extFilter.Contains(ext)) continue;
                if (filter.Kind != ResultKind.All &&
                    !filter.MatchesKind(ext, isDir)) continue;
                if (filter.Time != TimeRange.Any &&
                    !filter.MatchesTime(_s.MtimeAt(i), nowTicks)) continue;
                if (filter.Size != SizeRange.Any &&
                    !filter.MatchesSize(_s.SizeAt(i), isDir)) continue;

                // 盘符过滤放在打分之前：省掉整盘之外条目的字节扫描
                if (scoped)
                {
                    var dir = _s.DirAt(i);
                    bool inScope = dir.StartsWith(scope!, StringComparison.OrdinalIgnoreCase);
                    // 当前文件夹范围以 "\" 结尾，直接位于该文件夹里的文件要按精确目录匹配
                    if (!inScope && scope!.EndsWith('\\'))
                        inScope = dir.Equals(scope[..^1], StringComparison.OrdinalIgnoreCase);
                    if (!inScope) continue;
                }

                if (!PassGramFilter(i, tokenMasks)) continue;

                double sc = Score(i, q.AsSpan(), tokenBytes, termTexts, ql, ascii, now);
                if (sc <= 0) continue;
                if (heap.Count < heapLimit)
                {
                    heap.Enqueue(i, sc);
                }
                else if (heap.TryPeek(out _, out double minScore) && sc > minScore)
                {
                    heap.Dequeue();
                    heap.Enqueue(i, sc);
                }
            }

            var local = new List<SearchHit>(Math.Min(heap.Count, heapLimit));
            while (heap.TryDequeue(out int idx, out double baseScore))
            {
                string path = _s.PathAt(idx);
                double sc = baseScore;
                if (_usage.TryGetValue(path, out var u))
                {
                    sc += Math.Min(u.Hits, 20) * 12;
                    if (now - u.Last < 3 * 86400) sc += 45;
                }
                string ext = _s.ExtAt(idx);
                bool isDir = _s.IsDirAt(idx);
                local.Add(new SearchHit
                {
                    Name = _s.NameAt(idx),
                    Path = path,
                    Pinyin = _s.PinyinAt(idx),
                    Ext = ext,
                    IsDir = isDir,
                    Size = _s.SizeAt(idx),
                    Mtime = _s.MtimeAt(idx),
                    Score = sc,
                });
            }

            if (local.Count > limit)
            {
                local.Sort((a, b) => b.Score.CompareTo(a.Score));
                local.RemoveRange(limit, local.Count - limit);
            }
            lock (gate) bag.AddRange(local);
        });

        bag.Sort((a, b) => b.Score.CompareTo(a.Score));
        return bag.Count > limit ? bag.GetRange(0, limit) : bag;
    }

    /// <summary>支持 Listary 风格的 folder: / file: / doc: / pic: / video: / audio: 过滤器。</summary>
    private static bool TryReadFilter(string token, out string kind, out string rest)
    {
        kind = "";
        rest = "";
        int colon = token.IndexOf(':');
        if (colon <= 0) return false;
        kind = token[..colon];
        if (kind is not ("folder" or "file" or "doc" or "pic" or "video" or "audio" or "app"))
            return false;
        rest = token[(colon + 1)..];
        return true;
    }

    private static bool IsAsciiToken(string s)
    {
        foreach (char c in s)
            if (c > 0x7F) return false;
        return true;
    }

    private double Score(int i, ReadOnlySpan<byte> q, byte[][] tokens, string[] terms,
        string ql, bool ascii, long now)
    {
        ref var e = ref _s.Entries[i];
        ReadOnlySpan<byte> name = _s.NameSpan(i);
        ReadOnlySpan<byte> py = _s.PinyinSpan(i);
        ReadOnlySpan<byte> pyf = _s.PinyinFullSpan(i);
        string ext = _s.ExtAt(i);
        string dir = _s.DirAt(i);
        int nameLen = e.NameCharCount;
        bool isDir = e.IsDir;
        double sc = 0;

        // 查询词恰好是扩展名（如 pdf / docx）时，优先返回该类文件
        if (!isDir && ascii && q.Length >= 2 && ext.Length > 1)
        {
            var extNoDot = ext.AsSpan(1);
            if (AsciiEquals(extNoDot, q)) sc = 1500;
            else if (AsciiStartsWith(extNoDot, q)) sc = 1180;        }

        if (sc > 0)
        {
            // 扩展名命中，直接采用该分数
        }
        else if (name.Length == q.Length &&
                 (ascii ? AsciiEqualsIgnoreCase(name, q) : name.SequenceEqual(q)))
        {
            sc = 1300;
        }
        else if (ascii ? AsciiStartsWithIgnoreCase(name, q) : name.StartsWith(q))
        {
            sc = 1150 - Math.Min(nameLen, 80) * 4;
        }
        else
        {
            int pos = ascii ? AsciiIndexOfIgnoreCase(name, q) : name.IndexOf(q);
            if (pos >= 0)
            {
                byte prev = name[pos - 1];
                bool boundary = prev is (byte)' ' or (byte)'.' or (byte)'_' or (byte)'-'
                    or (byte)'(' or (byte)'[';
                sc = (boundary ? 980 : 830) - Math.Min(pos, 60) * 6;
            }
            else if (tokens.Length > 1 &&
                     (ascii ? AllContains(name, tokens) : AllContainsExact(name, tokens)))
            {
                sc = 640;
            }
            else if (ascii && py.Length > 0 && py.IndexOf(q) >= 0)
            {
                // 拼音首字母命中：让中文文件名在纯字母查询里也能排到前面
                sc = 1180 - Math.Min(nameLen, 50) * 3;
            }
            else if (ascii && pyf.Length > 0 && pyf.IndexOf(q) >= 0)
            {
                // 全拼命中：chengji 也能找到「成绩单」，略低于首字母精确命中
                int fpos = pyf.IndexOf(q);
                double cover = (double)q.Length / pyf.Length;
                sc = (fpos == 0 ? 1160 : 1100 - Math.Min(fpos, 30))
                     - Math.Min(nameLen, 50) * 3 + Math.Round(cover * 120);
            }
            else if (ascii && tokens.Length > 1 && pyf.Length > 0
                     && AllContainsExact(pyf, tokens))
            {
                sc = 700;
            }
            else if (dir.Contains(ql, StringComparison.OrdinalIgnoreCase))
            {
                sc = 390 - Math.Min(dir.Length, 120) * 2;
            }
            else if (tokens.Length > 1 && terms.All(t =>
                         dir.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                sc = 260;
            }
            else
            {
                return 0;
            }
        }

        // 开始菜单里的应用快捷方式优先于普通文件
        if (ext == ".lnk" &&
            dir.Contains("\\Start Menu\\Programs", StringComparison.OrdinalIgnoreCase))
            sc += 160;
        if (isDir) sc -= 8;
        // 最近修改的文件略微加权
        long mt = e.Mtime;
        if (!isDir && mt > 0 &&
            now - mt / TimeSpan.TicksPerSecond < 7 * 86400) sc += 25;
        sc -= (dir.Length + nameLen + 1) * 0.15;
        return sc;
    }

    private bool PassGramFilter(int i, ulong[] tokenMasks)
    {
        ref var e = ref _s.Entries[i];
        ulong bits = e.Filter | _dirFilters[e.DirId];
        foreach (ulong mask in tokenMasks)
        {
            if (mask != 0 && (bits & mask) != mask) return false;
        }
        return true;
    }

    // —— UTF-8 字节扫描：ASCII 部分大小写不敏感，中文按原字节精确匹配 ——

    private static bool AsciiEquals(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (Fold(a[i]) != Fold(b[i])) return false;
        return true;
    }

    private static bool AsciiEquals(ReadOnlySpan<char> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            char c = a[i];
            byte cb = c <= 0x7F ? (byte)c : (byte)0xFF;
            if (Fold(cb) != Fold(b[i])) return false;
        }
        return true;
    }

    private static bool AsciiStartsWith(ReadOnlySpan<char> hay, ReadOnlySpan<byte> needle)
    {
        if (needle.Length > hay.Length) return false;
        for (int i = 0; i < needle.Length; i++)
        {
            char c = hay[i];
            byte cb = c <= 0x7F ? (byte)c : (byte)0xFF;
            if (Fold(cb) != Fold(needle[i])) return false;
        }
        return true;
    }

    private static bool AsciiEqualsIgnoreCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
        => AsciiEquals(a, b);

    private static bool AsciiStartsWith(ReadOnlySpan<byte> hay, ReadOnlySpan<byte> needle)
    {
        if (needle.Length > hay.Length) return false;
        for (int i = 0; i < needle.Length; i++)
            if (Fold(hay[i]) != Fold(needle[i])) return false;
        return true;
    }

    private static bool AsciiStartsWithIgnoreCase(ReadOnlySpan<byte> hay, ReadOnlySpan<byte> needle)
        => AsciiStartsWith(hay, needle);

    private static int AsciiIndexOfIgnoreCase(ReadOnlySpan<byte> hay, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0) return 0;
        if (needle.Length > hay.Length) return -1;
        byte first = Fold(needle[0]);
        int last = hay.Length - needle.Length;
        for (int i = 0; i <= last; i++)
        {
            if (Fold(hay[i]) != first) continue;
            int j = 1;
            while (j < needle.Length && Fold(hay[i + j]) == Fold(needle[j])) j++;
            if (j == needle.Length) return i;
        }
        return -1;
    }

    private static bool AllContains(ReadOnlySpan<byte> hay, byte[][] tokens)
    {
        foreach (var t in tokens)
            if (AsciiIndexOfIgnoreCase(hay, t) < 0) return false;
        return true;
    }

    private static bool AllContainsExact(ReadOnlySpan<byte> hay, byte[][] tokens)
    {
        foreach (var t in tokens)
            if (hay.IndexOf(t) < 0) return false;
        return true;
    }

    private static byte Fold(byte b)
        => (uint)(b - (byte)'A') <= (uint)('Z' - 'A') ? (byte)(b + 32) : b;
}

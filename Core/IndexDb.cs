using System.Collections.Concurrent;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace QuickFind.Core;

/// <summary>
/// 紧凑索引快照：文本统一放进 UTF-8 字节池，记录只保存偏移和固定字段。
/// 相比每条一个 string，避免字符串头和 UTF-16 的额外开销，显著降低大索引常驻内存。
/// </summary>
public sealed class IndexSnapshot
{
    public struct Entry
    {
        public int NameOffset;
        public ushort NameLength;
        public ushort NameCharCount;
        public int PinyinOffset;
        public ushort PinyinLength;
        public int PinyinFullOffset;
        public ushort PinyinFullLength;
        public int DirId;
        public ushort ExtId;
        public bool IsDir;
        public long Size;
        public long Mtime;
        /// <summary>名称/拼音的 2-gram、3-gram 位图，用于查询前快速排除不可能命中的记录。</summary>
        public ulong Filter;
    }

    private byte[] _text;
    private int _textLength;
    private readonly int _capacity;
    private int _count;

    public Entry[] Entries;
    public string[] Dirs = [""];
    public string[] Exts = [""];

    public IndexSnapshot(int capacity = 0)
    {
        _capacity = Math.Max(0, capacity);
        Entries = _capacity == 0 ? [] : new Entry[_capacity];
        _text = new byte[Math.Max(1024, _capacity * 24)];
    }

    public int Count => _count;

    public void Add(string name, string pinyin, string pinyinFull, int dirId, ushort extId,
        bool isDir, long size, long mtime)
    {
        if (_count >= Entries.Length)
        {
            int next = Math.Max(1024, (int)(Entries.Length * 1.5));
            Array.Resize(ref Entries, next);
        }

        int nameOffset = AddText(name, out int nameLength);
        int pyOffset = AddText(pinyin, out int pyLength);
        int pyfOffset = AddText(pinyinFull, out int pyfLength);
        Entries[_count++] = new Entry
        {
            NameOffset = nameOffset,
            NameLength = (ushort)Math.Min(nameLength, ushort.MaxValue),
            NameCharCount = (ushort)Math.Min(name.Length, ushort.MaxValue),
            PinyinOffset = pyOffset,
            PinyinLength = (ushort)Math.Min(pyLength, ushort.MaxValue),
            PinyinFullOffset = pyfOffset,
            PinyinFullLength = (ushort)Math.Min(pyfLength, ushort.MaxValue),
            DirId = dirId,
            ExtId = extId,
            IsDir = isDir,
            Size = size,
            Mtime = mtime,
            Filter = GramFilter(name) | GramFilter(pinyin) | GramFilter(pinyinFull),
        };
    }

    public void Complete(int count)
    {
        _count = Math.Min(count, Entries.Length);
        if (_count < Entries.Length) Array.Resize(ref Entries, _count);
        if (_textLength < _text.Length)
        {
            // 只裁掉明显浪费的尾部容量；不强制复制，避免加载时再占一份完整文本池。
            if (_textLength < _text.Length / 2)
                Array.Resize(ref _text, Math.Max(1024, _textLength * 6 / 5));
        }
    }

    private int AddText(string value, out int length)
    {
        if (string.IsNullOrEmpty(value))
        {
            length = 0;
            return 0;
        }

        int max = Encoding.UTF8.GetMaxByteCount(value.Length);
        int needed = _textLength + max;
        if (needed > _text.Length)
        {
            int next = Math.Max(needed, Math.Max(1024, (int)(_text.Length * 1.6)));
            Array.Resize(ref _text, next);
        }

        int written = Encoding.UTF8.GetBytes(value, _text.AsSpan(_textLength));
        int offset = _textLength;
        _textLength += written;
        length = written;
        return offset;
    }

    public ReadOnlySpan<byte> NameSpan(int i)
    {
        ref var e = ref Entries[i];
        return _text.AsSpan(e.NameOffset, e.NameLength);
    }

    public ReadOnlySpan<byte> PinyinSpan(int i)
    {
        ref var e = ref Entries[i];
        return _text.AsSpan(e.PinyinOffset, e.PinyinLength);
    }

    public ReadOnlySpan<byte> PinyinFullSpan(int i)
    {
        ref var e = ref Entries[i];
        return _text.AsSpan(e.PinyinFullOffset, e.PinyinFullLength);
    }

    public bool IsDirAt(int i) => Entries[i].IsDir;
    public long SizeAt(int i) => Entries[i].Size;
    public long MtimeAt(int i) => Entries[i].Mtime;
    public string DirAt(int i) => Dirs[Entries[i].DirId];
    public string ExtAt(int i) => Exts[Entries[i].ExtId];

    public string NameAt(int i)
        => Encoding.UTF8.GetString(NameSpan(i));

    public string PinyinAt(int i)
        => Encoding.UTF8.GetString(PinyinSpan(i));

    public string PinyinFullAt(int i)
        => Encoding.UTF8.GetString(PinyinFullSpan(i));

    public string PathAt(int i)
    {
        string dir = DirAt(i);
        string name = NameAt(i);
        if (dir.Length == 0) return name;
        return dir[^1] == '\\' ? dir + name : dir + "\\" + name;
    }

    public long ApproxTextBytes => _textLength;

    /// <summary>名称/拼音的 2-gram、3-gram 位图（大小写折叠），空串返回 0。</summary>
    public static ulong GramFilter(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length < 2) return 0;
        ulong bits = 0;
        if (s.Length == 2)
        {
            bits |= 1UL << (int)(Hash2(Fold(s[0]), Fold(s[1])) & 63);
            return bits;
        }
        for (int i = 0; i < s.Length - 1; i++)
            bits |= 1UL << (int)(Hash2(Fold(s[i]), Fold(s[i + 1])) & 63);
        for (int i = 0; i < s.Length - 2; i++)
            bits |= 1UL << (int)(Hash3(Fold(s[i]), Fold(s[i + 1]), Fold(s[i + 2])) & 63);
        return bits;
    }

    /// <summary>查询词的 2/3-gram 位图；单字符查询返回 0，表示不做过滤。</summary>
    public static ulong GramMask(string s)
    {
        if (string.IsNullOrEmpty(s) || s.Length < 2) return 0;
        ulong bits = 0;
        if (s.Length == 2)
        {
            bits |= 1UL << (int)(Hash2(Fold(s[0]), Fold(s[1])) & 63);
            return bits;
        }
        for (int i = 0; i < s.Length - 2; i++)
            bits |= 1UL << (int)(Hash3(Fold(s[i]), Fold(s[i + 1]), Fold(s[i + 2])) & 63);
        return bits;
    }

    private static char Fold(char c)
    {
        if (c < 128) return c >= 'A' && c <= 'Z' ? (char)(c + 32) : c;
        return char.ToLowerInvariant(c);
    }

    private static ulong Hash2(char a, char b)
    {
        ulong h = 1469598103934665603UL;
        h = (h ^ a) * 1099511628211UL;
        h = (h ^ b) * 1099511628211UL;
        return h;
    }

    private static ulong Hash3(char a, char b, char c)
    {
        ulong h = 1469598103934665603UL;
        h = (h ^ a) * 1099511628211UL;
        h = (h ^ b) * 1099511628211UL;
        h = (h ^ c) * 1099511628211UL;
        return h;
    }

    public long ApproxBytes
    {
        get
        {
            long n = (long)Entries.Length * System.Runtime.InteropServices.Marshal.SizeOf<Entry>();
            n += _text.Length;
            foreach (var d in Dirs) n += 24 + (long)d.Length * 2;
            foreach (var e in Exts) n += 24 + (long)e.Length * 2;
            return n;
        }
    }
}

public sealed class SearchHit
{
    public string Name = "";
    public string Path = "";
    public string Pinyin = "";
    public string Ext = "";
    public bool IsDir;
    public long Size;
    public long Mtime;
    public double Score;

    // ---- 应用启动索引专用字段；普通文件命中时保持默认值 ----
    public bool IsApp;
    public bool IsUwp;
    /// <summary>普通应用为 exe 路径；UWP 为 AppUserModelID。</summary>
    public string LaunchTarget = "";
    /// <summary>开始菜单快捷方式路径；用于图标和保留参数启动。</summary>
    public string ShortcutPath = "";
}

/// <summary>SQLite 索引库：持久化 + 增量比对 + 使用频率统计。</summary>
public sealed class IndexDb
{
    /// <summary>库结构版本：3 起目录抽成 dirpaths 表，files 只存 (dirid, name)。</summary>
    public const int SchemaVersion = 3;

    private const string FilesDdl = """
        CREATE TABLE IF NOT EXISTS files(
            id INTEGER PRIMARY KEY,
            dirid INTEGER NOT NULL,
            name TEXT NOT NULL,
            pinyin TEXT,
            pyfull TEXT,
            isdir INTEGER,
            size INTEGER,
            mtime INTEGER,
            ext TEXT);
        CREATE INDEX IF NOT EXISTS idx_files_dir ON files(dirid);
        """;

    private readonly string _connStr;

    public IndexDb(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connStr = $"Data Source={path};Cache=Shared";
        EnsureSchema();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connStr);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA temp_store=MEMORY; "
                        + "PRAGMA journal_size_limit=33554432;";
        cmd.ExecuteNonQuery();
        return c;
    }

    private static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static bool HasColumn(SqliteConnection c, string table, string column)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void EnsureSchema()
    {
        using var c = new SqliteConnection(_connStr);
        c.Open();
        Exec(c, """
            CREATE TABLE IF NOT EXISTS dirpaths(id INTEGER PRIMARY KEY, path TEXT UNIQUE);
            CREATE TABLE IF NOT EXISTS dirs(path TEXT PRIMARY KEY, mtime INTEGER);
            CREATE TABLE IF NOT EXISTS usage(path TEXT PRIMARY KEY, hits INTEGER, last INTEGER);
            CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT);
            """);

        bool hasFiles;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='files'";
            hasFiles = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L) > 0;
        }

        if (!hasFiles)
            Exec(c, FilesDdl);
        else if (!HasColumn(c, "files", "dirid"))
            MigrateToV3(c);
        else
            Exec(c, "CREATE INDEX IF NOT EXISTS idx_files_dir ON files(dirid)");
    }

    /// <summary>老库升级：把每条记录的完整路径拆成「目录表 + 文件名」，并用路径还原文件名大小写。</summary>
    private static void MigrateToV3(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        try
        {
            // 老库可能还没有全拼列
            if (!HasColumn(c, "files", "pyfull")) Exec(c, "ALTER TABLE files ADD COLUMN pyfull TEXT", tx);

            Exec(c, "CREATE TABLE IF NOT EXISTS dirpaths(id INTEGER PRIMARY KEY, path TEXT UNIQUE)", tx);
            Exec(c, "INSERT OR IGNORE INTO dirpaths(path) SELECT DISTINCT dir FROM files WHERE dir IS NOT NULL AND dir <> ''", tx);

            Exec(c, """
                CREATE TABLE files_v3(
                    id INTEGER PRIMARY KEY,
                    dirid INTEGER NOT NULL,
                    name TEXT NOT NULL,
                    pinyin TEXT,
                    pyfull TEXT,
                    isdir INTEGER,
                    size INTEGER,
                    mtime INTEGER,
                    ext TEXT)
                """, tx);

            // substr(path, len(dir)+2) 取回原始大小写的文件名（老库的 name 是小写）
            Exec(c, """
                INSERT INTO files_v3(dirid,name,pinyin,pyfull,isdir,size,mtime,ext)
                SELECT p.id,
                       CASE WHEN length(f.path) > length(f.dir) + 1
                            THEN substr(f.path, length(f.dir) + 2) ELSE f.name END,
                       f.pinyin, f.pyfull, f.isdir, f.size, f.mtime, f.ext
                FROM files f JOIN dirpaths p ON p.path = f.dir
                """, tx);

            Exec(c, "DROP TABLE files", tx);
            Exec(c, "ALTER TABLE files_v3 RENAME TO files", tx);
            Exec(c, "CREATE INDEX IF NOT EXISTS idx_files_dir ON files(dirid)", tx);
            Exec(c, "INSERT OR REPLACE INTO meta(k,v) VALUES('needs_vacuum','1')", tx);
            tx.Commit();
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    public long Count()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM files";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    public void Clear()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM files; DELETE FROM dirs; DELETE FROM dirpaths;";
        cmd.ExecuteNonQuery();
    }

    /// <summary>只清掉某个根目录下的索引，用于 U 盘/移动硬盘换盘后重扫。</summary>
    public void ClearRoot(string root)
    {
        var prefix = root.TrimEnd('\\') + "\\%";
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            DELETE FROM files WHERE dirid IN
                (SELECT id FROM dirpaths WHERE path = $root OR path LIKE $prefix);
            DELETE FROM dirs WHERE path = $root OR path LIKE $prefix;
            DELETE FROM dirpaths WHERE path = $root OR path LIKE $prefix;
            """;
        cmd.Parameters.AddWithValue("$root", root.TrimEnd('\\') + "\\");
        cmd.Parameters.AddWithValue("$prefix", prefix);
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public IndexSnapshot LoadSnapshot()
    {
        using var c = Open();
        long total;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM files";
            total = Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
        }

        if (total == 0) return new IndexSnapshot();

        // 目录 id 映射到紧凑数组下标，文件记录只存 int 下标。
        var dirIndex = new Dictionary<int, int>(4096);
        var dirs = new List<string>(4096) { "" };
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path FROM dirpaths";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                int id = (int)r.GetInt64(0);
                if (!dirIndex.ContainsKey(id))
                {
                    dirIndex[id] = dirs.Count;
                    dirs.Add(r.IsDBNull(1) ? "" : r.GetString(1));
                }
            }
        }

        var extMap = new Dictionary<string, ushort>(256, StringComparer.OrdinalIgnoreCase);
        var exts = new List<string>(256) { "" };
        ushort ExtId(string? ext)
        {
            if (string.IsNullOrEmpty(ext)) return 0;
            if (extMap.TryGetValue(ext, out var id)) return id;
            if (exts.Count >= ushort.MaxValue) return 0;
            id = (ushort)exts.Count;
            extMap[ext] = id;
            exts.Add(ext);
            return id;
        }

        int n = (int)Math.Min(total, int.MaxValue);
        var snap = new IndexSnapshot(n);
        using (var cmd = c.CreateCommand())
        {
            // 按 id 顺序读，减少 SQLite 随机页读取。
            cmd.CommandText = "SELECT dirid,name,pinyin,pyfull,isdir,size,mtime,ext FROM files ORDER BY id";
            using var r = cmd.ExecuteReader();
            int i = 0;
            while (r.Read() && i < n)
            {
                int dirid = r.IsDBNull(0) ? 0 : (int)r.GetInt64(0);
                int dirSeq = dirIndex.TryGetValue(dirid, out var di) ? di : 0;
                string name = r.IsDBNull(1) ? "" : r.GetString(1);
                string py = r.IsDBNull(2) ? "" : r.GetString(2);
                string pyf = r.IsDBNull(3) ? "" : r.GetString(3);
                bool isDir = !r.IsDBNull(4) && r.GetInt64(4) != 0;
                long size = r.IsDBNull(5) ? 0 : r.GetInt64(5);
                long mtime = r.IsDBNull(6) ? 0 : r.GetInt64(6);
                ushort extId = r.IsDBNull(7) ? (ushort)0 : ExtId(r.GetString(7));
                snap.Add(name, py, pyf, dirSeq, extId, isDir, size, mtime);
                i++;
            }
            snap.Complete(i);
        }

        snap.Dirs = dirs.ToArray();
        snap.Exts = exts.ToArray();

        // SQLite 连接池会保留页缓存；加载完成后主动释放，避免索引已紧凑、页缓存却还占着内存。
        try { SqliteConnection.ClearAllPools(); } catch { }
        return snap;
    }

    /// <summary>给老索引补齐全拼字段，返回补齐条数。分页读取 + 分批提交，避免长事务锁库。</summary>
    public long BackfillPinyinFull(Action<int>? progress = null)
    {
        long done = 0;
        long lastId = 0;
        var page = new List<(long Id, string Name)>(4000);
        using var c = Open();
        while (true)
        {
            page.Clear();
            using (var read = c.CreateCommand())
            {
                read.CommandText = "SELECT id, name FROM files WHERE id > $r AND pyfull IS NULL ORDER BY id LIMIT 4000";
                read.Parameters.AddWithValue("$r", lastId);
                using var r = read.ExecuteReader();
                while (r.Read())
                    page.Add((r.GetInt64(0), r.IsDBNull(1) ? "" : r.GetString(1)));
            }
            if (page.Count == 0) break;

            using (var tx = c.BeginTransaction())
            using (var upd = c.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = "UPDATE files SET pyfull=$v WHERE id=$id";
                var pv = upd.Parameters.Add("$v", SqliteType.Text);
                var pid = upd.Parameters.Add("$id", SqliteType.Integer);
                foreach (var (id, name) in page)
                {
                    pv.Value = PinyinIndex.Full(name);
                    pid.Value = id;
                    upd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            lastId = page[^1].Id;
            done += page.Count;
            progress?.Invoke((int)Math.Min(done, int.MaxValue));
        }
        SetMeta("pyfull_ver", "2");
        return done;
    }

    /// <summary>把 WAL 里的改动合并回主库，并把日志文件收回磁盘。</summary>
    public void Checkpoint()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        cmd.ExecuteNonQuery();
    }

    /// <summary>压缩数据库文件：升级后回收旧表占用的空间。</summary>
    public void Vacuum()
    {
        using var c = Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "VACUUM";
            cmd.ExecuteNonQuery();
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            cmd.ExecuteNonQuery();
        }
        SetMeta("needs_vacuum", "0");
    }

    public void SetMeta(string key, string value)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO meta(k,v) VALUES($k,$v)";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public string GetMeta(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT v FROM meta WHERE k=$k";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string ?? "";
    }
}

/// <summary>使用频率：命中次数 + 最近使用时间，用于排序加权。</summary>
public sealed class UsageStore
{
    private readonly IndexDb _db;
    public ConcurrentDictionary<string, (int Hits, long Last)> Map { get; private set; } = new();

    public UsageStore(IndexDb db) => _db = db;

    public void LoadAll()
    {
        var map = new ConcurrentDictionary<string, (int, long)>(StringComparer.OrdinalIgnoreCase);
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT path, hits, last FROM usage";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            map[r.GetString(0)] = ((int)r.GetInt64(1), r.GetInt64(2));
        Map = map;
    }

    public void Record(string path)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int hits = Map.TryGetValue(path, out var old) ? old.Hits + 1 : 1;
        Map[path] = (hits, now);
        Task.Run(() =>
        {
            try
            {
                using var c = _db.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT OR REPLACE INTO usage(path,hits,last) VALUES($p,$h,$l)";
                cmd.Parameters.AddWithValue("$p", path);
                cmd.Parameters.AddWithValue("$h", hits);
                cmd.Parameters.AddWithValue("$l", now);
                cmd.ExecuteNonQuery();
            }
            catch { }
        });
    }

    public void Remove(string path)
    {
        Map.TryRemove(path, out _);
        Task.Run(() =>
        {
            try
            {
                using var c = _db.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "DELETE FROM usage WHERE path=$p";
                cmd.Parameters.AddWithValue("$p", path);
                cmd.ExecuteNonQuery();
            }
            catch { }
        });
    }

    public void Clear()
    {
        Map.Clear();
        Task.Run(() =>
        {
            try
            {
                using var c = _db.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "DELETE FROM usage";
                cmd.ExecuteNonQuery();
            }
            catch { }
        });
    }

    public List<SearchHit> Recent(int n)
    {
        var list = new List<SearchHit>();
        foreach (var kv in Map.OrderByDescending(x => x.Value.Last).Take(n * 2))
        {
            var path = kv.Key;
            if (!File.Exists(path) && !Directory.Exists(path)) continue;
            bool isDir = Directory.Exists(path);
            long size = 0;
            if (!isDir) { try { size = new FileInfo(path).Length; } catch { } }
            list.Add(new SearchHit
            {
                Name = System.IO.Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path,
                Path = path,
                Ext = System.IO.Path.GetExtension(path).ToLowerInvariant(),
                IsDir = isDir,
                Size = size,
                Mtime = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0,
                Score = 0
            });
            if (list.Count >= n) break;
        }
        return list;
    }
}

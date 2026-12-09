using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace QuickFind.Core;

public readonly record struct ScanProgress(long Files, string CurrentDir);

/// <summary>全盘扫描器：多盘并行枚举 → 单写线程批量写入 SQLite。</summary>
public sealed class Scanner
{
    private static readonly HashSet<string> ExcludeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$recycle.bin", "system volume information", "node_modules", ".git", ".svn",
        "__pycache__", ".venv", "venv", ".idea", ".vs", "windowsapps", "package cache",
        ".gradle", ".m2", ".conda", "site-packages", ".nuget"
    };

    private readonly IndexDb _db;
    public event Action<ScanProgress>? Progress;

    public Scanner(IndexDb db) => _db = db;

    private readonly record struct Row(
        string Name, string Pinyin, string PinyinFull, int IsDir,
        long Size, long Mtime, string Ext, string Dir, bool IsDirRecord);

    public Task<long> RebuildAsync(IEnumerable<string> roots, IEnumerable<string> excludes, CancellationToken ct)
        => Task.Run(() => Rebuild(roots, excludes, ct), ct);

    /// <summary>只重扫一个根目录：先清掉该盘旧索引，再就地重建，不影响其他盘。</summary>
    public Task<long> RescanRootAsync(string root, IEnumerable<string> excludes, CancellationToken ct)
        => Task.Run(() => ScanOne(root, excludes, ct), ct);

    private long ScanOne(string root, IEnumerable<string> excludes, CancellationToken ct)
    {
        _db.ClearRoot(root);

        var excludeList = excludes.Select(p => p.TrimEnd('\\').ToLowerInvariant()).ToList();
        var queue = new BlockingCollection<Row>(30000);
        long counter = 0;
        var sw = Stopwatch.StartNew();
        string lastDir = "";

        var writer = Task.Run(() =>
        {
            using var conn = _db.Open();
            var files = new List<Row>(4000);
            var dirs = new List<Row>(4000);
            void Flush()
            {
                if (files.Count > 0) { InsertRows(conn, files); files.Clear(); }
                if (dirs.Count > 0) { InsertDirRows(conn, dirs); dirs.Clear(); }
            }
            foreach (var row in queue.GetConsumingEnumerable())
            {
                if (row.IsDirRecord) dirs.Add(row); else files.Add(row);
                if (files.Count + dirs.Count >= 4000) Flush();
            }
            Flush();
        }, ct);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Simple,
        };

        void Walk(string dir)
        {
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0 && !ct.IsCancellationRequested)
            {
                var d = stack.Pop();
                if (d.Length > 230) continue;
                long dirMtime = 0;
                try { dirMtime = new DirectoryInfo(d).LastWriteTimeUtc.Ticks; } catch { }

                try
                {
                    var di = new DirectoryInfo(d);
                    foreach (var info in di.EnumerateFileSystemInfos("*", options))
                    {
                        if (ct.IsCancellationRequested) return;
                        try
                        {
                            if (info is DirectoryInfo sub)
                            {
                                var name = sub.Name;
                                var lower = name.ToLowerInvariant();
                                if (ExcludeNames.Contains(lower)) continue;
                                var full = sub.FullName;
                                var lowerFull = full.ToLowerInvariant();
                                bool excluded = false;
                                foreach (var ex in excludeList)
                                {
                                    if (lowerFull == ex || lowerFull.StartsWith(ex + "\\", StringComparison.Ordinal))
                                    { excluded = true; break; }
                                }
                                if (excluded) continue;

                                stack.Push(full);
                                long folderMtime = 0;
                                try { folderMtime = sub.LastWriteTimeUtc.Ticks; } catch { }
                                queue.Add(new Row(name, PinyinIndex.Initials(name),
                                                    PinyinIndex.Full(name),
                                                    1, 0, folderMtime, "", d, false));
                            }
                            else if (info is FileInfo fi)
                            {
                                var name = fi.Name;
                                var ext = Path.GetExtension(name).ToLowerInvariant();
                                queue.Add(new Row(name, PinyinIndex.Initials(name), PinyinIndex.Full(name),
                                                  0, fi.Length, fi.LastWriteTimeUtc.Ticks, ext, d, false));
                            }
                        }
                        catch { /* 单个文件读取失败无关紧要 */ }

                        Interlocked.Increment(ref counter);
                        if (sw.ElapsedMilliseconds > 800)
                        {
                            sw.Restart();
                            lastDir = d;
                            Progress?.Invoke(new ScanProgress(Interlocked.Read(ref counter), lastDir));
                        }
                    }
                }
                catch (Exception) { /* 无权限目录 */ }

                queue.Add(new Row("", "", "", 0, 0, dirMtime, "", d, true));
            }
        }

        try
        {
            Walk(root);
        }
        finally
        {
            queue.CompleteAdding();
            writer.Wait(ct.IsCancellationRequested ? TimeSpan.FromSeconds(1) : Timeout.InfiniteTimeSpan);
        }

        _db.SetMeta("last_index", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        long total = _db.Count();
        Progress?.Invoke(new ScanProgress(total, "完成"));
        return total;
    }

    private long Rebuild(IEnumerable<string> roots, IEnumerable<string> excludes, CancellationToken ct)
    {
        _db.Clear();

        var excludeList = excludes.Select(p => p.TrimEnd('\\').ToLowerInvariant()).ToList();
        var queue = new BlockingCollection<Row>(30000);
        long counter = 0;
        var sw = Stopwatch.StartNew();
        string lastDir = "";

        var writer = Task.Run(() =>
        {
            using var conn = _db.Open();
            var files = new List<Row>(4000);
            var dirs = new List<Row>(4000);
            void Flush()
            {
                if (files.Count > 0) { InsertRows(conn, files); files.Clear(); }
                if (dirs.Count > 0) { InsertDirRows(conn, dirs); dirs.Clear(); }
            }
            foreach (var row in queue.GetConsumingEnumerable())
            {
                if (row.IsDirRecord) dirs.Add(row); else files.Add(row);
                if (files.Count + dirs.Count >= 4000) Flush();
            }
            Flush();
        }, ct);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Simple,
        };

        void Walk(string root)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0 && !ct.IsCancellationRequested)
            {
                var dir = stack.Pop();
                if (dir.Length > 230) continue;
                long dirMtime = 0;
                try { dirMtime = new DirectoryInfo(dir).LastWriteTimeUtc.Ticks; } catch { }

                try
                {
                    var di = new DirectoryInfo(dir);
                    foreach (var info in di.EnumerateFileSystemInfos("*", options))
                    {
                        if (ct.IsCancellationRequested) return;
                        try
                        {
                            if (info is DirectoryInfo sub)
                            {
                                var name = sub.Name;
                                var lower = name.ToLowerInvariant();
                                if (ExcludeNames.Contains(lower)) continue;
                                var full = sub.FullName;
                                var lowerFull = full.ToLowerInvariant();
                                bool excluded = false;
                                foreach (var ex in excludeList)
                                {
                                    if (lowerFull == ex || lowerFull.StartsWith(ex + "\\", StringComparison.Ordinal))
                                    { excluded = true; break; }
                                }
                                if (excluded) continue;

                                stack.Push(full);
                                long folderMtime = 0;
                                try { folderMtime = sub.LastWriteTimeUtc.Ticks; } catch { }
                                queue.Add(new Row(name, PinyinIndex.Initials(name),
                                                    PinyinIndex.Full(name),
                                                    1, 0, folderMtime, "", dir, false));
                            }
                            else if (info is FileInfo fi)
                            {
                                var name = fi.Name;
                                var ext = Path.GetExtension(name).ToLowerInvariant();
                                queue.Add(new Row(name, PinyinIndex.Initials(name), PinyinIndex.Full(name),
                                                  0, fi.Length, fi.LastWriteTimeUtc.Ticks, ext, dir, false));
                            }
                        }
                        catch { /* 单个文件读取失败无关紧要 */ }

                        Interlocked.Increment(ref counter);
                        if (sw.ElapsedMilliseconds > 800)
                        {
                            sw.Restart();
                            lastDir = dir;
                            Progress?.Invoke(new ScanProgress(Interlocked.Read(ref counter), lastDir));
                        }
                    }
                }
                catch (Exception) { /* 无权限目录 */ }

                // 记录目录自身修改时间，供增量比对
                queue.Add(new Row("", "", "", 0, 0, dirMtime, "", dir, true));
            }
        }

        try
        {
            Parallel.ForEach(roots, new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(4, Math.Max(1, roots.Count())),
                CancellationToken = ct
            }, Walk);
        }
        finally
        {
            queue.CompleteAdding();
            writer.Wait(ct.IsCancellationRequested ? TimeSpan.FromSeconds(1) : Timeout.InfiniteTimeSpan);
        }

        long total = _db.Count();
        _db.SetMeta("last_index", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        Progress?.Invoke(new ScanProgress(total, "完成"));
        return total;
    }

    /// <summary>批量写文件行：目录先落到 dirpaths，files 只存 dirid + 文件名。</summary>
    private static void InsertRows(SqliteConnection conn, List<Row> rows)
    {
        const int chunk = 60;
        using var tx = conn.BeginTransaction();
        var dirIds = new Dictionary<string, long>(StringComparer.Ordinal);
        using var findDir = conn.CreateCommand();
        findDir.Transaction = tx;
        findDir.CommandText = "SELECT id FROM dirpaths WHERE path=$p";
        var findParam = findDir.Parameters.Add("$p", SqliteType.Text);
        using var addDir = conn.CreateCommand();
        addDir.Transaction = tx;
        addDir.CommandText = "INSERT INTO dirpaths(path) VALUES($p); SELECT last_insert_rowid();";
        var addParam = addDir.Parameters.Add("$p", SqliteType.Text);

        long DirId(string dir)
        {
            if (dirIds.TryGetValue(dir, out var id)) return id;
            findParam.Value = dir;
            var found = findDir.ExecuteScalar();
            if (found != null) id = Convert.ToInt64(found);
            else
            {
                addParam.Value = dir;
                id = Convert.ToInt64(addDir.ExecuteScalar() ?? 0L);
            }
            dirIds[dir] = id;
            return id;
        }

        var sb = new StringBuilder();
        for (int start = 0; start < rows.Count; start += chunk)
        {
            int end = Math.Min(start + chunk, rows.Count);
            sb.Clear();
            sb.Append("INSERT INTO files(dirid,name,pinyin,pyfull,isdir,size,mtime,ext) VALUES ");
            for (int i = start; i < end; i++)
            {
                if (i != start) sb.Append(',');
                int k = i - start;
                sb.Append("($d").Append(k).Append(",$n").Append(k).Append(",$y").Append(k)
                  .Append(",$f").Append(k)
                  .Append(",$i").Append(k).Append(",$s").Append(k).Append(",$t").Append(k)
                  .Append(",$e").Append(k).Append(')');
            }
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sb.ToString();
            for (int i = start; i < end; i++)
            {
                int k = i - start;
                var row = rows[i];
                cmd.Parameters.AddWithValue($"$d{k}", DirId(row.Dir));
                cmd.Parameters.AddWithValue($"$n{k}", row.Name);
                cmd.Parameters.AddWithValue($"$y{k}", row.Pinyin);
                cmd.Parameters.AddWithValue($"$f{k}", row.PinyinFull);
                cmd.Parameters.AddWithValue($"$i{k}", row.IsDir);
                cmd.Parameters.AddWithValue($"$s{k}", row.Size);
                cmd.Parameters.AddWithValue($"$t{k}", row.Mtime);
                cmd.Parameters.AddWithValue($"$e{k}", row.Ext);
            }
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>批量写目录自身修改时间（增量扫描用）。</summary>
    private static void InsertDirRows(SqliteConnection conn, List<Row> rows)
    {
        const int chunk = 60;
        using var tx = conn.BeginTransaction();
        var sb = new StringBuilder();
        for (int start = 0; start < rows.Count; start += chunk)
        {
            int end = Math.Min(start + chunk, rows.Count);
            sb.Clear();
            sb.Append("INSERT OR REPLACE INTO dirs(path,mtime) VALUES ");
            for (int i = start; i < end; i++)
                sb.Append(i == start ? "($p" : ",($p").Append(i - start).Append(",$m").Append(i - start).Append(')');

            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sb.ToString();
            for (int i = start; i < end; i++)
            {
                int k = i - start;
                cmd.Parameters.AddWithValue($"$p{k}", rows[i].Dir);
                cmd.Parameters.AddWithValue($"$m{k}", rows[i].Mtime);
            }
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}

/// <summary>增量扫描：比对目录修改时间，只重扫变化目录。</summary>
public sealed class IncrementalScanner
{
    private readonly IndexDb _db;
    private readonly EnumerationOptions _options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
    };

    public IncrementalScanner(IndexDb db) => _db = db;

    public Task<int> RunAsync(CancellationToken ct) => Task.Run(() => Run(ct), ct);

    private int Run(CancellationToken ct)
    {
        int changes = 0;
        using var conn = _db.Open();

        var dirs = new List<(string Path, long Mtime)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT path, mtime FROM dirs";
            using var r = cmd.ExecuteReader();
            while (r.Read()) dirs.Add((r.GetString(0), r.IsDBNull(1) ? 0 : r.GetInt64(1)));
        }

        foreach (var (dir, mtime) in dirs)
        {
            if (ct.IsCancellationRequested) break;
            long current;
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists)
                {
                    DeleteDir(conn, dir);
                    changes++;
                    continue;
                }
                current = di.LastWriteTimeUtc.Ticks;
            }
            catch { continue; }

            if (Math.Abs(current - mtime) < TimeSpan.TicksPerSecond) continue;
            changes += RescanDir(conn, dir, current);
        }
        return changes;
    }

    private static void DeleteDir(SqliteConnection conn, string dir)
    {
        using var tx = conn.BeginTransaction();
        long dirid = 0;
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT id FROM dirpaths WHERE path=$d";
            q.Parameters.AddWithValue("$d", dir);
            var v = q.ExecuteScalar();
            if (v != null) dirid = Convert.ToInt64(v);
        }
        if (dirid != 0)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM files WHERE dirid=$d";
            cmd.Parameters.AddWithValue("$d", dirid);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM dirs WHERE path=$d";
            cmd.Parameters.AddWithValue("$d", dir);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private int RescanDir(SqliteConnection conn, string dir, long mtime)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT f.name FROM files f JOIN dirpaths p ON p.id=f.dirid WHERE p.path=$d";
            cmd.Parameters.AddWithValue("$d", dir);
            using var r = cmd.ExecuteReader();
            while (r.Read()) existing.Add(r.GetString(0));
        }

        int changed = 0;
        var upserts = new List<(string Name, string Py, string PyFull, string Ext, long Size, long Mtime, bool IsDir)>();
        try
        {
            foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", _options))
            {
                try
                {
                    if (info is DirectoryInfo d)
                    {
                        upserts.Add((d.Name,
                                     PinyinIndex.Initials(d.Name), PinyinIndex.Full(d.Name), "", 0, 0, true));
                    }
                    else if (info is FileInfo f)
                    {
                        upserts.Add((f.Name,
                                     PinyinIndex.Initials(f.Name), PinyinIndex.Full(f.Name),
                                     Path.GetExtension(f.Name).ToLowerInvariant(),
                                     f.Length, f.LastWriteTimeUtc.Ticks, false));
                    }
                }
                catch { }
            }
        }
        catch { return 0; }

        using var tx = conn.BeginTransaction();
        long dirid;
        using (var q = conn.CreateCommand())
        {
            q.Transaction = tx;
            q.CommandText = "SELECT id FROM dirpaths WHERE path=$d";
            q.Parameters.AddWithValue("$d", dir);
            var v = q.ExecuteScalar();
            dirid = v != null ? Convert.ToInt64(v) : 0;
        }
        if (dirid == 0)
        {
            using var insDir = conn.CreateCommand();
            insDir.Transaction = tx;
            insDir.CommandText = "INSERT INTO dirpaths(path) VALUES($d); SELECT last_insert_rowid();";
            insDir.Parameters.AddWithValue("$d", dir);
            dirid = Convert.ToInt64(insDir.ExecuteScalar() ?? 0L);
        }

        foreach (var u in upserts)
        {
            using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM files WHERE dirid=$d AND name=$n COLLATE NOCASE";
                del.Parameters.AddWithValue("$d", dirid);
                del.Parameters.AddWithValue("$n", u.Name);
                del.ExecuteNonQuery();
            }
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO files(dirid,name,pinyin,pyfull,isdir,size,mtime,ext)"
                                + " VALUES($d,$n,$y,$f,$i,$s,$t,$e)";
                cmd.Parameters.AddWithValue("$d", dirid);
                cmd.Parameters.AddWithValue("$n", u.Name);
                cmd.Parameters.AddWithValue("$y", u.Py);
                cmd.Parameters.AddWithValue("$f", u.PyFull);
                cmd.Parameters.AddWithValue("$i", u.IsDir ? 1 : 0);
                cmd.Parameters.AddWithValue("$s", u.Size);
                cmd.Parameters.AddWithValue("$t", u.Mtime);
                cmd.Parameters.AddWithValue("$e", u.Ext);
                cmd.ExecuteNonQuery();
            }

            // 新增子目录先登记到 dirs 表，下一轮增量扫描再补其内容
            if (u.IsDir)
            {
                using var dcmd = conn.CreateCommand();
                dcmd.Transaction = tx;
                dcmd.CommandText = "INSERT OR IGNORE INTO dirs(path,mtime) VALUES($p, 0)";
                dcmd.Parameters.AddWithValue("$p", dir.EndsWith('\\') ? dir + u.Name : dir + "\\" + u.Name);
                dcmd.ExecuteNonQuery();
            }
            changed++;
        }
        foreach (var old in existing)
        {
            if (upserts.Any(u => string.Equals(u.Name, old, StringComparison.OrdinalIgnoreCase))) continue;
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM files WHERE dirid=$d AND name=$n COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$d", dirid);
            cmd.Parameters.AddWithValue("$n", old);
            cmd.ExecuteNonQuery();
            changed++;
        }
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE dirs SET mtime=$m WHERE path=$p";
            cmd.Parameters.AddWithValue("$m", mtime);
            cmd.Parameters.AddWithValue("$p", dir);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return changed;
    }
}

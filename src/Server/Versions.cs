// 앞의 버전 남기기 (기본 꺼짐): 접속한 기기가 덮거나 지운 파일의 앞의 내용을 공유 폴더 안 숨은 폴더에 남김.
//   · <공유 폴더>\.syncpier-versions\<원래 경로>\<때>~<사용자><확장자>  — 이름만 바꿔 옮기므로 빠르고, 접속한 기기에는 보이지도 열리지도 않음
//   · 파일마다 몇 개 · 며칠 · 디스크의 몇 % 까지만. 넘치면 오래된 것부터 지움
//   · 못 지키는 것: 파일을 열어 가운데만 고쳐 쓰는 프로그램(SFTP r+ · 이어 쓰기), 이 PC 에서 직접 바꾼 것, Windows 공유(SMB)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using NowKit;

namespace NowNet
{
    public sealed class OldFile { public string Id, Name, User; public DateTime At; public long Size; public int Count = 1; }

    public static class Versions
    {
        public const string Dir = ".syncpier-versions"; const string Fmt = "yyyyMMdd-HHmmss-fff";
        public static bool On => Hub.Config.Versions;
        static readonly StringComparison Cmp = Vfs.PathCmp;

        /// <summary>이 파일을 품은 공유 폴더 (여럿이면 가장 안쪽)</summary>
        static string RootOf(string real)
        {
            string best = null;
            foreach (var m in Hub.Config.Users.SelectMany(u => u.Mounts))
                try { var r = Path.GetFullPath(m.Path).TrimEnd(Path.DirectorySeparatorChar); if (real.Length > r.Length + 1 && real.StartsWith(r + Path.DirectorySeparatorChar, Cmp) && (best == null || r.Length > best.Length)) best = r; } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { }
            return best;
        }
        static string Store(string root, string real) => Path.Combine(root + Path.DirectorySeparatorChar + Dir, real.Substring(root.Length + 1));

        /// <summary>content 에 있는 내용(= real 의 앞의 것)을 옮겨 둠. 못 하면 false 이고 아무것도 바뀌지 않음</summary>
        public static bool Put(string real, string content, string user)
        {
            try
            {
                var root = RootOf(real); if (root == null || real.Substring(root.Length).IndexOf(Path.DirectorySeparatorChar + Dir + Path.DirectorySeparatorChar, Cmp) >= 0) return false;
                string d = Store(root, real), ext = Path.GetExtension(real); if (ext.Length > 16) ext = "";
                bool made = !Directory.Exists(Path.Combine(root, Dir)); Directory.CreateDirectory(d);
#if !LINUX
                if (made) new DirectoryInfo(Path.Combine(root, Dir)).Attributes |= FileAttributes.Hidden;
                var at = File.GetAttributes(content); if ((at & (FileAttributes.ReadOnly | FileAttributes.Hidden)) != 0) File.SetAttributes(content, at & ~(FileAttributes.ReadOnly | FileAttributes.Hidden));
#endif
                for (int i = 0; ; i++)
                {
                    string to = Path.Combine(d, DateTime.Now.AddMilliseconds(i).ToString(Fmt, CultureInfo.InvariantCulture) + "~" + user + ext);
                    if (File.Exists(to)) continue; File.Move(content, to); break;
                }
                Trim(d); CleanSoon(root); return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { Kit.Log("앞의 버전 남기기 실패: " + Path.GetFileName(real) + " — " + ex.Message); return false; }
        }
        /// <summary>폴더째 지울 때: 안의 파일마다 (링크는 따라가지 않음). 하나라도 못 옮기면 false → 남은 것은 전처럼 지움</summary>
        public static bool PutTree(string dir, string real, string user)
        {
            bool all = true;
            try
            {
                foreach (var i in new DirectoryInfo(dir).EnumerateFileSystemInfos().ToList())
                {
                    if (i.Name.Equals(Dir, Cmp)) { all = false; continue; }   // 안쪽 공유 폴더의 것
                    string r = Path.Combine(real, i.Name);
                    if (i is DirectoryInfo) { if ((i.Attributes & FileAttributes.ReparsePoint) == 0) all &= PutTree(i.FullName, r, user); } else if ((i.Attributes & FileAttributes.ReparsePoint) == 0 && ((FileInfo)i).Length > 0) all &= Put(r, i.FullName, user);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
            return all;
        }

        static OldFile Parse(FileInfo f)
        {
            int t = f.Name.IndexOf('~'); if (t < 0 || !DateTime.TryParseExact(f.Name.Substring(0, t), Fmt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) return null;
            string u = f.Name.Substring(t + 1); if (f.Extension.Length > 0 && u.EndsWith(f.Extension)) { var x = Path.GetExtension(f.DirectoryName); if (x.Equals(f.Extension, StringComparison.OrdinalIgnoreCase)) u = u.Substring(0, u.Length - f.Extension.Length); }
            return new OldFile { Id = f.Name, At = at, User = u, Size = f.Length };
        }
        static List<OldFile> In(string d) => !Directory.Exists(d) ? new List<OldFile>() : new DirectoryInfo(d).EnumerateFiles().Select(Parse).Where(x => x != null).OrderByDescending(x => x.Id, StringComparer.Ordinal).ToList();

        static string StoreOf(VPath p) { if (p.IsRoot || p.Local == null) return null; var root = RootOf(p.Local); return root == null ? null : Store(root, p.Local); }
        /// <summary>이 파일의 앞의 버전들 (새것부터)</summary>
        public static List<OldFile> List(VPath p) { var d = StoreOf(p); var l = d == null ? new List<OldFile>() : In(d); foreach (var x in l) x.Name = p.Name; return l; }
        /// <summary>이 폴더에서 지워진 (지금은 없는) 파일들</summary>
        public static List<OldFile> Gone(VPath dir)
        {
            var r = new List<OldFile>(); if (dir.IsRoot) return r; var root = dir.IsMountRoot ? dir.Local.TrimEnd(Path.DirectorySeparatorChar) : RootOf(dir.Local); if (root == null) return r;
            string d = dir.IsMountRoot ? Path.Combine(root + Path.DirectorySeparatorChar, Dir) : Store(root, dir.Local); if (!Directory.Exists(d)) return r;
            foreach (var s in new DirectoryInfo(d).EnumerateDirectories()) { if (File.Exists(Path.Combine(dir.Local, s.Name)) || Directory.Exists(Path.Combine(dir.Local, s.Name))) continue; var l = In(s.FullName); if (l.Count > 0) { l[0].Name = s.Name; l[0].Count = l.Count; r.Add(l[0]); } }
            return r.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        static string FileOf(VPath p, string id)
        {
            var d = StoreOf(p); if (d == null || string.IsNullOrEmpty(id) || id.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || id.Trim('.', ' ').Length == 0) throw new VfsException(VErr.NoSuchFile, "No such version");
            var f = Path.Combine(d, id); if (!File.Exists(f) || Parse(new FileInfo(f)) == null) throw new VfsException(VErr.NoSuchFile, "No such version"); return f;
        }
        public static FileStream Open(Vfs fs, VPath p, string id) { try { return new LimitedFileStream(fs, FileOf(p, id), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan); } catch (IOException ex) { throw VfsException.From(ex); } }
        /// <summary>되돌리기: 지금 파일이 있으면 그것도 앞의 버전으로 남기고, 고른 것을 제자리에 (고른 버전은 그대로 둠)</summary>
        public static void Restore(Vfs fs, VPath p, string id, string user)
        {
            if (!p.CanWrite || p.IsRoot || p.IsMountRoot) throw new VfsException(VErr.Denied, "Read-only folder"); var from = FileOf(p, id);
            if (Directory.Exists(p.Local)) throw new VfsException(VErr.IsDir, "Is a directory");
            string dir = Path.GetDirectoryName(p.Local), tmp = Path.Combine(dir, "~" + Guid.NewGuid().ToString("N").Substring(0, 8) + Keep.Ext);
            try
            {
                Directory.CreateDirectory(dir); Room.Need(tmp, (int)Math.Min(int.MaxValue, new FileInfo(from).Length)); File.Copy(from, tmp);
                if (File.Exists(p.Local)) { if (new FileInfo(p.Local).Length == 0) File.Delete(p.Local); else if (!Put(p.Local, p.Local, user)) throw new VfsException(VErr.Failure, "The current file could not be kept"); }
                File.Move(tmp, p.Local);
            }
            catch (VfsException) { throw; } catch (Exception ex) { throw VfsException.From(ex); }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }

        // ───────── 줄이기 ─────────
        static void Trim(string d)
        {
            var l = In(d); int n = Math.Max(1, Hub.Config.VersionsCount); var old = DateTime.Now.AddDays(-Math.Max(1, Hub.Config.VersionsDays));
            foreach (var x in l.Skip(n).Concat(l.Take(n).Where(x => x.At < old))) try { File.Delete(Path.Combine(d, x.Id)); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
        static readonly Dictionary<string, Timer> Soon = new Dictionary<string, Timer>(); static readonly object L = new object();
        static void CleanSoon(string root) { lock (L) if (!Soon.ContainsKey(root)) Soon[root] = new Timer(_ => { lock (L) { Soon.TryGetValue(root, out var t); t?.Dispose(); Soon.Remove(root); } try { Clean(root); } catch (Exception ex) { Kit.Log("앞의 버전 정리: " + ex.Message); } }, null, 300000, Timeout.Infinite); }
        /// <summary>모든 공유 폴더: 날짜가 지난 것 · 디스크의 정한 % 를 넘는 것을 오래된 것부터 지우고 빈 폴더를 치움. (파일 수, 크기)</summary>
        public static (int files, long bytes) CleanAll(bool everything = false) { int n = 0; long b = 0; foreach (var r in Roots()) { var (x, y) = Clean(r, everything); n += x; b += y; } return (n, b); }
        public static List<string> Roots() => Hub.Config.Users.SelectMany(u => u.Mounts).Select(m => { try { return Path.GetFullPath(m.Path).TrimEnd(Path.DirectorySeparatorChar); } catch (Exception) { return null; } }).Where(r => r != null && Directory.Exists(Path.Combine(r + Path.DirectorySeparatorChar, Dir))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        static (int, long) Clean(string root, bool everything = false)
        {
            var top = new DirectoryInfo(Path.Combine(root + Path.DirectorySeparatorChar, Dir)); if (!top.Exists) return (0, 0);
            var all = top.EnumerateFiles("*", SearchOption.AllDirectories).Select(f => (f, v: Parse(f))).Where(x => x.v != null).OrderByDescending(x => x.v.At).ToList();
            long cap = Room.Space(root).total / 100 * Math.Max(1, Math.Min(50, Hub.Config.VersionsPercent)), sum = 0; int n = 0; var old = DateTime.Now.AddDays(-Math.Max(1, Hub.Config.VersionsDays));
            foreach (var (f, v) in all)
            {
                if (!everything && v.At >= old && (cap <= 0 || sum + v.Size <= cap)) { sum += v.Size; n++; continue; }
                try { f.Delete(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { sum += v.Size; n++; }
            }
            foreach (var d in top.EnumerateDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length).Concat(new[] { top })) try { if (!d.EnumerateFileSystemInfos().Any()) d.Delete(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return (n, sum);
        }
        public static (int files, long bytes) Size()
        {
            int n = 0; long b = 0; foreach (var r in Roots()) try { foreach (var f in new DirectoryInfo(Path.Combine(r + Path.DirectorySeparatorChar, Dir)).EnumerateFiles("*", SearchOption.AllDirectories)) { n++; b += f.Length; } } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return (n, b);
        }
    }
}

// 양쪽 맞추기: 내 폴더와 서버 폴더를 서로 같게.
//   · 늘 먼저 계획(Plan)을 보여 주고, 사용자가 고른 것만 함 (Run)
//   · 덮거나 지울 것은 그 폴더 안 .syncpier-kept\<때> 로 옮겨 둠 (양쪽 모두, 저절로 지우지 않음)
//   · 새 내용은 옆의 임시 이름으로 다 받은 뒤 제 이름으로. 도중에 끊기거나 꺼져도 다음 계획에서 이어짐 (바꿔 끼우는 중이던 것은 적어 둔 것으로 마저 처리)
//   · 지난번에 맞춘 모습(base)과 견주어 어느 쪽이 바뀌었는지 앎. 둘 다 바뀌었으면 둘 다 남김
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NowKit;

namespace SncClient
{
    public enum SyncDo { Skip, Up, Down, DelLocal, DelRemote, Both, MkRemote, MkLocal, RmLocal, RmRemote }

    public sealed class SyncPair
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = "", Local = "", Site = "", Remote = "/", LastRun = "", LastResult = "";
        /// <summary>빼고 맞출 이름 (*.tmp; cache)</summary>
        public string Exclude = "";
    }

    public sealed class SyncItem
    {
        public string Rel; public bool Dir; public SyncDo Do; public string Note = "";
        /// <summary>계획할 때 본 모습. 크기 −1 = 없음</summary>
        public long LS = -1, LM, RS = -1, RM;
        public SyncDo[] Choices; public string Error; public bool Done;
        public long Bytes => Do == SyncDo.Up ? LS : Do == SyncDo.Down ? RS : Do == SyncDo.Both ? LS + RS : 0;
    }

    public sealed class SyncPlan
    {
        public readonly List<SyncItem> Items = new List<SyncItem>(); public readonly List<string> Warnings = new List<string>();
        public int Same, Files; public bool Risky;   // 한쪽이 비었거나 절반 넘게 지움 → 한 번 더 물음
        internal Dictionary<string, Sync.Base> Adopt = new Dictionary<string, Sync.Base>();
        public int Count(params SyncDo[] d) => Items.Count(i => d.Contains(i.Do));
        public long Bytes => Items.Sum(i => i.Bytes);
    }

    public static class SyncPairs
    {
        static string FilePath => Path.Combine(Kit.DataDir, "sync.json");
        public static List<SyncPair> All()
        {
            var l = new List<SyncPair>(); if (!File.Exists(FilePath)) return l;
            foreach (var o in MiniJson.Arr(NowNet.SafeFile.ReadJson(FilePath)) ?? new List<object>())
                l.Add(new SyncPair { Id = MiniJson.Str(o, "id") ?? "", Name = MiniJson.Str(o, "name") ?? "", Local = MiniJson.Str(o, "local") ?? "", Site = MiniJson.Str(o, "site") ?? "", Remote = MiniJson.Str(o, "remote") ?? "/", Exclude = MiniJson.Str(o, "exclude") ?? "", LastRun = MiniJson.Str(o, "last") ?? "", LastResult = MiniJson.Str(o, "result") ?? "" });
            return l.Where(p => p.Id.Length > 0 && p.Id.All(char.IsLetterOrDigit)).ToList();
        }
        static void Save(List<SyncPair> l) => NowNet.SafeFile.Write(FilePath, MiniJson.Write(l.Select(p => (object)MiniJson.O("id", p.Id, "name", p.Name, "local", p.Local, "site", p.Site, "remote", p.Remote, "exclude", p.Exclude, "last", p.LastRun, "result", p.LastResult)).ToList()));
        static readonly object L = new object();
        public static SyncPair Find(string name) => All().FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Id == name);
        public static void Put(SyncPair p) { lock (L) { var l = All(); int i = l.FindIndex(x => x.Id == p.Id); if (i < 0) l.Add(p); else l[i] = p; Save(l); } }
        public static void Remove(SyncPair p) { lock (L) { Save(All().Where(x => x.Id != p.Id).ToList()); try { Directory.Delete(Sync.Dir(p), true); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
        /// <summary>겹치거나 위험한 자리면 까닭, 괜찮으면 null</summary>
        public static string Bad(SyncPair p)
        {
            if (p.Name.Trim().Length == 0) return I18n.T("이름을 넣어 주세요.");
            if (!Directory.Exists(p.Local)) return I18n.F("폴더가 없습니다: {0}", p.Local);
            string full = Path.GetFullPath(p.Local).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Length <= 2) return I18n.T("디스크 전체는 맞출 수 없습니다. 폴더를 골라 주세요.");
            foreach (var x in All().Where(x => x.Id != p.Id))
            {
                if (x.Name.Equals(p.Name.Trim(), StringComparison.OrdinalIgnoreCase)) return I18n.F("이미 있는 이름: {0}", p.Name);
                string o = Path.GetFullPath(x.Local).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, m = full + Path.DirectorySeparatorChar;
                if (x.Site == p.Site && (o.StartsWith(m, StringComparison.OrdinalIgnoreCase) || m.StartsWith(o, StringComparison.OrdinalIgnoreCase)) && (RPath.Norm(x.Remote) + "/").StartsWith(RPath.Norm(p.Remote) + "/", StringComparison.OrdinalIgnoreCase)) return I18n.F("'{0}' 와 겹치는 폴더입니다.", x.Name);
            }
            return null;
        }
    }

    public sealed class Sync : IDisposable
    {
        internal sealed class Base { public bool D; public long LS, LM, RS, RM; }
        sealed class Ent { public bool D; public long S, M; }

        public const string Kept = ".syncpier-kept";
        const string Tmp = ".syncpier-", Part = ".part";
#if LINUX
        static readonly StringComparer Cmp = StringComparer.Ordinal;
#else
        static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;
#endif
        readonly SyncPair P; readonly Session S; readonly string _root, _rroot, _stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"); readonly FileStream _lock;
        Dictionary<string, Base> _base = new Dictionary<string, Base>(Cmp); StreamWriter _log; readonly object _ll = new object();
        internal static string Dir(SyncPair p) => Path.Combine(Kit.DataDir, "sync", p.Id);
        string StateFile => Path.Combine(Dir(P), "base.json"); string LogFile => Path.Combine(Dir(P), "done.log");
        /// <summary>시험용: 이 단계에서 프로그램을 멈춤</summary>
        static readonly int Crash = int.TryParse(Environment.GetEnvironmentVariable("SNCNOW_SYNC_CRASH"), out var c) ? c : 0; static int _steps;
        static void Step() { if (Crash > 0 && Interlocked.Increment(ref _steps) == Crash) System.Diagnostics.Process.GetCurrentProcess().Kill(); }

        public Sync(SyncPair p, Session s)
        {
            P = p; S = s; _root = Path.GetFullPath(p.Local).TrimEnd(Path.DirectorySeparatorChar); _rroot = RPath.Norm(p.Remote);
            Directory.CreateDirectory(Dir(p));
            try { _lock = new FileStream(Path.Combine(Dir(p), "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { throw new RemoteException(I18n.T("이 폴더는 다른 창에서 맞추는 중입니다.")); }
            LoadBase();
        }
        public void Dispose() { lock (_ll) { _log?.Dispose(); _log = null; } _lock.Dispose(); }

        // ───────── 지난번 모습 ─────────
        void LoadBase()
        {
            _base.Clear();
            foreach (var o in MiniJson.Arr(File.Exists(StateFile) ? NowNet.SafeFile.ReadJson(StateFile) : null) ?? new List<object>()) Put(MiniJson.Arr(o));
            // 지난번에 도중에 꺼졌으면: 한 줄씩 적어 둔 것까지
            if (File.Exists(LogFile)) foreach (var line in File.ReadAllLines(LogFile, Encoding.UTF8)) try { var a = MiniJson.Arr(MiniJson.Parse(line)); if (a != null) Put(a); } catch (Exception ex) when (ex is FormatException || ex is IndexOutOfRangeException || ex is ArgumentException) { }   // 쓰다 만 마지막 줄
        }
        void Put(List<object> a)
        {
            if (a == null || a.Count < 2 || !(a[0] is string rel)) return; if (a.Count < 6) { _base.Remove(rel); return; }
            long N(int i) => a[i] is double d ? (long)d : 0; _base[rel] = new Base { D = N(1) == 1, LS = N(2), LM = N(3), RS = N(4), RM = N(5) };
        }
        static List<object> Row(string rel, Base b) => b == null ? new List<object> { rel, 0.0 } : new List<object> { rel, b.D ? 1.0 : 0.0, (double)b.LS, (double)b.LM, (double)b.RS, (double)b.RM };
        /// <summary>한 가지가 끝날 때마다 적음 (도중에 꺼져도 다음에 다시 견주지 않게)</summary>
        void Record(string rel, Base b)
        {
            lock (_ll) { if (b == null) _base.Remove(rel); else _base[rel] = b; if (_log == null) _log = new StreamWriter(new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true }; _log.WriteLine(MiniJson.Write(Row(rel, b))); }
        }
        void SaveBase()
        {
            lock (_ll) { NowNet.SafeFile.Write(StateFile, MiniJson.Write(_base.Select(x => (object)Row(x.Key, x.Value)).ToList()), false); _log?.Dispose(); _log = null; File.Delete(LogFile); }
        }

        // ───────── 둘러보기 ─────────
        string L(string rel) => Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar)); string R(string rel) => RPath.Join(_rroot, rel);
        static long Ms(DateTime t) => t <= DateTime.MinValue.AddDays(1) ? 0 : NowNet.NowProto.ToMs(t);
        static readonly string[] Junk = { "thumbs.db", "desktop.ini", ".ds_store", ".syncpier-versions", Kept };
        List<System.Text.RegularExpressions.Regex> _ex;
        bool Ours(string n) => n.StartsWith(Tmp) && n.EndsWith(Part);
        bool Out(string n)
        {
            if (_ex == null) _ex = (P.Exclude ?? "").Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).Select(x => new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(x).Replace("\\*", ".*").Replace("\\?", ".") + "$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).ToList();
            return Junk.Contains(n.ToLowerInvariant()) || Ours(n) || n.EndsWith(".syncpier~") || n.EndsWith(NowRemote.PartExt) || _ex.Any(r => r.IsMatch(n));
        }
        static bool IsLink(FileSystemInfo i)
        {
            if ((i.Attributes & FileAttributes.ReparsePoint) == 0) return false;
#if LINUX
            return true;
#else
            return NowNet.WinLink.IsLink(i.FullName);   // 내려받지 않은 OneDrive 파일은 링크가 아님
#endif
        }
        void ScanLocal(string rel, Dictionary<string, Ent> all, HashSet<string> blocked, SyncPlan plan, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); List<FileSystemInfo> l;
            try { l = new DirectoryInfo(L(rel)).EnumerateFileSystemInfos().ToList(); }
            catch (Exception ex) when (rel.Length > 0 && (ex is UnauthorizedAccessException || ex is IOException)) { blocked.Add(rel); plan.Warnings.Add(I18n.F("읽을 수 없어 건너뜀 (내 PC): {0}", rel)); return; }
            foreach (var i in l)
            {
                string r = rel.Length == 0 ? i.Name : rel + "/" + i.Name;
                if (Ours(i.Name) && i.Name.StartsWith(Tmp + P.Id)) { Stale(() => File.Delete(i.FullName)); continue; }
                if (Out(i.Name) || (i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System)) continue;
                if (IsLink(i)) { blocked.Add(r); plan.Warnings.Add(I18n.F("링크는 따라가지 않음: {0}", r)); continue; }
                if (i is DirectoryInfo) { all[r] = new Ent { D = true }; ScanLocal(r, all, blocked, plan, ct); }
                else all[r] = new Ent { S = ((FileInfo)i).Length, M = Ms(i.LastWriteTimeUtc) };
            }
        }
        static void Stale(Action a) { try { a(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RemoteException) { Kit.Log("맞추기 임시 파일: " + ex.Message); } }
        void ScanRemote(IRemote rem, string rel, Dictionary<string, Ent> all, HashSet<string> blocked, SyncPlan plan, Action<int> tick, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); List<RItem> l;
            try { l = rem.List(rel.Length == 0 ? _rroot : R(rel)); }
            catch (RemoteException) when (rel.Length > 0 && rem.Alive) { blocked.Add(rel); plan.Warnings.Add(I18n.F("읽을 수 없어 건너뜀 (서버): {0}", rel)); return; }
            var twice = new HashSet<string>(l.GroupBy(i => i.Name, Cmp).Where(g => g.Count() > 1).Select(g => g.Key), Cmp);
            foreach (var i in l)
            {
                if (i.Name.Length == 0 || i.Name == "." || i.Name == "..") continue; string r = rel.Length == 0 ? i.Name : rel + "/" + i.Name;
                if (Ours(i.Name) && i.Name.StartsWith(Tmp + P.Id)) { Stale(() => rem.Delete(R(r), false)); continue; }
                if (Out(i.Name)) continue;
                if (i.Link) { blocked.Add(r); plan.Warnings.Add(I18n.F("링크는 따라가지 않음: {0}", r)); continue; }
                if (twice.Contains(i.Name)) { if (blocked.Add(r)) plan.Warnings.Add(I18n.F("대소문자만 다른 이름이 있어 건너뜀: {0}", r)); continue; }
                if (Transfers.SafeName(i.Name) != i.Name || i.Name.IndexOf('/') >= 0 || i.Name.IndexOf('\\') >= 0) { blocked.Add(r); plan.Warnings.Add(I18n.F("이 PC 에서 쓸 수 없는 이름이라 건너뜀: {0}", r)); continue; }
                if (i.IsDir) { all[r] = new Ent { D = true }; ScanRemote(rem, r, all, blocked, plan, tick, ct); }
                else all[r] = new Ent { S = i.Size, M = Ms(i.MTime) };
            }
            tick?.Invoke(all.Count);
        }

        // ───────── 계획 ─────────
        /// <summary>두 시각이 같은가. FTP 는 목록에 분까지만 나오는 서버가 있음</summary>
        bool Near(long a, long b, long tol) { long d = Math.Abs(a - b); return d <= tol || Tol > 0 && (a % 60000 == 0 || b % 60000 == 0) && d <= 61000; }
        long Tol => S.Main.Proto.StartsWith("FTP") ? 1000 : 0;

        public SyncPlan Plan(Action<string> say = null, CancellationToken ct = default(CancellationToken))
        {
            say = say ?? (x => { });
            if (!Directory.Exists(_root)) throw new RemoteException(I18n.F("폴더가 없습니다: {0}", _root));
            return S.Use(rem =>
            {
                var plan = new SyncPlan(); var rs = rem.See(_rroot); if (rs == null && _rroot != "/") throw new RemoteException(I18n.F("원격 폴더가 없습니다: {0}", _rroot));
                Recover(rem);
                var l = new Dictionary<string, Ent>(Cmp); var r = new Dictionary<string, Ent>(Cmp); var blocked = new HashSet<string>(Cmp);
                say(I18n.T("내 폴더를 봅니다…")); ScanLocal("", l, blocked, plan, ct);
                say(I18n.T("서버 폴더를 봅니다…")); ScanRemote(rem, "", r, blocked, plan, n => say(I18n.F("서버 폴더를 봅니다… {0}개", n)), ct);
                bool Blocked(string rel) { for (var x = rel; x.Length > 0;) { if (blocked.Contains(x)) return true; int i = x.LastIndexOf('/'); x = i < 0 ? "" : x.Substring(0, i); } return false; }
                int known = _base.Count(x => !x.Value.D);
                if (known > 0 && (l.Count == 0 || r.Count == 0)) { plan.Risky = true; plan.Warnings.Insert(0, I18n.F(l.Count == 0 ? "내 폴더가 비어 있습니다. 디스크가 빠졌거나 폴더가 바뀐 것은 아닌지 확인해 주세요: {0}" : "서버 폴더가 비어 있습니다. 서버의 디스크가 빠졌거나 폴더가 바뀐 것은 아닌지 확인해 주세요: {0}", l.Count == 0 ? _root : _rroot)); }
                // 파일과 폴더로 종류가 다른 것 · 그 안은 건드리지 않음
                foreach (var k in l.Keys.Where(k => r.TryGetValue(k, out var x) && x.D != l[k].D).ToList()) { blocked.Add(k); plan.Warnings.Add(I18n.F("한쪽은 파일, 한쪽은 폴더라 건너뜀: {0}", k)); }
                int checkedN = 0;
                foreach (var rel in l.Keys.Concat(r.Keys).Concat(_base.Keys).Distinct(Cmp).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    if (Blocked(rel)) continue; ct.ThrowIfCancellationRequested();
                    l.TryGetValue(rel, out var a); r.TryGetValue(rel, out var b); _base.TryGetValue(rel, out var o);
                    if (a == null && b == null) { plan.Adopt[rel] = null; continue; }
                    bool dir = (a ?? b).D; if (o != null && o.D != dir) o = null; if (!dir) plan.Files++;
                    var it = new SyncItem { Rel = rel, Dir = dir, LS = a == null ? -1 : a.S, LM = a?.M ?? 0, RS = b == null ? -1 : b.S, RM = b?.M ?? 0 };
                    if (dir)
                    {
                        if (a != null && b != null) { if (o == null) plan.Adopt[rel] = new Base { D = true }; continue; }
                        it.Do = a != null ? o == null ? SyncDo.MkRemote : SyncDo.RmLocal : o == null ? SyncDo.MkLocal : SyncDo.RmRemote;
                        it.Choices = new[] { it.Do, SyncDo.Skip }; plan.Items.Add(it); continue;
                    }
                    bool lc = o == null || a == null || a.S != o.LS || a.M != o.LM, rc = o == null || b == null || b.S != o.RS || !Near(b.M, o.RM, Tol);
                    if (a != null && b != null)
                    {
                        if (!lc && !rc) { plan.Same++; continue; }
                        bool same = a.S == b.S && Near(a.M, b.M, Math.Max(2000, Tol));
                        if (!same && a.S == b.S && (lc && rc || rem is NowRemote)) { if (checkedN++ % 20 == 0) say(I18n.F("내용을 비교합니다… {0}", rel)); same = SameContent(rem, rel, a.S, ct); }
                        if (same) { plan.Same++; plan.Adopt[rel] = new Base { LS = a.S, LM = a.M, RS = b.S, RM = b.M }; continue; }
                        if (lc && rc) { it.Do = SyncDo.Both; it.Note = o == null ? "양쪽에 다른 내용이 있습니다" : "양쪽에서 모두 바뀌었습니다"; it.Choices = new[] { SyncDo.Both, SyncDo.Up, SyncDo.Down, SyncDo.Skip }; }
                        else { it.Do = lc ? SyncDo.Up : SyncDo.Down; it.Choices = new[] { it.Do, lc ? SyncDo.Down : SyncDo.Up, SyncDo.Skip }; }
                    }
                    else if (a != null)
                    {
                        it.Do = o != null && !lc ? SyncDo.DelLocal : SyncDo.Up; if (o != null) it.Note = lc ? "서버에서 지웠지만 여기서 고쳤습니다" : "서버에서 지웠습니다";
                        it.Choices = o == null ? new[] { SyncDo.Up, SyncDo.Skip } : new[] { it.Do, it.Do == SyncDo.Up ? SyncDo.DelLocal : SyncDo.Up, SyncDo.Skip };
                    }
                    else
                    {
                        it.Do = o != null && !rc ? SyncDo.DelRemote : SyncDo.Down; if (o != null) it.Note = rc ? "여기서 지웠지만 서버에서 고쳤습니다" : "여기서 지웠습니다";
                        it.Choices = o == null ? new[] { SyncDo.Down, SyncDo.Skip } : new[] { it.Do, it.Do == SyncDo.Down ? SyncDo.DelRemote : SyncDo.Down, SyncDo.Skip };
                    }
                    plan.Items.Add(it);
                }
                int del = plan.Count(SyncDo.DelLocal, SyncDo.DelRemote);
                if (!plan.Risky && del >= 10 && del * 2 > known) { plan.Risky = true; plan.Warnings.Insert(0, I18n.F("맞추면 파일 {0}개가 지워집니다. 지난번 파일의 절반이 넘습니다.", del)); }
                return plan;
            });
        }

        /// <summary>크기는 같고 시각만 다를 때 내용을 견줌. SyncPier 서버는 그쪽에서 계산, 다른 서버는 16 MB 까지만 받아 봄. 모르면 다른 것으로 봄</summary>
        bool SameContent(IRemote rem, string rel, long size, CancellationToken ct)
        {
            if (size == 0) return true; byte[] mine, theirs = null;
            try
            {
                if (rem is NowRemote nr && size <= 8L << 30) { var h = nr.Hash(R(rel)); if (h != null) theirs = Convert.FromBase64String(h); }
                if (theirs == null) { if (size > 16 << 20) return false; using (var h = SHA256.Create()) using (var c = new CryptoStream(Stream.Null, h, CryptoStreamMode.Write)) { rem.Download(R(rel), c, 0, null, ct); c.FlushFinalBlock(); theirs = h.Hash; } }
                using (var h = SHA256.Create()) using (var f = new FileStream(L(rel), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan)) mine = h.ComputeHash(f);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is RemoteException && rem.Alive) { return false; }
            return mine.SequenceEqual(theirs);
        }

        // ───────── 하기 ─────────
        sealed class Changed : Exception { }
        readonly HashSet<string> _made = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>고른 것을 함. 진행 = (끝난 수, 전체, 지금 이름, 이번에 더 옮긴 바이트)</summary>
        public void Run(SyncPlan plan, Action<int, int, string, long> prog = null, CancellationToken ct = default(CancellationToken))
        {
            foreach (var x in plan.Adopt) if (x.Value != null || _base.ContainsKey(x.Key)) Record(x.Key, x.Value);
            var todo = plan.Items.Where(i => i.Do != SyncDo.Skip).ToList(); int done = 0, total = todo.Count;
            void Tell(SyncItem i) => prog?.Invoke(Interlocked.Increment(ref done), total, i.Rel, 0);
            void One(SyncItem i, IRemote rem) { try { Do(i, rem, n => prog?.Invoke(Volatile.Read(ref done), total, i.Rel, n), ct); i.Done = true; } catch (Changed) { if (Settled(i, rem)) { i.Done = true; return; } i.Error = I18n.T("계획을 본 뒤에 바뀌어서 건드리지 않았습니다. 다시 비교하면 나옵니다."); } }
            try
            {
                S.Use(rem => { foreach (var i in todo.Where(i => i.Do == SyncDo.MkLocal || i.Do == SyncDo.MkRemote)) { ct.ThrowIfCancellationRequested(); Try(i, () => One(i, rem), rem); Tell(i); } });
                var q = new Queue<SyncItem>(todo.Where(i => !i.Dir)); var err = new List<Exception>(); int lost = 0;
                var ts = Enumerable.Range(0, Math.Min(Math.Max(1, Math.Min(8, S.Site.Parallel)), Math.Max(1, q.Count))).Select(_ => new Thread(() =>
                {
                    IRemote rem = null;
                    try
                    {
                        while (true)
                        {
                            SyncItem i; lock (q) { if (q.Count == 0 || ct.IsCancellationRequested || lost > 3) return; i = q.Dequeue(); }
                            for (int t = 0; ; t++)
                                try { if (rem == null || !rem.Alive) { rem?.Dispose(); rem = null; rem = S.NewConnection(); Recover(rem, i.Rel); } Try(i, () => One(i, rem), rem); break; }
                                catch (Exception ex) when (!(ex is OperationCanceledException) && !ct.IsCancellationRequested) { i.Error = ex is RemoteException ? ex.Message : Remotes.Friendly(ex); if (t >= 3) { Interlocked.Increment(ref lost); break; } Thread.Sleep(500 << t); }
                            Tell(i);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { lock (err) err.Add(ex); }
                    finally { rem?.Dispose(); }
                }) { IsBackground = true, Name = "sync" }).ToList();
                ts.ForEach(t => t.Start()); ts.ForEach(t => t.Join()); ct.ThrowIfCancellationRequested(); if (err.Count > 0) throw err[0];
                if (lost > 3) throw new RemoteException(I18n.T("연결이 자꾸 끊겨 멈췄습니다. 다시 맞추면 남은 것부터 합니다."));
                S.Use(rem => { foreach (var i in todo.Where(i => i.Do == SyncDo.RmLocal || i.Do == SyncDo.RmRemote).OrderByDescending(i => i.Rel.Count(c => c == '/'))) { ct.ThrowIfCancellationRequested(); Try(i, () => One(i, rem), rem); Tell(i); } });
            }
            finally
            {
                SaveBase();
                P.LastRun = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); int bad = plan.Items.Count(i => i.Error != null), ok = plan.Items.Count(i => i.Done); P.LastResult = ok + "|" + bad;
                if (SyncPairs.All().Any(x => x.Id == P.Id)) SyncPairs.Put(P);
            }
        }
        /// <summary>연결은 살아 있는데 이것만 안 됨 → 적고 다음 것으로. 연결이 끊겼으면 위에서 다시</summary>
        void Try(SyncItem i, Action a, IRemote rem)
        {
            i.Error = null;
            try { a(); } catch (Exception ex) when ((ex is RemoteException || ex is IOException || ex is UnauthorizedAccessException) && rem.Alive) { i.Error = ex is RemoteException ? ex.Message : Remotes.Friendly(ex); Kit.Log("맞추기 " + i.Rel + ": " + ex.Message); }
        }

        /// <summary>끊겼다가 다시 이은 뒤: 바라던 모습이 이미 되어 있으면 된 것</summary>
        bool Settled(SyncItem i, IRemote rem)
        {
            if (i.Dir || i.Do == SyncDo.Both) return false; var (s, m) = SeeLocal(L(i.Rel)); var x = rem.See(R(i.Rel));
            if (s == -1 && x == null) { Record(i.Rel, null); return true; }
            if (s < 0 || x == null || x.IsDir || x.Size != s || !Near(Ms(x.MTime), m, Math.Max(2000, Tol))) return false;
            Record(i.Rel, new Base { LS = s, LM = m, RS = x.Size, RM = Ms(x.MTime) }); return true;
        }
        void CheckLocal(SyncItem i) { var (s, m) = SeeLocal(L(i.Rel)); if (s != i.LS || s >= 0 && m != i.LM) throw new Changed(); }
        void CheckRemote(SyncItem i, IRemote rem) { var x = rem.See(R(i.Rel)); if (x != null && x.IsDir || (x == null ? -1 : x.Size) != i.RS || x != null && !Near(Ms(x.MTime), i.RM, Tol)) throw new Changed(); }
        static (long s, long m) SeeLocal(string p) { var f = new FileInfo(p); if (!f.Exists) return (Directory.Exists(p) ? -2 : -1, 0); return (f.Length, Ms(f.LastWriteTimeUtc)); }

        void Do(SyncItem i, IRemote rem, Action<long> prog, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            switch (i.Do)
            {
                case SyncDo.MkLocal: Directory.CreateDirectory(L(i.Rel)); Record(i.Rel, new Base { D = true }); return;
                case SyncDo.MkRemote: MkRemote(rem, i.Rel); Record(i.Rel, new Base { D = true }); return;
                case SyncDo.RmLocal:
                    if (Directory.Exists(L(i.Rel))) { if (Directory.EnumerateFileSystemEntries(L(i.Rel)).Any()) { i.Note = "빈 폴더가 아니라 남겨 둠"; return; } Directory.Delete(L(i.Rel), false); }
                    Record(i.Rel, null); return;
                case SyncDo.RmRemote:
                    if (rem.See(R(i.Rel)) != null) { if (rem.List(R(i.Rel)).Count > 0) { i.Note = "빈 폴더가 아니라 남겨 둠"; return; } rem.Delete(R(i.Rel), true); }
                    Record(i.Rel, null); return;
                case SyncDo.DelLocal: CheckLocal(i); if (rem.See(R(i.Rel)) != null) throw new Changed(); KeepLocal(i.Rel); Step(); Record(i.Rel, null); return;
                case SyncDo.DelRemote: CheckRemote(i, rem); if (SeeLocal(L(i.Rel)).s != -1) throw new Changed(); KeepRemote(rem, i.Rel); Step(); Record(i.Rel, null); return;
                case SyncDo.Up: CheckLocal(i); CheckRemote(i, rem); Up(i.Rel, i.LS, i.LM, i.RS >= 0, rem, prog, ct); return;
                case SyncDo.Down: CheckLocal(i); CheckRemote(i, rem); Down(i.Rel, i.RS, i.RM, i.LS >= 0, rem, prog, ct); return;
                case SyncDo.Both:
                    {
                        // 내 것은 새 이름으로 비켜 두고 서버 것을 제 이름으로 받은 뒤, 내 것도 올림 → 양쪽에 둘 다
                        CheckLocal(i); CheckRemote(i, rem); string dir = RPathDir(i.Rel), n = i.Rel.Substring(dir.Length); int dot = n.LastIndexOf('.'); if (dot <= 0) dot = n.Length; string other = null;
                        for (int k = 1; other == null || File.Exists(L(other)) || Directory.Exists(L(other)) || rem.See(R(other)) != null; k++) other = dir + n.Substring(0, dot) + " (" + I18n.T("내 PC 것") + " " + _stamp + (k > 1 ? " " + k : "") + ")" + n.Substring(dot);
                        File.Move(L(i.Rel), L(other)); Step();
                        Down(i.Rel, i.RS, i.RM, false, rem, prog, ct); Step(); var (s, m) = SeeLocal(L(other)); Up(other, s, m, false, rem, prog, ct); i.Note = I18n.F("내 것은 '{0}' 으로", RPath.Name(other)); return;
                    }
            }
        }
        static string RPathDir(string rel) { int i = rel.LastIndexOf('/'); return i < 0 ? "" : rel.Substring(0, i + 1); }

        void Up(string rel, long size, long mtime, bool replace, IRemote rem, Action<long> prog, CancellationToken ct)
        {
            string dir = RPathDir(rel); if (dir.Length > 0) MkRemote(rem, dir.TrimEnd('/'));
            string tmp = dir + NewTmp(); var when = NowNet.NowProto.FromMs(mtime);
            try
            {
                if (rem is NowRemote nr && size >= NowRemote.SplitAbove && S.Site.Parallel > 1) NowRemote.ParallelUpload(nr, L(rel), R(tmp), size, when, Math.Max(4, S.Site.Parallel), prog, ct);
                else using (var f = new FileStream(L(rel), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan)) { if (f.Length != size) throw new Changed(); rem.Upload(f, R(tmp), 0, size, when, prog, ct); }
                Step(); var (s2, m2) = SeeLocal(L(rel)); if (s2 != size || m2 != mtime) throw new Changed();   // 올리는 동안 고쳐짐
                if (!(rem is NowRemote) && !(rem is SftpRemote)) { var t = rem.See(R(tmp)); if (t == null || t.Size != size) throw new RemoteException(I18n.T("서버에 적힌 크기가 달라 바꾸지 않았습니다.")); }
                Place(false, rel, tmp, replace, rem);
            }
            catch { if (rem.Alive) Stale(() => { if (HasIntent(tmp)) Recover(rem, rel); else if (rem.See(R(tmp)) != null) rem.Delete(R(tmp), false); }); throw; }
            var x = rem.See(R(rel)) ?? throw new RemoteException(I18n.T("올린 파일이 서버에 없습니다."));
            Record(rel, new Base { LS = size, LM = mtime, RS = x.Size, RM = Ms(x.MTime) }); Step();
        }
        void Down(string rel, long size, long mtime, bool replace, IRemote rem, Action<long> prog, CancellationToken ct)
        {
            string dir = RPathDir(rel); if (dir.Length > 0) Directory.CreateDirectory(L(dir.TrimEnd('/')));
            string tmp = dir + NewTmp();
            try
            {
                if (rem is NowRemote nr && size >= NowRemote.SplitAbove && S.Site.Parallel > 1) NowRemote.ParallelDownload(nr, R(rel), size, L(tmp), Math.Max(4, S.Site.Parallel), prog, ct);
                else using (var f = new FileStream(L(tmp), FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16)) rem.Download(R(rel), f, 0, prog, ct);
                if (new FileInfo(L(tmp)).Length != size) throw new Changed();
                if (mtime > 0) File.SetLastWriteTimeUtc(L(tmp), NowNet.NowProto.FromMs(mtime));
                Step(); var (_, m) = SeeLocal(L(tmp)); if (SeeLocal(L(rel)).s >= 0 != replace) throw new Changed();
                Place(true, rel, tmp, replace, null); Record(rel, new Base { LS = size, LM = m, RS = size, RM = mtime }); Step();
            }
            catch { Stale(() => { if (HasIntent(tmp)) Recover(rem, rel); else File.Delete(L(tmp)); }); throw; }
        }
        string NewTmp() => Tmp + P.Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + Part;

        // ───────── 앞의 것 남겨 두기 · 바꿔 끼우기 ─────────
        string KeptName(string rel) => Kept + "/" + _stamp + "/" + rel;
        void KeepLocal(string rel)
        {
            string k = L(KeptName(rel)); Directory.CreateDirectory(Path.GetDirectoryName(k));
#if !LINUX
            try { var d = new DirectoryInfo(L(Kept)); if ((d.Attributes & FileAttributes.Hidden) == 0) d.Attributes |= FileAttributes.Hidden; } catch (IOException) { }
#endif
            File.Move(L(rel), k);
        }
        void KeepRemote(IRemote rem, string rel) { string k = KeptName(rel); MkRemote(rem, RPathDir(k).TrimEnd('/')); rem.Rename(R(rel), R(k)); }
        void MkRemote(IRemote rem, string rel)
        {
            lock (_made) if (_made.Contains(rel)) return;
            int i = rel.LastIndexOf('/'); if (i > 0) MkRemote(rem, rel.Substring(0, i));
            var st = rem.See(R(rel));
            if (st == null) try { rem.Mkdir(R(rel)); } catch (RemoteException) when (rem.Alive && rem.See(R(rel))?.IsDir == true) { }   // 다른 연결이 막 만듦
            else if (!st.IsDir) throw new RemoteException(I18n.T("같은 이름의 파일이 있어 폴더를 만들 수 없습니다."));
            lock (_made) _made.Add(rel);
        }

        string Intent(string tmp) => Path.Combine(Dir(P), "i-" + Path.GetFileName(tmp) + ".json");
        bool HasIntent(string tmp) => File.Exists(Intent(tmp));
        /// <summary>임시 이름 → 제 이름. 있던 것을 비켜 두는 사이에 꺼져도 되도록 먼저 적어 둠</summary>
        void Place(bool local, string rel, string tmp, bool replace, IRemote rem)
        {
            if (!replace) { if (local) File.Move(L(tmp), L(rel)); else rem.Rename(R(tmp), R(rel)); return; }
            string f = Intent(tmp), kept = KeptName(rel);
            NowNet.SafeFile.Write(f, MiniJson.Write(MiniJson.O("local", local, "rel", rel, "tmp", tmp, "kept", kept)), false); Step();
            if (local) { KeepLocal(rel); Step(); File.Move(L(tmp), L(rel)); } else { KeepRemote(rem, rel); Step(); rem.Rename(R(tmp), R(rel)); }
            Step(); File.Delete(f);
        }
        /// <summary>바꿔 끼우다 만 것: 새 것이 다 와 있으면 마저, 아니면 앞의 것을 되돌림</summary>
        void Recover(IRemote rem, string only = null)
        {
            foreach (var f in Directory.GetFiles(Dir(P), "i-*.json"))
            {
                var o = NowNet.SafeFile.ReadJson(f); string rel = MiniJson.Str(o, "rel"), tmp = MiniJson.Str(o, "tmp"), kept = MiniJson.Str(o, "kept"); bool local = MiniJson.Bool(o, false, "local");
                if (rel == null || tmp == null || kept == null) { File.Delete(f); continue; }
                if (only != null && !Cmp.Equals(only, rel)) continue;
                bool Has(string x) => local ? File.Exists(L(x)) : rem.See(R(x)) != null; void Mv(string a, string b) { if (local) File.Move(L(a), L(b)); else rem.Rename(R(a), R(b)); }
                if (Has(rel)) { if (Has(tmp)) if (local) File.Delete(L(tmp)); else rem.Delete(R(tmp), false); }
                else if (Has(tmp)) Mv(tmp, rel); else if (Has(kept)) Mv(kept, rel);
                if (!rem.Alive) throw new RemoteException(I18n.T("연결이 끊겼습니다."));
                File.Delete(f); Kit.Log("맞추기: 바꾸다 만 것을 마저 처리 — " + rel);
            }
        }

        // ───────── 남겨 둔 것 ─────────
        /// <summary>내 쪽 .syncpier-kept 의 파일 수 · 크기</summary>
        public static (int n, long bytes) KeptSize(SyncPair p)
        {
            try { var d = new DirectoryInfo(Path.Combine(p.Local, Kept)); if (!d.Exists) return (0, 0); int n = 0; long b = 0; foreach (var f in d.EnumerateFiles("*", SearchOption.AllDirectories)) { n++; b += f.Length; } return (n, b); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return (0, 0); }
        }
    }
}

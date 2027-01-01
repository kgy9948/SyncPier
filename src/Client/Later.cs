// 맡겨 두기: 지금 꺼져 있는 상대에게 보낼 것을 적어 두었다가, 그 서버가 보이면 저절로 보냄.
//   · 파일은 복사해 두지 않고 그 자리의 것을 보냄 (보낼 때의 내용)
//   · 저절로 보내므로 덮어쓰지 않음: 같은 이름이 있으면 '이름 (2)' 로. 내용이 같으면(크기 · 시각) 건너뜀
//   · 기다리는 것이 있을 때만, 1분에 한 번 서버 포트만 두드려 봄. SyncPier 가 켜져 있는 동안만
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using NowKit;

namespace SncClient
{
    public sealed class LaterItem
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8), Site = "", Remote = "/", Created = "", Ended = "", State = "wait", Error = "";
        public List<string> Paths = new List<string>(); public int Files; public long Bytes;
        /// <summary>wait 기다림 · done 보냄 · fail 안 됨(손봐야 함)</summary>
        public bool Waiting => State == "wait";
        public string Title => Paths.Count == 0 ? "" : Path.GetFileName(Paths[0].TrimEnd(Path.DirectorySeparatorChar)) + (Paths.Count > 1 ? " +" + (Paths.Count - 1) : "");
    }

    public static class Later
    {
        static string FilePath => Path.Combine(Kit.DataDir, "later.json");
        static readonly object L = new object(); static Timer _t; static volatile bool _busy; static volatile Transfers _now;
        /// <summary>화면을 새로 그릴 일 · 한 묶음이 끝남</summary>
        public static event Action Changed; public static event Action<LaterItem> Ended;
        /// <summary>지금 보내는 것의 전송 (진행을 보여 줄 때)</summary>
        public static Transfers Now => _now; public static string Current { get; private set; } = "";

        public static List<LaterItem> All()
        {
            lock (L)
            {
                var l = new List<LaterItem>(); if (!File.Exists(FilePath)) return l;
                foreach (var o in MiniJson.Arr(NowNet.SafeFile.ReadJson(FilePath)) ?? new List<object>())
                    l.Add(new LaterItem { Id = MiniJson.Str(o, "id") ?? "", Site = MiniJson.Str(o, "site") ?? "", Remote = MiniJson.Str(o, "remote") ?? "/", Created = MiniJson.Str(o, "created") ?? "", Ended = MiniJson.Str(o, "ended") ?? "", State = MiniJson.Str(o, "state") ?? "wait", Error = MiniJson.Str(o, "error") ?? "", Files = (int)MiniJson.Num(o, 0, "files"), Bytes = (long)MiniJson.Num(o, 0, "bytes"), Paths = (MiniJson.Arr(MiniJson.Get(o, "paths")) ?? new List<object>()).OfType<string>().ToList() });
                return l;
            }
        }
        static void Edit(Action<List<LaterItem>> a)
        {
            lock (L) { var l = All(); a(l); NowNet.SafeFile.Write(FilePath, MiniJson.Write(l.Select(x => (object)MiniJson.O("id", x.Id, "site", x.Site, "remote", x.Remote, "created", x.Created, "ended", x.Ended, "state", x.State, "error", x.Error, "files", (double)x.Files, "bytes", (double)x.Bytes, "paths", x.Paths)).ToList())); }
            Changed?.Invoke();
        }
        public static bool AnyWaiting => File.Exists(FilePath) && All().Any(x => x.Waiting);
        public static LaterItem Add(string site, string remote, IEnumerable<string> paths)
        {
            var it = new LaterItem { Site = site, Remote = RPath.Norm(remote), Paths = paths.Select(Path.GetFullPath).ToList(), Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm") };
            Edit(l => l.Add(it)); Kick(3000); return it;
        }
        public static bool Remove(string id) { bool had = false; Edit(l => had = l.RemoveAll(x => x.Id == id) > 0); return had; }
        public static void ClearDone() => Edit(l => l.RemoveAll(x => x.State == "done"));
        public static void Again(string id) { Edit(l => { var x = l.FirstOrDefault(y => y.Id == id); if (x != null) { x.State = "wait"; x.Error = ""; } }); Kick(500); }
        static void Mark(LaterItem it, string state, string err) => Edit(l => { var x = l.FirstOrDefault(y => y.Id == it.Id); if (x == null) return; x.State = state; x.Error = err ?? ""; x.Files = it.Files; x.Bytes = it.Bytes; if (state != "wait") x.Ended = DateTime.Now.ToString("yyyy-MM-dd HH:mm"); });

        // ───────── 기다리기 ─────────
        /// <summary>창이 켜질 때 한 번. 기다리는 것이 없으면 아무것도 돌지 않음</summary>
        public static void Start() { if (AnyWaiting) Kick(8000); }
        static void Kick(int ms) { lock (L) { if (_t == null) _t = new Timer(_ => Tick()); _t.Change(ms, 60000); } }
        public static void Stop() { lock (L) { _t?.Dispose(); _t = null; } try { _now?.Shutdown(); } catch { } }
        static void Tick()
        {
            if (_busy) return; _busy = true;
            try { if (!NowNet.Roles.Client) return; if (!AnyWaiting) { lock (L) { _t?.Dispose(); _t = null; } return; } Pass(null); }
            catch (Exception ex) { Kit.Log("맡겨 두기: " + ex.Message); }
            finally { _busy = false; }
        }
        /// <summary>포트만 두드려 봄 (로그인하지 않음)</summary>
        public static bool Up(Site s, int ms = 2500)
        {
            int port = s.Proto == "smb" ? 445 : s.RealPort;
            try { using (var c = new TcpClient(AddressFamily.InterNetworkV6)) { c.Client.DualMode = true; var t = c.ConnectAsync(s.Host, port); return t.Wait(ms) && c.Connected; } } catch { return false; }
        }
        /// <summary>보이는 서버마다 맡긴 것을 보냄. 보낸 묶음 수</summary>
        public static int Pass(Func<Site, string> password)
        {
            int n = 0; FileStream one; Directory.CreateDirectory(Kit.DataDir); Sites.ReloadIfChanged();   // 명령줄이 막 저장한 것도
            try { one = new FileStream(Path.Combine(Kit.DataDir, "later.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { return 0; }   // 다른 창 · 명령줄이 보내는 중
            using (one)
                foreach (var g in All().Where(x => x.Waiting).GroupBy(x => x.Site, StringComparer.OrdinalIgnoreCase).ToList())
                {
                    var s = Sites.Find(g.Key)?.Clone(); if (s == null) { foreach (var it in g) Fail(it, I18n.F("'{0}' 사이트가 없습니다. 다시 저장한 뒤 다시 시도를 눌러 주세요.", g.Key)); continue; }
                    if (!Up(s)) continue;
                    try { using (var ses = Session.Open(s, password?.Invoke(s) ?? s.Password)) foreach (var it in g) if (Send(it, ses)) n++; else if (!ses.Main.Alive) break; }
                    catch (RemoteException ex) { if (ex.Message.StartsWith(I18n.T("로그인 실패")) || ex.Message == I18n.T("서버 인증서를 신뢰하지 않아 연결을 멈췄습니다.")) foreach (var it in g) Fail(it, ex.Message); else Kit.Log("맡겨 두기 " + s.Name + ": " + ex.Message); }   // 로그인이 틀리면 되풀이하지 않음 (상대가 이 PC 를 막음)
                    catch (Exception ex) { Kit.Log("맡겨 두기 " + s.Name + ": " + ex.Message); }
                }
            return n;
        }
        static void Fail(LaterItem it, string why) { it.State = "fail"; it.Error = why; Mark(it, "fail", why); Ended?.Invoke(it); }

        static bool Send(LaterItem it, Session ses)
        {
            var gone = it.Paths.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
            if (gone.Count == it.Paths.Count) { Fail(it, I18n.F("보낼 파일이 없습니다: {0}", gone[0])); return false; }
            var dir = ses.Use(r => r.See(it.Remote)); if (it.Remote != "/" && (dir == null || !dir.IsDir)) { Fail(it, I18n.F("원격 폴더가 없습니다: {0}", it.Remote)); return false; }
            Current = it.Id; Changed?.Invoke();
            var t = new Transfers(ses) { Careful = true, Policy = Conflict.Ask, AskConflict = (j, target) => Tuple.Create(target.Size == j.Size && Math.Abs((target.MTime - j.MTime).TotalSeconds) <= 2 ? Conflict.Skip : Conflict.Rename, false) };
            _now = t;
            try
            {
                foreach (var p in it.Paths.Except(gone)) t.Upload(p, it.Remote);
                while (t.Busy) Thread.Sleep(200);
                var all = t.Snapshot(); var bad = all.Where(j => j.State == TState.Failed || j.State == TState.Canceled).ToList();
                it.Files = all.Count(j => !j.IsDir && j.State == TState.Done); it.Bytes = all.Where(j => !j.IsDir && j.State == TState.Done).Sum(j => j.Size);
                // 도중에 상대가 꺼짐: 그대로 두고 다음에 (이미 간 것은 크기 · 시각이 같아 건너뜀)
                if (bad.Count > 0 && bad.Any(j => j.Lost || j.State == TState.Canceled)) { Kit.Log("맡겨 두기: 도중에 끊김 — 다음에 이어서"); return false; }
                if (bad.Count > 0 || gone.Count > 0) { Fail(it, bad.Count > 0 ? I18n.F("{0}개를 보내지 못했습니다: {1}", bad.Count, bad[0].Error ?? I18n.T("멈춤")) : I18n.F("보낼 파일이 없습니다: {0}", gone[0])); return true; }
                it.State = "done"; Mark(it, "done", ""); Ended?.Invoke(it); return true;
            }
            finally { _now = null; Current = ""; Changed?.Invoke(); }
        }
    }
}

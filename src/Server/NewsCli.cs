// 명령줄: 누가 들어왔나 · 막힌 주소 · 받기함 · 앞의 버전
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NowKit;
using NowNet;
using SncClient;

namespace SNCNow
{
    internal static partial class Program
    {
        static int VisitsCmd(List<string> a)
        {
            int days = int.TryParse(Cli.Opt(a, "--days", "30"), out var d) && d > 0 ? d : 30; var l = Visits.Read(days);
            if (Cli.Json) { Cli.JsonOut(l.Select(v => (object)MiniJson.O("user", v.User, "address", v.Address, "first", v.First.ToString("o"), "last", v.Last.ToString("o"), "logins", (double)v.Logins, "uploads", (double)v.Ups, "downloads", (double)v.Downs, "deletes", (double)v.Deletes, "failed", (double)v.Fails, "tried", v.Tried.ToList(), "protocols", v.Protos.ToList(), "new", v.New)).ToList()); return 0; }
            if (l.Count == 0) { Cli.Out(I18n.T("기록이 없습니다.")); return 0; }
            Cli.Table(new[] { I18n.T("사용자"), I18n.T("주소"), I18n.T("마지막"), I18n.T("내용") }, l.Select(v => (IList<string>)new[] { v.Came || v.User.Length > 0 ? v.User : "(" + I18n.T("들어오지 못함") + ")", v.Address + (v.New ? " *" : ""), v.Last.ToString("yyyy-MM-dd HH:mm"), VisitText(v) }));
            if (l.Any(v => v.New)) Cli.Out("* " + I18n.T("이 사용자가 처음 쓴 주소")); return 0;
        }
        internal static string VisitText(Visit v)
        {
            var p = new List<string>(); if (v.Logins > 0) p.Add(I18n.F("로그인 {0}번", v.Logins)); if (v.Ups > 0) p.Add(I18n.F("올림 {0}", v.Ups)); if (v.Downs > 0) p.Add(I18n.F("받음 {0}", v.Downs)); if (v.Deletes > 0) p.Add(I18n.F("지움 {0}", v.Deletes));
            if (v.Fails > 0) p.Add(I18n.F("틀림 {0}번", v.Fails) + (v.Tried.Count > 0 ? " (" + string.Join(", ", v.Tried.Take(4)) + (v.Tried.Count > 4 ? " …" : "") + ")" : "")); return string.Join(" · ", p);
        }
        static int BansCmd(List<string> a)
        {
            string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "list"; var m = BanFile.Read();
            if (sub == "free" && a.Count > 1)
            {
                var k = a[1] == "all" ? m.Keys.ToList() : m.Keys.Where(x => x == a[1] || BanFile.Show(x) == a[1]).ToList(); if (k.Count == 0 && a[1] != "all") { Cli.Err(I18n.F("막혀 있지 않은 주소: {0}", a[1])); return 1; }
                foreach (var x in k) m.Remove(x); BanFile.Write(m); Cli.Out(I18n.F("{0}개를 풀었습니다.", k.Count)); return 0;
            }
            if (sub != "list") { Cli.Err("bans list | free <address|all>"); return 2; }
            if (Cli.Json) { Cli.JsonOut(m.Select(x => (object)MiniJson.O("address", BanFile.Show(x.Key), "until", x.Value.ToString("o"))).ToList()); return 0; }
            if (m.Count == 0) { Cli.Out(I18n.T("막힌 주소가 없습니다.")); return 0; }
            Cli.Table(new[] { I18n.T("주소"), I18n.T("풀리는 때") }, m.Select(x => (IList<string>)new[] { BanFile.Show(x.Key), x.Value.ToLocalTime().ToString("HH:mm") })); return 0;
        }
        static int DropsCmd(List<string> a)
        {
            var c = Hub.Config; string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "list"; if (a.Count > 0) a.RemoveAt(0);
            switch (sub)
            {
                case "list": case "ls":
                    if (Cli.Json) { Cli.JsonOut(c.Drops.Select(x => x.Public()).ToList()); return 0; }
                    if (c.Drops.Count == 0) { Cli.Out(I18n.T("받기함이 없습니다.")); return 0; }
                    Cli.Table(new[] { "id", I18n.T("사용자"), I18n.T("폴더"), I18n.T("기한"), I18n.T("받은 것"), I18n.T("상태") }, c.Drops.Select(l => (IList<string>)new[] { l.Id, l.User, l.Path, l.Expires, l.Files + " · " + Size(l.Bytes) + " / " + Size((long)l.MaxMB << 20), l.Dead ? I18n.T("끝남") : I18n.T("켜짐") })); return 0;
                case "add":
                    {
                        string title = Cli.Opt(a, "--title", ""); int days = int.TryParse(Cli.Opt(a, "--days", "7"), out var d) ? d : 7, mb = int.TryParse(Cli.Opt(a, "--mb", "2048"), out var m) ? m : 2048; if (a.Count < 2) { Cli.Err("drops add <user> <path> [--title T] [--days 1-365] [--mb N]"); return 2; }
                        var u = c.Find(a[0]); if (u == null) { Cli.Err(I18n.F("없는 사용자: {0}", a[0])); return 1; }
                        var fs = u.Fs(); var vp = fs.Resolve(a[1]); if (fs.Stat(vp)?.IsDir != true || vp.IsRoot) { Cli.Err(I18n.F("폴더가 없습니다: {0}", a[1])); return 1; } if (!vp.CanWrite) { Cli.Err(I18n.T("이 사용자는 그 폴더에 쓸 수 없습니다.")); return 1; }
                        if (days < 1 || days > 365 || mb < 1) { Cli.Err("--days 1-365, --mb 1-"); return 2; }
                        var tok = DropLink.Create(u.Name, vp.Virtual, title, days, mb, out var l); var url = WebBase() + "/d/" + tok;
                        if (Cli.Json) Cli.JsonOut(MiniJson.O("url", url, "link", l.Public())); else { Cli.Out(url); Cli.Out(I18n.T("주소는 지금만 보입니다.")); if (!c.Web) Cli.Err(I18n.T("웹 서버가 꺼져 있어 아직 열리지 않습니다 — syncpier server set web on")); } return 0;
                    }
                case "del": case "rm": if (a.Count == 0 || !DropLink.Remove(a[0])) { Cli.Err(I18n.F("없는 이름: {0}", a.Count > 0 ? a[0] : "")); return 1; } Cli.Out(I18n.T("닫았습니다. 받은 파일은 그대로 있습니다.")); return 0;
            }
            Cli.Err("drops list | add | del <id>"); return 2;
        }
        internal static string WebBase() { var c = Hub.Config; return (c.WebTls ? "https://" : "http://") + (Net.LoopbackOnly ? "127.0.0.1" : Net.LocalIPs().FirstOrDefault() ?? Net.LocalName()) + ":" + c.WebPort; }

        /// <summary>서버 쪽: 앞의 버전 켜기 · 얼마나 차 있나 · 비우기</summary>
        static int VersionsCmd(List<string> a)
        {
            var c = Hub.Config; string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "status"; if (a.Count > 0) a.RemoveAt(0);
            switch (sub)
            {
                case "status":
                    { var (n, b) = Versions.Size(); if (Cli.Json) Cli.JsonOut(MiniJson.O("on", c.Versions, "days", (double)c.VersionsDays, "count", (double)c.VersionsCount, "percent", (double)c.VersionsPercent, "files", (double)n, "bytes", (double)b)); else Cli.Out(I18n.T("앞의 버전") + ": " + OnOff(c.Versions) + "   " + I18n.F("{0}일 · 파일마다 {1}개 · 디스크의 {2}% 까지", c.VersionsDays, c.VersionsCount, c.VersionsPercent) + "   " + I18n.F("지금 {0}개, {1}", n, Size(b))); return 0; }
                case "on": case "off":
                    { int N(string k, int d, int max) => int.TryParse(Cli.Opt(a, k), out var x) ? Math.Max(1, Math.Min(max, x)) : d; c.VersionsDays = N("--days", c.VersionsDays, 3650); c.VersionsCount = N("--count", c.VersionsCount, 1000); c.VersionsPercent = N("--percent", c.VersionsPercent, 50); c.Versions = sub == "on"; c.Save(); Cli.Out(I18n.T("앞의 버전") + ": " + OnOff(c.Versions) + (c.Versions ? "" : "   (" + I18n.T("남긴 것은 그대로 있습니다. 비우려면 versions clear") + ")")); return 0; }
                case "clean": { var (n, b) = Versions.CleanAll(); Cli.Out(I18n.F("지금 {0}개, {1}", n, Size(b))); return 0; }
                case "clear": if (!Cli.Confirm(I18n.T("남겨 둔 앞의 버전을 모두 지울까요? 되돌릴 수 없습니다."))) return 1; Versions.CleanAll(true); Cli.Out(I18n.T("지웠습니다.")); return 0;
            }
            Cli.Err("server versions status | on [--days N] [--count N] [--percent N] | off | clean | clear"); return 2;
        }

        /// <summary>접속하는 쪽 (NOW): old &lt;사이트&gt; &lt;경로&gt; [--gone] · restore &lt;사이트&gt; &lt;경로&gt; &lt;id&gt;</summary>
        static int OldCmd(List<string> a, bool restore)
        {
            bool gone = Cli.Flag(a, "--gone");
            using (var s = Open(a, out var start))
            {
                if (!(s.Main is NowRemote nr)) { Cli.Err(I18n.T("앞의 버전은 NOW 로 접속한 SyncPier 1.4.0 부터 볼 수 있습니다.")); return 1; }
                var p = Abs(s, start, a.FirstOrDefault()); if (restore) { if (a.Count < 2) { Cli.Err("restore <target> <path> <id>"); return 2; } nr.Restore(p, a[1]); Cli.Out(I18n.F("되돌렸습니다: {0}", p)); return 0; }
                var l = nr.Versions(p, gone, out var on, out _); if (l == null) { Cli.Err(I18n.T("앞의 버전은 NOW 로 접속한 SyncPier 1.4.0 부터 볼 수 있습니다.")); return 1; }
                if (Cli.Json) { Cli.JsonOut(MiniJson.O("on", on, "items", l.Select(x => (object)MiniJson.O("id", x.Id, "name", x.Name, "size", (double)x.Size, "time", x.At.ToString("o"), "user", x.User, "count", (double)x.Count)).ToList())); return 0; }
                if (l.Count == 0) { Cli.Out(I18n.T(on ? "남은 것이 없습니다." : "이 서버는 앞의 버전을 남기지 않습니다 (서버 쪽에서 켤 수 있음).")); return 0; }
                Cli.Table(new[] { "id", I18n.T("이름"), I18n.T("크기"), I18n.T("때"), I18n.T("사용자") }, l.Select(x => (IList<string>)new[] { x.Id, x.Name, Size(x.Size), x.At.ToString("yyyy-MM-dd HH:mm:ss"), x.User })); return 0;
            }
        }
    }
}

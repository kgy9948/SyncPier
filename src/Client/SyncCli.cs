// 명령줄: 양쪽 맞추기 (syncpier sync …)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NowKit;
using SncClient;

namespace SNCNow
{
    internal static partial class Program
    {
        internal static string SyncText(SyncDo d) => I18n.T(d == SyncDo.Up || d == SyncDo.MkRemote ? "서버로" : d == SyncDo.Down || d == SyncDo.MkLocal ? "내 PC 로" : d == SyncDo.DelLocal || d == SyncDo.RmLocal ? "내 PC 에서 지움" : d == SyncDo.DelRemote || d == SyncDo.RmRemote ? "서버에서 지움" : d == SyncDo.Both ? "둘 다 남김" : "그대로 둠");
        internal static string SyncSum(SyncPlan p) => I18n.F("서버로 {0} · 내 PC 로 {1} · 지움 {2} · 둘 다 바뀜 {3} · 같음 {4}", p.Count(SyncDo.Up), p.Count(SyncDo.Down), p.Count(SyncDo.DelLocal, SyncDo.DelRemote), p.Count(SyncDo.Both), p.Same);

        static int SyncCmd(List<string> a)
        {
            string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "list"; if (a.Count > 0) a.RemoveAt(0);
            if (sub == "list" || sub == "ls")
            {
                var all = SyncPairs.All();
                if (Cli.Json) { Cli.JsonOut(all.Select(p => { var k = Sync.KeptSize(p); return (object)MiniJson.O("id", p.Id, "name", p.Name, "local", p.Local, "site", p.Site, "remote", p.Remote, "exclude", p.Exclude, "last", p.LastRun, "keptFiles", (double)k.n, "keptBytes", (double)k.bytes); }).ToList()); return 0; }
                if (all.Count == 0) { Cli.Out(I18n.T("맞추는 폴더가 없습니다.") + "  syncpier sync add <" + I18n.T("이름") + "> <" + I18n.T("내 폴더") + "> <" + I18n.T("사이트") + "> <" + I18n.T("원격 폴더") + ">"); return 0; }
                Cli.Table(new[] { I18n.T("이름"), I18n.T("내 폴더"), I18n.T("서버"), I18n.T("마지막") }, all.Select(p => (IList<string>)new[] { p.Name, p.Local, p.Site + " " + p.Remote, p.LastRun }));
                return 0;
            }
            if (sub == "add")
            {
                string ex = Cli.Opt(a, "--exclude", ""); if (a.Count < 4) { Cli.Err("sync add <name> <local-dir> <site|url> <remote-dir> [--exclude \"*.tmp;cache\"]"); return 2; }
                if (Sites.Find(a[2]) == null) { var s = Site.Parse(a[2]); if (s.Password != null) { Cli.Err(I18n.T("주소에 비밀번호를 넣지 마세요. 사이트로 저장하거나 --password 를 쓰세요.")); return 2; } }
                var p = new SyncPair { Name = a[0].Trim(), Local = Path.GetFullPath(a[1]), Site = a[2], Remote = RPath.Norm(a[3]), Exclude = ex };
                var bad = SyncPairs.Bad(p); if (bad != null) { Cli.Err(bad); return 1; }
                SyncPairs.Put(p); Cli.Out(I18n.F("저장함: {0} → {1}", p.Local, p.Site + " " + p.Remote)); return 0;
            }
            if (sub != "preview" && sub != "run" && sub != "del" && sub != "rm") { Cli.Err("sync list | add | preview <name> | run <name> | del <name>"); return 2; }
            var x = a.Count > 0 ? SyncPairs.Find(a[0]) : null; if (x == null) { Cli.Err(I18n.F("없는 이름: {0}", a.Count > 0 ? a[0] : "")); return 1; }
            if (sub == "del" || sub == "rm") { if (!Cli.Confirm(I18n.F("'{0}' 맞추기를 지울까요? 폴더와 파일은 그대로 둡니다.", x.Name))) return 1; SyncPairs.Remove(x); Cli.Out(I18n.T("지웠습니다.")); return 0; }
            bool risky = Cli.Flag(a, "--allow-delete"); var conf = Cli.Opt(a, "--conflict", "both"); a[0] = x.Site;
            if (!new[] { "both", "mine", "server", "skip" }.Contains(conf)) { Cli.Err("--conflict both | mine | server | skip"); return 2; }
            using (var s = Open(a, out _)) using (var sync = new Sync(x, s))
            {
                var plan = sync.Plan(t => { if (!Cli.Json) Cli.Progress(t); }); Cli.ProgressEnd();
                foreach (var i in plan.Items.Where(i => i.Do == SyncDo.Both)) i.Do = conf == "mine" ? SyncDo.Up : conf == "server" ? SyncDo.Down : conf == "skip" ? SyncDo.Skip : SyncDo.Both;
                if (!Cli.Json)
                {
                    foreach (var w in plan.Warnings) Cli.Err("! " + w);
                    foreach (var i in plan.Items.Take(500)) Cli.Out("  " + SyncText(i.Do).PadRight(12) + "  " + i.Rel + (i.Dir ? "/" : "") + (i.Note.Length > 0 ? "   (" + I18n.T(i.Note) + ")" : ""));
                    if (plan.Items.Count > 500) Cli.Out("  … +" + (plan.Items.Count - 500)); Cli.Out(SyncSum(plan));
                }
                List<object> Rows() => plan.Items.Select(i => (object)MiniJson.O("path", i.Rel, "dir", i.Dir, "do", i.Do.ToString(), "note", I18n.T(i.Note), "done", i.Done, "error", i.Error)).ToList();
                if (sub == "preview") { if (Cli.Json) Cli.JsonOut(MiniJson.O("items", Rows(), "same", (double)plan.Same, "risky", plan.Risky, "warnings", plan.Warnings.Cast<object>().ToList())); return 0; }
                if (plan.Risky && !risky) { Cli.Err(I18n.T("많이 지우게 되어 멈췄습니다. 맞다면 --allow-delete 를 붙여 다시 하세요.")); if (Cli.Json) Cli.JsonOut(MiniJson.O("ok", false, "error", "risky")); return 3; }
                if (plan.Items.Any(i => i.Do != SyncDo.Skip) && !Cli.Confirm(I18n.T("이대로 맞출까요? 덮거나 지우는 파일은 .syncpier-kept 폴더에 남겨 둡니다."))) return 1;
                var cts = new CancellationTokenSource(); Console.CancelKeyPress += (o, e) => { e.Cancel = true; cts.Cancel(); }; long moved = 0;
                sync.Run(plan, (d, n, name, b) => { long m = Interlocked.Add(ref moved, b); if (!Cli.Json) Cli.Progress(d + "/" + n + "  " + Size(m) + "  " + name); }, cts.Token); Cli.ProgressEnd();
                var err = plan.Items.Where(i => i.Error != null).ToList();
                if (Cli.Json) Cli.JsonOut(MiniJson.O("ok", err.Count == 0, "items", Rows(), "bytes", (double)moved));
                else { foreach (var i in err) Cli.Err("✗ " + i.Rel + ": " + i.Error); Cli.Out(I18n.F("맞춤 {0}개 · 안 된 것 {1}개 · {2}", plan.Items.Count(i => i.Done), err.Count, Size(moved))); }
                return err.Count == 0 ? 0 : 1;
            }
        }
    }
}

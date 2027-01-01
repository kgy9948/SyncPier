// 1.4.0 에서 더한 화면: 맞추기 · 맡겨 두기 · 누가 왔나 · 링크와 받기함 · 앞의 버전. 하는 일은 ../src 의 것 그대로
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using NowKit;
using NowKit.UI;
using NowNet;
using SncClient;

namespace SNCNow
{
    sealed partial class MainWindow
    {
        // ───────────── 맞추기 ─────────────
        internal SyncPlan _plan; internal string _planOf, _pair; internal List<SyncPair> _demoPairs; internal List<LaterItem> _demoLater; internal List<Visit> _demoVisits;
        Control SyncPage()
        {
            var all = Shot.On ? _demoPairs : SyncPairs.All(); var cur = all.FirstOrDefault(x => x.Id == _pair) ?? all.FirstOrDefault(); _pair = cur?.Id; var plan = cur != null && _planOf == cur.Id ? _plan : null;
            var list = new TList { EmptyText = cur == null ? "맞출 폴더를 만들어 주세요. 두 폴더가 처음에 달라도 괜찮습니다." : plan == null ? "'비교하기' 를 누르면 무엇이 다른지 봅니다. 아직 아무것도 바뀌지 않습니다." : "양쪽이 같습니다" }.Col("할 일", 130).Col("이름", 290).Col("크기", 90, 1).Col("이유", 245);
            var sum = L.Text("", true); var go = new TButton("이대로 맞추기", BtnKind.Primary, "refresh"); var change = new TButton("고른 것 바꾸기…", BtnKind.Normal, "edit");
            void Fill()
            {
                list.SetRows((plan?.Items ?? new()).Select(i => new TRow(i, Program.SyncText(i.Do), i.Rel + (i.Dir ? "/" : ""), i.Dir ? "" : Size(i.Do == SyncDo.Down || i.LS < 0 ? i.RS : i.LS), i.Error ?? (i.Done ? W("맞춤") : I18n.T(i.Note))) { Fore = i.Error != null || i.Do is SyncDo.DelLocal or SyncDo.DelRemote ? T.Danger : i.Done || i.Dir || i.Do == SyncDo.Skip ? T.SubText : null }.K((int)i.Do, i.Rel, Math.Max(i.LS, i.RS), i.Note)));
                int left = plan?.Items.Count(i => !i.Done && i.Do != SyncDo.Skip) ?? 0; go.IsEnabled = left > 0; change.IsEnabled = plan?.Items.Any(i => !i.Done) == true; sum.Text = plan == null ? "" : plan.Items.Any(i => i.Done) ? W("맞춤 {0}개 · 안 된 것 {1}개", plan.Items.Count(i => i.Done), plan.Items.Count(i => i.Error != null)) : Program.SyncSum(plan) + " · " + Size(plan.Bytes);
            }
            (string, string, Action)[] Choices()
            {
                var sel = list.SelectedRows.Select(r => (SyncItem)r.Tag).Where(i => !i.Done).ToList(); if (sel.Count == 0) return null; return sel.Select(i => (IEnumerable<SyncDo>)i.Choices).Aggregate((a, b) => a.Intersect(b)).Select(d => (ChoiceText(d), sel.All(i => i.Do == d) ? "check" : d == SyncDo.Up ? "up" : d == SyncDo.Down ? "down" : d is SyncDo.DelLocal or SyncDo.DelRemote ? "trash" : d == SyncDo.Both ? "copy" : "minus", (Action)(() => { foreach (var i in sel) i.Do = d; Fill(); }))).ToArray();
            }
            Menus.Context(list, Choices); change.Click += (s, e) => { if (Choices() is { Length: > 0 } c) Menus.Show(change, c); else Toast("목록에서 바꿀 것을 고르세요. Ctrl · Shift 로 여럿을 고를 수 있습니다."); };
            go.Click += async (s, e) => { if (plan.Risky && !await Dialogs.Confirm(this, plan.Warnings.FirstOrDefault() ?? "", "그래도 맞추기", "취소", true, "많이 지우게 됩니다")) return; await Try(() => SyncGo(cur, plan)); RefreshPage(); };
            var pick = new TCombo(240, all.Select(x => (object)I18n.Keep(x.Name)).ToArray()) { IsEnabled = all.Count > 0 }; if (cur != null) pick.SelectedIndex = all.IndexOf(cur); pick.SelectedIndexChanged += (s, e) => { if (pick.SelectedIndex < 0) return; _pair = all[pick.SelectedIndex].Id; Dispatcher.UIThread.Post(RefreshPage); };
            var look = new TButton("비교하기", plan == null && cur != null ? BtnKind.Primary : BtnKind.Normal, "search", async () => { await Try(() => SyncLook(cur)); RefreshPage(); }) { IsEnabled = cur != null }; string kept = cur == null ? null : Path.Combine(cur.Local, Sync.Kept);
            var tools = L.Stack(L.Row(pick, look, new TButton("새로…", cur == null ? BtnKind.Primary : BtnKind.Normal, "plus", () => _ = EditPair(new SyncPair())), cur == null ? null : new TButton("편집…", BtnKind.Normal, "edit", () => _ = EditPair(cur)), cur == null ? null : new TButton("지우기", BtnKind.Ghost, "trash", async () => { if (!await Dialogs.Confirm(this, W("'{0}' 맞추기를 지울까요? 폴더와 파일은 그대로 둡니다.", cur.Name), "지우기", "취소", true)) return; SyncPairs.Remove(cur); _pair = null; RefreshPage(); }), kept != null && !Shot.On && Directory.Exists(kept) ? new TButton("남겨 둔 파일", BtnKind.Ghost, "folder", () => Kit.Open(kept)) : null),
                cur == null ? null : L.Text(I18n.Keep(Tilde(cur.Local) + "   ↔   " + cur.Site + "  " + cur.Remote + (cur.LastRun.Length > 0 ? "      " + W("마지막으로 맞춘 때 {0}", cur.LastRun) : "")), true), plan?.Warnings.Count > 0 ? L.Color_(I18n.Keep(string.Join("\n", plan.Warnings.Take(4).Select(x => "! " + x)) + (plan.Warnings.Count > 4 ? "\n… +" + (plan.Warnings.Count - 4) : "")), plan.Risky ? T.Danger : T.SubText) : null); tools.Spacing = 8;
            Fill(); var g = new Grid { RowDefinitions = new RowDefinitions("*,10,Auto") }; g.Children.Add(list); var foot = L.Row(go, change, sum); Grid.SetRow(foot, 2); g.Children.Add(foot); return FillPage("양쪽 맞추기", "내 폴더와 서버 폴더를 서로 같게 합니다(동기화). 무엇이 바뀌는지 먼저 보여 드리고, 덮거나 지우는 파일은 그 폴더의 .syncpier-kept 에 남겨 둡니다.", g, tools);
        }
        static string ChoiceText(SyncDo d) => d switch { SyncDo.Up or SyncDo.MkRemote => "내 PC 것을 서버로", SyncDo.Down or SyncDo.MkLocal => "서버 것을 내 PC 로", SyncDo.DelLocal or SyncDo.RmLocal => "내 PC 에서 지움 (남겨 둠)", SyncDo.DelRemote or SyncDo.RmRemote => "서버에서 지움 (남겨 둠)", SyncDo.Both => "둘 다 남김 (내 것은 새 이름으로)", _ => "그대로 둠" };
        /// <summary>저장한 사이트로 연결. 비밀번호가 없으면 물음. 취소면 null</summary>
        async Task<Session> OpenSite(string name)
        {
            var s = Sites.Find(name)?.Clone(); if (s == null) try { s = Site.Parse(name); } catch (RemoteException) { } if (s == null || s.Host.Length == 0) throw new RemoteException(W("'{0}' 사이트가 없습니다. 사이트에서 다시 저장해 주세요.", name));
            string pw = await Task.Run(() => s.Password); if (pw == null && s.User.Length > 0 && !(s.Proto == "sftp" && SshKeys.Likely(s.KeyFile))) { pw = await Dialogs.Input(this, W("{0} 의 비밀번호", s.User + "@" + s.Host), "", null, true); if (pw == null) return null; }
            Session r = null; await Dialogs.Progress(this, W("{0} 에 연결하는 중", s.Name.Length > 0 ? s.Name : s.Host), (say, ct) => Task.Run(() => { say(-1, s.Host); var x = Session.Open(s, pw); if (ct.IsCancellationRequested) x.Dispose(); else r = x; })); return r;
        }
        async Task SyncLook(SyncPair p) { _plan = null; using var ses = await OpenSite(p.Site); if (ses == null) return; SyncPlan got = null; await Dialogs.Progress(this, "비교하는 중", (say, ct) => Task.Run(() => { using var y = new Sync(p, ses); got = y.Plan(x => say(-1, x), ct); })); _plan = got; _planOf = p.Id; }
        async Task SyncGo(SyncPair p, SyncPlan plan)
        {
            using var ses = await OpenSite(p.Site); if (ses == null) return; long moved = 0, all = Math.Max(1, plan.Bytes), last = -1000; var sw = System.Diagnostics.Stopwatch.StartNew();
            await Dialogs.Progress(this, "맞추는 중", (say, ct) => Task.Run(() => { using var y = new Sync(p, ses); y.Run(plan, (d, n, name, b) => { long m = Interlocked.Add(ref moved, b); if (sw.ElapsedMilliseconds - Interlocked.Read(ref last) < 120 && d < n) return; Interlocked.Exchange(ref last, sw.ElapsedMilliseconds); say(Math.Min(1, (d / (double)Math.Max(1, n) + m / (double)all) / 2), d + " / " + n + "   " + Size(m) + "\n" + (name.Length > 60 ? "…" + name[^60..] : name)); }, ct); }));
        }
        async Task EditPair(SyncPair x)
        {
            var sites = Sites.Shown.Select(s => s.Name).ToList(); if (x.Site.Length > 0 && !sites.Contains(x.Site)) sites.Add(x.Site); if (sites.Count == 0) { await Dialogs.Info(this, "먼저 사이트를 하나 저장해 주세요 (사이트 › 추가)."); return; }
            TInput name = new(360, null, x.Name), local = new(360, null, x.Local), remote = new(360, "/", x.Remote), ex = new(360, "*.tmp; cache", x.Exclude); var site = new TCombo(360, sites.Select(s => (object)I18n.Keep(s)).ToArray()) { SelectedIndex = Math.Max(0, sites.IndexOf(x.Site)) };
            var body = new TCard().Row("이름", name).Row("내 폴더", L.Row(local, new TButton("찾아보기…", BtnKind.Normal, "folder", async () => { if (await Files.Folder(this, "내 폴더") is { } d) { local.Text = d; if (string.IsNullOrEmpty(name.Text)) name.Text = Path.GetFileName(d); } }))).Row("사이트", site).Row("서버의 폴더 (있어야 합니다)", remote).Row("빼고 맞출 이름 (세미콜론으로 나눔, 없어도 됨)", ex);
            while (await Dialogs.Custom(this, x.Name.Length == 0 ? "맞출 폴더" : x.Name, null, new[] { "저장", "취소" }, b => { (body.Parent as Panel)?.Children.Remove(body); b.Body.Children.Add(body); }, 700) == 0)
            {
                string l = local.Text?.Trim() ?? "", ns = sites[Math.Max(0, site.SelectedIndex)], nr = RPath.Norm(remote.Text?.Trim()); if (l.StartsWith("~")) l = Kit.Home + l.Substring(1); var y = new SyncPair { Id = x.Id, Name = name.Text?.Trim() ?? "", Local = l, Site = ns, Remote = nr }; var bad = l.Length == 0 ? W("내 폴더를 골라 주세요.") : SyncPairs.Bad(y); if (bad != null) { await Dialogs.Error(this, bad); continue; }
                l = Path.GetFullPath(l); if (x.Local.Length > 0 && (l != x.Local || ns != x.Site || nr != x.Remote)) { SyncPairs.Remove(x); x.Id = new SyncPair().Id; x.LastRun = ""; } x.Name = y.Name; x.Local = l; x.Site = ns; x.Remote = nr; x.Exclude = ex.Text?.Trim() ?? ""; SyncPairs.Put(x); _pair = x.Id; if (_planOf == x.Id) _plan = null; RefreshPage(); return;
            }
        }

        // ───────────── 맡겨 두기 ─────────────
        TList _later; string _laterSig;
        Control LaterPage()
        {
            _later = new TList { EmptyText = "맡겨 둔 것이 없습니다.", Sortable = false }.Col("상태", 95).Col("파일", 180).Col("보낼 곳", 165).Col("맡긴 때", 145).Col("내용", 175); _laterSig = null; FillLater(); List<LaterItem> Sel() => _later.SelectedRows.Select(r => (LaterItem)r.Tag).ToList();
            void Again() { var l = Sel(); foreach (var x in (l.Count > 0 ? l : Later.All()).Where(x => x.State == "fail")) Later.Again(x.Id); FillLater(); } void Del() { foreach (var x in Sel()) Later.Remove(x.Id); FillLater(); MakeTray(); } Menus.Context(_later, () => new (string, string, Action)[] { ("다시 시도", "refresh", Again), ("지우기", "trash", Del) });
            return FillPage("맡겨 두기", "상대 컴퓨터나 NAS 가 꺼져 있어도 보낼 것을 맡겨 둡니다. SyncPier 가 켜져 있는 동안 상대가 보이면 저절로 보내고, 같은 이름이 있으면 덮지 않고 '(2)' 를 붙입니다. 파일은 그 자리에 두세요 — 보낼 때의 내용이 갑니다.", _later,
                L.Row(new TButton("맡기기…", BtnKind.Primary, "plus", () => _ = AddLater(null)), new TButton("지금 보내 보기", BtnKind.Normal, "send", () => _ = Try(async () => { int n = await Task.Run(() => Later.Pass(null)); FillLater(); if (n == 0 && Later.AnyWaiting) Toast("아직 상대가 보이지 않습니다. 켜지면 저절로 보냅니다."); })), new TButton("다시 시도", BtnKind.Normal, "refresh", Again), new TButton("지우기", BtnKind.Ghost, "trash", Del), new TButton("보낸 것 치우기", BtnKind.Ghost, "check", () => { Later.ClearDone(); FillLater(); })));
        }
        void FillLater()
        {
            if (_later == null || Page != "later") return; var l = Shot.On ? _demoLater : Later.All(); string Info(LaterItem x) { if (x.Id == Later.Current && Later.Now?.Snapshot().Where(y => !y.IsDir).ToList() is { Count: > 0 } j) return Size(j.Sum(y => y.Done)) + " / " + Size(j.Sum(y => y.Size)); return x.State == "done" ? W("{0} · 파일 {1}개 · {2}", x.Ended, x.Files, Size(x.Bytes)) : x.Error; }
            var rows = l.Select(x => new TRow(x, Program.LaterText(x), x.Title, x.Site + "  " + x.Remote, x.Created, Info(x)) { Fore = x.State == "fail" ? T.Danger : x.State == "done" ? T.SubText : null }).ToList(); string sig = string.Join("|", rows.Select(r => string.Join(",", r.Cells))); if (sig == _laterSig) return; _laterSig = sig; _later.SetRows(rows);
        }
        async Task AddLater(List<string> paths)
        {
            var sites = Sites.All.Where(s => !s.Auto).ToList(); if (sites.Count == 0) { await Dialogs.Info(this, "먼저 보낼 곳을 사이트로 저장해 주세요 (사이트 › 추가). 비밀번호도 저장해 두어야 저절로 보낼 수 있습니다."); return; }
            var files = new List<string>(paths ?? new()); var what = L.Text("", true); void Names() => what.Text = files.Count == 0 ? W("아직 고르지 않았습니다.") : string.Join("\n", files.Take(6).Select(Tilde)) + (files.Count > 6 ? "\n… +" + (files.Count - 6) : ""); Names(); var site = new TCombo(360, sites.Select(s => (object)I18n.Keep(s.Name)).ToArray()); var remote = new TInput(360, "/"); void Dir() { var s = sites[Math.Max(0, site.SelectedIndex)]; remote.Text = s.Path.Length > 0 && !s.Proto.StartsWith("dav") ? RPath.Norm(s.Path) : "/"; } site.SelectedIndex = 0; Dir(); site.SelectedIndexChanged += (s, e) => Dir();
            var body = new TCard().Full(L.Row(new TButton("파일 더하기…", BtnKind.Normal, "file", async () => { if (await Files.Open(this, "보낼 것", true) is { } f) { files.AddRange(f.Except(files)); Names(); } }), new TButton("폴더 더하기…", BtnKind.Normal, "folder", async () => { if (await Files.Folder(this, "보낼 것") is { } d && !files.Contains(d)) { files.Add(d); Names(); } })), what).Row("보낼 곳", site).Row("서버의 폴더", remote);
            while (await Dialogs.Custom(this, "맡겨 두기", null, new[] { "맡기기", "취소" }, b => { (body.Parent as Panel)?.Children.Remove(body); b.Body.Children.Add(body); }, 640) == 0)
            {
                var s = sites[Math.Max(0, site.SelectedIndex)]; if (files.Count == 0) { await Dialogs.Error(this, "보낼 파일이나 폴더를 고르세요."); continue; } if (s.User.Length > 0 && s.PassEnc.Length == 0 && !(s.Proto == "sftp" && SshKeys.Likely(s.KeyFile))) { await Dialogs.Error(this, "이 사이트에는 비밀번호가 저장되어 있지 않아 저절로 보낼 수 없습니다. 사이트 편집에서 저장해 주세요."); continue; }
                Later.Add(s.Name, remote.Text?.Trim(), files); MakeTray(); if (Page == "later") FillLater(); else Toast("맡겼습니다. 상대가 보이면 저절로 보냅니다."); return;
            }
        }
        void HookLater() { if (Shot.On || !Roles.Client) return; Later.Ended += x => Dispatcher.UIThread.Post(() => { string s = x.State == "done" ? W("맡겨 둔 '{0}' 을(를) {1} 에 보냈습니다.", x.Title, x.Site) : W("맡겨 둔 '{0}' 을(를) 보내지 못했습니다: {1}", x.Title, x.Error); if (IsVisible) Banner(I18n.Keep(s), ("보기", () => { Banner(null); ShowPage("later"); }, true), ("닫기", () => Banner(null), false)); else Notify.Send("SyncPier", s); MakeTray(); }); Later.Start(); }

        // ───────────── 누가 왔나 ─────────────
        int _days = 30;
        Control VisitsPage()
        {
            int[] ds = { 1, 7, 30, 90 }; var list = new TList { EmptyText = "기록이 없습니다." }.Col(Who, 95).Col("주소", 175).Col("처음", 145).Col("마지막", 145).Col("한 일", 200); var note = L.Text("", true); var free = new TButton("막힌 주소 풀기…", BtnKind.Normal, "unlock"); var pick = new TCombo(150, ds.Select(d => (object)W("최근 {0}일", d)).ToArray()) { SelectedIndex = Math.Max(0, Array.IndexOf(ds, _days)) };
            async void Fill()
            {
                var (l, bans) = await Task.Run(() => (Shot.On ? _demoVisits : Visits.Read(_days), Shot.On ? new() : BanFile.Read())); free.IsEnabled = bans.Count > 0; note.Text = bans.Count > 0 ? W("지금 막힌 주소") + ": " + string.Join(", ", bans.Take(6).Select(b => BanFile.Show(b.Key) + " (" + W("{0} 까지", b.Value.ToLocalTime().ToString("HH:mm")) + ")")) : W("비밀번호를 8번 틀린 주소는 15분 동안 저절로 막힙니다.");
                list.SetRows(l.Select(v => new TRow(v, v.Came || v.User.Length > 0 ? v.User : W("들어오지 못함"), v.Address + (v.New ? "   ● " + W("새 주소") : ""), v.First.ToString("yyyy-MM-dd HH:mm"), v.Last.ToString("yyyy-MM-dd HH:mm"), Program.VisitText(v)) { Fore = !v.Came && v.Fails > 0 ? T.Danger : v.New ? T.Accent : null }.K(v.User, v.Address, v.First, v.Last, v.Logins + v.Fails)));
            }
            pick.SelectedIndexChanged += (s, e) => { _days = ds[Math.Max(0, pick.SelectedIndex)]; Fill(); }; free.Click += async (s, e) => { var m = BanFile.Read(); var k = m.Keys.ToList(); if (k.Count == 0) { Fill(); return; } int i = await Dialogs.Pick(this, "어느 주소를 풀까요?", new[] { W("모두") }.Concat(k.Select(BanFile.Show)).ToList(), 0, "막힌 주소 풀기"); if (i < 0) return; if (i == 0) m.Clear(); else m.Remove(k[i - 1]); BanFile.Write(m); Hub.LoadBans(); Fill(); };
            async void Block() { if (list.SelectedRows.FirstOrDefault()?.Tag is not Visit v) { Toast("목록에서 막을 주소를 고르세요."); return; } if (v.Address is "127.0.0.1" or "::1") { Toast("이 PC 자신의 주소는 막지 않습니다."); return; } if (!await Dialogs.Confirm(this, W("{0} 에서 오는 연결을 모두 막을까요? 지금 연결도 끊깁니다. 이 화면의 '막은 주소' 에서 풀 수 있습니다.", v.Address), "막기", "취소", true)) return; Hub.Update(c => c.DenyIps = IpList.Normalize(c.DenyIps + ", " + v.Address)); foreach (var x in Hub.Sessions.Values.Where(x => x.Remote.StartsWith(v.Address + ":")).ToList()) x.Kick?.Invoke(); RefreshPage(); }
            var tools = L.Row(pick, new TButton("이 주소 막기…", BtnKind.Normal, "lock", Block), free, C.DenyIps.Length == 0 ? null : new TButton("막은 주소…", BtnKind.Ghost, "edit", async () => { var t = await Dialogs.Input(this, "막을 주소를 쉼표로 나눠 적습니다. 비우면 모두 풉니다.", C.DenyIps, "막은 주소"); if (t == null) return; if (IpList.Invalid(t).Count > 0) { await Dialogs.Error(this, W("주소 형식이 아닙니다") + ": " + string.Join(", ", IpList.Invalid(t))); return; } Hub.Update(c => c.DenyIps = IpList.Normalize(t)); RefreshPage(); }));
            Fill(); var g = new Grid { RowDefinitions = new RowDefinitions("*,8,Auto") }; g.Children.Add(list); Grid.SetRow(note, 2); g.Children.Add(note); return FillPage("누가 왔나", "활동 기록을 사용자와 주소로 묶어 보여 줍니다. 처음 보는 주소와 비밀번호를 틀린 주소를 살펴보세요.", g, tools);
        }

        // ───────────── 링크 · 받기함 ─────────────
        Control LinksPage()
        {
            var list = new TList { EmptyText = "아직 없습니다" }.Col("종류", 85).Col("폴더 · 파일", 215).Col(Who, 75).Col("기한", 145).Col("받은 것", 180).Col("상태", 55); static string Cut(string s) => s.Length > 16 ? s.Substring(0, 16) : s.Length == 0 ? "-" : s;
            void Fill() => list.SetRows(C.Drops.Select(d => new TRow(d, W("받기함"), (d.Title.Length > 0 ? d.Title + " — " : "") + d.Path, d.User, Cut(d.Expires), W("{0}개", d.Files) + " · " + Size(d.Bytes) + " / " + Size((long)d.MaxMB << 20), W(d.Dead ? "끝남" : "켜짐")) { Fore = d.Dead ? T.SubText : null }).Concat(C.Links.Select(l => new TRow(l, W("공유 링크"), l.Path, l.User, Cut(l.Expires), W("{0}번", l.Count) + (l.Max > 0 ? " / " + l.Max : ""), W(l.Dead ? "끝남" : "켜짐")) { Fore = l.Dead ? T.SubText : null }))); Fill();
            async void Off() { var sel = list.SelectedRows.Select(r => r.Tag).ToList(); if (sel.Count == 0) { Toast("목록에서 끊을 것을 고르세요."); return; } if (!await Dialogs.Confirm(this, "이 주소를 끊을까요? 주소를 받은 사람은 더 이상 쓸 수 없습니다. 이미 받은 파일은 그대로 있습니다.", "끊기", "취소", true)) return; foreach (var x in sel) if (x is DropLink d) DropLink.Remove(d.Id); else if (x is ShareLink l) ShareLink.Remove(l.Id); Fill(); }
            return FillPage("링크 · 받기함", "받기함은 계정이 없는 사람이 주소만으로 파일을 올리는 자리입니다. 안에 무엇이 있는지 보이지 않고, 있던 파일을 덮지 않습니다. 내려받는 공유 링크는 웹 화면에서 만듭니다.", list, L.Row(new TButton("받기함 만들기…", BtnKind.Primary, "plus", async () => { await Try(NewDrop); Fill(); }), new TButton("주소 끊기", BtnKind.Normal, "trash", Off), C.Web ? null : new TButton("웹 서버 켜기", BtnKind.Normal, "globe", () => { C.Web = true; Apply_(); RefreshPage(); }), C.Web ? null : L.Text("링크와 받기함은 웹 서버가 켜져 있어야 열립니다.", true)));
        }
        async Task NewDrop()
        {
            var dirs = C.Users.Where(u => u.Active).SelectMany(u => u.Mounts.Where(m => m.Write).Select(m => (u, m))).ToList(); if (dirs.Count == 0) { await Dialogs.Info(this, "먼저 쓰기를 허용한 폴더가 있는 사용자를 만드세요. 받은 파일은 그 폴더에 들어갑니다."); return; } int[] ds = { 1, 3, 7, 30, 90 };
            var where = new TCombo(400, dirs.Select(x => (object)I18n.Keep(x.u.Name + " — " + x.m.Name + "  (" + Tilde(x.m.Path) + ")")).ToArray()) { SelectedIndex = 0 }; TInput sub = new(300, W("(폴더 그대로)")), title = new(400, W("예: 사진을 여기에 올려 주세요")); var days = new TCombo(150, ds.Select(d => (object)W("{0}일", d)).ToArray()) { SelectedIndex = 2 }; var gb = new TNumber(1, 10000, 2, 110);
            if (await Dialogs.Custom(this, "받기함 만들기", null, new[] { "만들기", "취소" }, b => b.Body.Children.Add(new TCard().Row("받을 폴더", where).Row("그 안의 폴더 (없으면 만듦)", sub).Row("올리는 사람에게 보일 글", title).Row("언제까지", days).Row("모두 합쳐 (GB)", gb)), 660) != 0) return; var (us, mo) = dirs[Math.Max(0, where.SelectedIndex)]; string url;
            try { var fs = us.Fs(); string v = us.Mounts.Count == 1 ? "/" : "/" + mo.Name; foreach (var part in RPath.Norm(sub.Text?.Trim()).Split('/').Where(x => x.Length > 0)) { v = Vfs.Join(v, part); var q = fs.Resolve(v); if (fs.Stat(q) == null) fs.Mkdir(q); } if (fs.Stat(fs.Resolve(v))?.IsDir != true) throw new VfsException(VErr.NoSuchFile, W("폴더가 없습니다: {0}", v)); url = Program.WebBase() + "/d/" + DropLink.Create(us.Name, v, title.Text, ds[Math.Max(0, days.SelectedIndex)], (int)gb.Value * 1024, out _); } catch (VfsException e) { await Dialogs.Error(this, e.Message); return; }
            await Dialogs.Custom(this, "받기함을 만들었습니다", W("이 주소를 보내 주세요. 주소는 지금만 보입니다.") + (C.LanOnly ? "\n" + W("지금은 같은 네트워크에서만 열립니다 (서버 › 보안).") : ""), new[] { "닫기" }, b => { b.Body.Children.Add(L.Mono(url)); b.Body.Children.Add(new TButton("복사", BtnKind.Primary, "copy", () => { _ = NowApp.Copy(url); Toast("복사했습니다"); })); }, 620);
            if (!C.Web && await Dialogs.Confirm(this, "웹 서버가 꺼져 있어 아직 열리지 않습니다. 지금 켤까요?", "켜기", "나중에")) { Hub.Update(c => c.Web = true); Apply_(); RefreshPage(); }
        }

        // ───────────── 앞의 버전 ─────────────
        TCard KeepCard()
        {
            var c = new TCard("앞의 버전 · 디스크", "접속한 기기가 덮거나 지운 파일의 앞의 내용을 공유 폴더 안 숨은 폴더에 남깁니다. 잘못 덮었거나 지웠을 때 웹 화면과 SyncPier 에서 되돌릴 수 있습니다."); void N(string label, int now, int max, Action<int> set, int min = 1) { var n = new TNumber(min, max, now, 130); n.LostFocus += (x, e) => { if ((int)n.Value != now) { now = (int)n.Value; set(now); Apply_(); } }; c.Row(label, n); }
            c.Full(Sw("덮이거나 지워진 파일의 앞의 버전 남기기", C.Versions, v => { C.Versions = v; Apply_(); })); N("남기는 날 수", C.VersionsDays, 3650, v => C.VersionsDays = v); N("파일마다 몇 개까지", C.VersionsCount, 1000, v => C.VersionsCount = v); N("디스크의 몇 % 까지", C.VersionsPercent, 50, v => C.VersionsPercent = v);
            var size = L.Text("", true); var clear = new TButton("모두 비우기…", BtnKind.Ghost, "trash") { IsVisible = false }; async void Show_() { var (k, b) = await Task.Run(() => Shot.On ? (38, 1_288_490_188L) : Versions.Size()); clear.IsVisible = k > 0; size.Text = k == 0 ? "" : W("지금 {0}개, {1}", k, Size(b)); } Show_(); clear.Click += async (s, e) => { if (!await Dialogs.Confirm(this, "남겨 둔 앞의 버전을 모두 지울까요? 되돌릴 수 없습니다.", "모두 지우기", "취소", true)) return; await Task.Run(() => Versions.CleanAll(true)); Show_(); }; c.Full(L.Row(clear, size));
            c.Full(L.Text("파일을 열어 일부만 고쳐 쓰는 프로그램과 이 컴퓨터에서 직접 바꾼 것은 남지 않습니다.", true)); N("디스크에 남겨 둘 공간 (MB)", C.KeepFreeMB, 10_000_000, v => C.KeepFreeMB = v, 0); c.Full(L.Text("디스크에 이만큼 남으면 올리기를 멈춥니다. 작은 디스크는 전체의 5% 까지만 남깁니다. 0 = 끝까지 씀.", true)); return c;
        }
        async Task OldVersions(string path, bool gone)
        {
            var ses = _s; if (ses == null) return; bool on = false, write = false; var l = await Task.Run(() => ses.Use(r => (r as NowRemote)?.Versions(path, gone, out on, out write))); if (l == null) { await Dialogs.Info(this, "앞의 버전은 NOW 로 접속한 SyncPier 1.4.0 부터 볼 수 있습니다."); return; } if (l.Count == 0) { await Dialogs.Info(this, on ? "남은 것이 없습니다." : "이 서버는 앞의 버전을 남기지 않습니다. 서버 쪽 SyncPier 에서 켤 수 있습니다."); return; }
            var list = new TList { Height = 280, Width = 620 }; if (gone) list.Col("이름", 250); list.Col("때", 160).Col("크기", 100, 1).Col(Who, 90); list.SetRows(l.Select(x => new TRow(x, (gone ? new[] { x.Name } : Array.Empty<string>()).Concat(new[] { x.At.ToString("yyyy-MM-dd HH:mm"), Size(x.Size), x.User }).ToArray()))); int r0 = await Dialogs.Custom(this, gone ? W("지운 파일") : W("앞의 버전 — {0}", RPath.Name(path)), gone ? "되돌리면 이 폴더에 다시 나타납니다." : "되돌리면 지금 파일도 앞의 버전으로 남습니다.", new[] { "되돌리기", "받기…", "닫기" }, b => b.Body.Children.Add(list), 680); if (r0 is not (0 or 1)) return;
            var pick = list.SelectedRows.FirstOrDefault()?.Tag as NowRemote.Old ?? (l.Count == 1 ? l[0] : null); if (pick == null) { await Dialogs.Info(this, "목록에서 하나를 고르세요."); await OldVersions(path, gone); return; } string full = gone ? RPath.Join(path, pick.Name) : path;
            if (r0 == 0) { if (!write) { await Dialogs.Error(this, "이 폴더는 읽기 전용이라 되돌릴 수 없습니다. '받기' 로 받을 수 있습니다."); return; } await Remote_(r => ((NowRemote)r).Restore(full, pick.Id)); Toast("되돌렸습니다"); return; }
            if (await Files.Save(this, "받기…", RPath.Name(full), _ldir) is not { } to) return; await Dialogs.Progress(this, "받는 중", (say, ct) => Task.Run(() => { long n = 0; string tmp = to + ".part"; using (var c = (NowRemote)ses.NewConnection()) using (var f = new FileStream(tmp, FileMode.Create)) c.GetOld(full, pick.Id, f, k => say((n += k) / (double)Math.Max(1, pick.Size), Size(n)), ct); Nix.Rename(tmp, to); })); FillLocal();
        }
    }
}

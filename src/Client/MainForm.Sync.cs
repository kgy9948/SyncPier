// 파일 전송 쪽 화면: 양쪽 맞추기 · 맡겨 두기 · 앞의 버전(서버가 남긴 것)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;
using NowNet;
using SncClient;

namespace SNCNow
{
    public sealed partial class MainForm
    {
        // ═══════════ 맞추기 ═══════════
        static SyncPlan _plan; static string _planOf, _pairSel; static List<SyncPair> _demoPairs;
        static List<SyncPair> Pairs => _demo ? _demoPairs : SyncPairs.All();

        Control BuildSync()
        {
            var t = T.Cur; var all = Pairs; var cur = all.FirstOrDefault(x => x.Id == _pairSel) ?? all.FirstOrDefault(); _pairSel = cur?.Id; var plan = cur != null && _planOf == cur.Id ? _plan : null;
            var p = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(16)) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = t.Window };
            Header(head, "양쪽 맞추기", "내 폴더와 서버 폴더를 서로 같게 합니다(동기화). 무엇이 바뀌는지 먼저 보여 드리고, 덮거나 지우는 파일은 그 폴더의 .syncpier-kept 에 남겨 둡니다.");
            var pick = new TCombo(240, all.Select(x => (object)x.Name).ToArray()) { Enabled = all.Count > 0 }; if (cur != null) pick.SelectedIndex = all.IndexOf(cur);
            pick.SelectedIndexChanged += (s, e) => { _pairSel = all[pick.SelectedIndex].Id; BeginInvoke(new Action(RefreshPage)); };
            var look = new TButton("비교하기", plan == null ? BtnKind.Primary : BtnKind.Normal, "\uE721") { Enabled = cur != null }; var add = new TButton("새로…", all.Count == 0 ? BtnKind.Primary : BtnKind.Normal, "\uE710"); var edit = new TButton("편집…", BtnKind.Normal, "\uE70F") { Enabled = cur != null };
            var del = new TButton("지우기", BtnKind.Danger, "\uE74D") { Enabled = cur != null }; var kept = new TButton("남겨 둔 파일", BtnKind.Ghost) { Visible = cur != null && !_demo && Directory.Exists(Path.Combine(cur.Local, Sync.Kept)) };
            var row = L.Row(pick, look, add, edit, del, kept); row.Margin = new Padding(0, 0, 0, T.Dpi(6)); head.Controls.Add(row);
            if (cur != null) { var w = L.Text(cur.Local + "   ↔   " + cur.Site + "  " + cur.Remote + (cur.LastRun.Length > 0 ? "      " + I18n.F("마지막으로 맞춘 때 {0}", cur.LastRun) : ""), true, 1100); w.Margin = new Padding(0, 0, 0, T.Dpi(8)); head.Controls.Add(w); }
            if (plan != null && plan.Warnings.Count > 0)
            {
                var w = L.Text(string.Join("\n", plan.Warnings.Take(4).Select(x => "! " + x)) + (plan.Warnings.Count > 4 ? "\n… +" + (plan.Warnings.Count - 4) : ""), false, 1100); w.ForeColor = plan.Risky ? t.Danger : t.SubText; w.Margin = new Padding(0, 0, 0, T.Dpi(8)); head.Controls.Add(w);
            }
            var list = new TList { Sortable = true }; list.Col("할 일", 150).Col("이름", 430).Col("크기", 100, 1).Col("이유", 360); list.SetRowHeight(28);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; list.Dock = DockStyle.Fill; frame.Controls.Add(list);
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, BackColor = t.Window, Padding = new Padding(0, T.Dpi(10), 0, 0) };
            var go = new TButton("이대로 맞추기", BtnKind.Primary, "\uE895"); var change = new TButton("고른 것 바꾸기…", BtnKind.Normal); var sum = new Label { AutoSize = true, ForeColor = t.SubText, Margin = new Padding(T.Dpi(10), T.Dpi(8), 0, 0) };
            foot.Controls.AddRange(new Control[] { go, change, sum }); p.Controls.Add(frame); p.Controls.Add(foot); p.Controls.Add(head);

            Color? Tone(SyncItem i) => i.Error != null || i.Do == SyncDo.DelLocal || i.Do == SyncDo.DelRemote ? t.Danger : i.Do == SyncDo.Skip || i.Dir || i.Done ? (Color?)t.SubText : null;
            string Why(SyncItem i) => i.Error ?? (i.Done ? I18n.T("맞춤") + (i.Note.Length > 0 && i.Note.Contains("'") ? " — " + i.Note : "") : I18n.T(i.Note));
            void Fill()
            {
                list.SetRows((plan?.Items ?? new List<SyncItem>()).Select(i => new TRow(i, Program.SyncText(i.Do), i.Rel + (i.Dir ? "/" : ""), i.Dir ? "" : Fmt(i.Do == SyncDo.Down || i.LS < 0 ? i.RS : i.LS), Why(i)) { Fore = Tone(i) }.K((int)i.Do, i.Rel, Math.Max(i.LS, i.RS), i.Note)));
                int left = plan?.Items.Count(i => !i.Done && i.Do != SyncDo.Skip) ?? 0; go.Enabled = left > 0; change.Enabled = plan != null && plan.Items.Any(i => !i.Done);
                sum.Text = cur == null ? I18n.T("맞출 폴더를 만들어 주세요. 두 폴더가 처음에 달라도 괜찮습니다.") : plan == null ? I18n.T("'비교하기' 를 누르면 무엇이 다른지 봅니다. 아직 아무것도 바뀌지 않습니다.") : plan.Items.Count == 0 ? I18n.F("양쪽이 같습니다 (파일 {0}개).", plan.Same) : left == 0 && plan.Items.Any(i => i.Done) ? I18n.F("맞춤 {0}개 · 안 된 것 {1}개", plan.Items.Count(i => i.Done), plan.Items.Count(i => i.Error != null)) : Program.SyncSum(plan) + " · " + Fmt(plan.Bytes);
            }
            Fill();
            ContextMenuStrip Menu(List<SyncItem> sel)
            {
                var m = new ContextMenuStrip { Renderer = new TMenuRenderer() }; sel = sel.Where(i => !i.Done).ToList(); if (sel.Count == 0) return null;
                foreach (var d in sel.Select(i => (IEnumerable<SyncDo>)i.Choices).Aggregate((a, b) => a.Intersect(b)).ToList()) { var x = d; var mi = new ToolStripMenuItem(ChoiceText(d)) { Checked = sel.All(i => i.Do == x) }; mi.Click += (o, a) => { foreach (var i in sel) i.Do = x; Fill(); }; m.Items.Add(mi); }
                return m.Items.Count > 0 ? m : null;
            }
            list.RowMenu = r => { var sel = list.SelectedRows.Select(x => (SyncItem)x.Tag).ToList(); return Menu(sel.Contains((SyncItem)r.Tag) ? sel : new List<SyncItem> { (SyncItem)r.Tag }); };
            change.Click += (s, e) => { var sel = list.SelectedRows.Select(x => (SyncItem)x.Tag).ToList(); if (sel.Count == 0) { Dialogs.Info(this, "목록에서 바꿀 것을 고르세요. Ctrl · Shift 로 여럿을 고를 수 있습니다."); return; } Menu(sel)?.Show(change, new Point(0, change.Height)); };
            look.Click += (s, e) => { if (_demo) return; SyncLook(cur); RefreshPage(); };
            go.Click += (s, e) => { if (_demo) return; if (plan.Risky && !Dialogs.Confirm(this, plan.Warnings.FirstOrDefault() ?? "", "그래도 맞추기", "취소", true, I18n.T("많이 지우게 됩니다"))) return; SyncGo(cur, plan); RefreshPage(); };
            add.Click += (s, e) => { var x = new SyncPair(); if (EditPair(x)) { _pairSel = x.Id; RefreshPage(); } };
            edit.Click += (s, e) => { if (EditPair(cur)) { if (_planOf == cur.Id) _plan = null; RefreshPage(); } };
            del.Click += (s, e) => { if (_demo || !Dialogs.Confirm(this, I18n.F("'{0}' 맞추기를 지울까요? 폴더와 파일은 그대로 둡니다.", cur.Name), "지우기", "취소", true)) return; SyncPairs.Remove(cur); _pairSel = null; RefreshPage(); };
            kept.Click += (s, e) => Kit.Open(Path.Combine(cur.Local, Sync.Kept));
            return p;
        }
        static string ChoiceText(SyncDo d) => I18n.T(d == SyncDo.Up || d == SyncDo.MkRemote ? "내 PC 것을 서버로" : d == SyncDo.Down || d == SyncDo.MkLocal ? "서버 것을 내 PC 로" : d == SyncDo.DelLocal || d == SyncDo.RmLocal ? "내 PC 에서 지움 (남겨 둠)" : d == SyncDo.DelRemote || d == SyncDo.RmRemote ? "서버에서 지움 (남겨 둠)" : d == SyncDo.Both ? "둘 다 남김 (내 것은 새 이름으로)" : "그대로 둠");

        /// <summary>저장한 사이트로 연결 (비밀번호가 없으면 물음). 취소 · 실패면 null</summary>
        Session OpenSite(string name)
        {
            var s = Sites.Find(name)?.Clone(); if (s == null) { try { s = SncClient.Site.Parse(name); } catch (RemoteException) { } }
            if (s == null || s.Host.Length == 0) { Dialogs.Error(this, I18n.F("'{0}' 사이트가 없습니다. 사이트에서 다시 저장해 주세요.", name)); return null; }
            string pw = s.Password; if (pw == null && s.User.Length > 0 && !(s.Proto == "sftp" && SshKeys.Likely(s.KeyFile))) { pw = Dialogs.Input(this, I18n.F("{0} 의 비밀번호", s.User + "@" + s.Host), "", null, true); if (pw == null) return null; }
            Session r = null; Dialogs.Progress(this, I18n.F("{0} 에 연결하는 중", s.Name.Length > 0 ? s.Name : s.Host), (say, ct) => Task.Run(() => { say(-1, s.Host); var x = Session.Open(s, pw); if (ct.IsCancellationRequested) x.Dispose(); else r = x; })); return r;
        }
        void SyncLook(SyncPair pair)
        {
            _plan = null; using (var ses = OpenSite(pair.Site)) { if (ses == null) return; SyncPlan got = null; Dialogs.Progress(this, "비교하는 중", (say, ct) => Task.Run(() => { using (var y = new Sync(pair, ses)) got = y.Plan(x => say(-1, x), ct); })); _plan = got; _planOf = pair.Id; }
        }
        void SyncGo(SyncPair pair, SyncPlan plan)
        {
            using (var ses = OpenSite(pair.Site))
            {
                if (ses == null) return; long moved = 0, all = Math.Max(1, plan.Bytes); var sw = System.Diagnostics.Stopwatch.StartNew(); long last = -1000;
                Dialogs.Progress(this, "맞추는 중", (say, ct) => Task.Run(() =>
                {
                    using (var y = new Sync(pair, ses)) y.Run(plan, (d, n, name, b) => { long m = System.Threading.Interlocked.Add(ref moved, b); if (sw.ElapsedMilliseconds - System.Threading.Interlocked.Read(ref last) < 120 && d < n) return; System.Threading.Interlocked.Exchange(ref last, sw.ElapsedMilliseconds); say(Math.Min(1, (d / (double)Math.Max(1, n) + m / (double)all) / 2), d + " / " + n + "   " + Fmt(m) + "\n" + (name.Length > 60 ? "…" + name.Substring(name.Length - 60) : name)); }, ct);
                }));
            }
        }

        bool EditPair(SyncPair x)
        {
            var t = T.Cur; TInput name = null, local = null, remote = null, ex = null; TCombo site = null; var sites = Sites.Shown.Where(s => s.Proto != "smb" || s.Path.Length > 0).Select(s => s.Name).ToList(); if (x.Site.Length > 0 && !sites.Contains(x.Site)) sites.Add(x.Site);
            if (sites.Count == 0) { Dialogs.Info(this, "먼저 사이트를 하나 저장해 주세요 (사이트 › 추가)."); return false; }
            int r = Dialogs.Custom(this, x.Name.Length == 0 ? "맞출 폴더" : x.Name, null, new[] { "저장", "취소" }, b =>
            {
                Control Lab(string s) => new Label { Text = I18n.T(s), AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(2)) };
                name = new TInput(300); name.Box.Text = x.Name; local = new TInput(380); local.Box.Text = x.Local; remote = new TInput(380); remote.Box.Text = x.Remote; ex = new TInput(380); ex.Box.Text = x.Exclude; Cue(ex, "*.tmp; cache; ~$*");
                site = new TCombo(300, sites.Cast<object>().ToArray()); site.SelectedIndex = Math.Max(0, sites.IndexOf(x.Site));
                var br = new TButton("찾아보기…", BtnKind.Normal, "\uE838"); br.Click += (o, e) => { using (var d = new FolderBrowserDialog { SelectedPath = local.Box.Text }) if (d.ShowDialog(b) == DialogResult.OK) { local.Box.Text = d.SelectedPath; if (name.Box.Text.Length == 0) name.Box.Text = Path.GetFileName(d.SelectedPath); } };
                b.Body.Controls.Add(Lab("이름")); b.Body.Controls.Add(name); b.Body.Controls.Add(Lab("내 폴더")); b.Body.Controls.Add(L.Row(local, br)); b.Body.Controls.Add(Lab("사이트")); b.Body.Controls.Add(site);
                b.Body.Controls.Add(Lab("서버의 폴더 (있어야 합니다)")); b.Body.Controls.Add(remote); b.Body.Controls.Add(Lab("빼고 맞출 이름 (세미콜론으로 나눔, 없어도 됨)")); b.Body.Controls.Add(ex);
                b.CanClose = res =>
                {
                    if (res != 0) return true; var y = new SyncPair { Id = x.Id, Name = name.Box.Text.Trim(), Local = local.Box.Text.Trim(), Site = sites[Math.Max(0, site.SelectedIndex)], Remote = RPath.Norm(remote.Box.Text.Trim()) };
                    var bad = y.Local.Length == 0 ? I18n.T("내 폴더를 골라 주세요.") : SyncPairs.Bad(y); if (bad != null) { Dialogs.Error(b, bad); return false; } return true;
                };
            }, 620);
            if (r != 0 || _demo) return false;
            string nl = Path.GetFullPath(local.Box.Text.Trim()), ns = sites[Math.Max(0, site.SelectedIndex)], nr = RPath.Norm(remote.Box.Text.Trim());
            if (x.Local.Length > 0 && (nl != x.Local || ns != x.Site || nr != x.Remote)) { SyncPairs.Remove(x); x.Id = new SyncPair().Id; x.LastRun = ""; }   // 다른 폴더면 지난번 모습을 이어 쓰지 않음 (지운 것으로 잘못 알지 않게)
            x.Name = name.Box.Text.Trim(); x.Local = nl; x.Site = ns; x.Remote = nr; x.Exclude = ex.Box.Text.Trim(); SyncPairs.Put(x); return true;
        }

        // ═══════════ 맡겨 두기 ═══════════
        static List<LaterItem> _demoLater;
        Control BuildLater()
        {
            var t = T.Cur; var p = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(16)) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = t.Window };
            Header(head, "맡겨 두기", "상대 PC 나 NAS 가 꺼져 있어도 보낼 것을 맡겨 둡니다. SyncPier 가 켜져 있는 동안 상대가 보이면 저절로 보내고, 같은 이름이 있으면 덮지 않고 '(2)' 를 붙입니다.");
            var add = new TButton("맡기기…", BtnKind.Primary, "\uE710"); var now = new TButton("지금 보내 보기", BtnKind.Normal, "\uE724"); var again = new TButton("다시 시도", BtnKind.Normal, "\uE72C"); var del = new TButton("지우기", BtnKind.Danger, "\uE74D"); var clear = new TButton("보낸 것 치우기", BtnKind.Normal);
            var tools = L.Row(add, now, again, del, clear); tools.Margin = new Padding(0, 0, 0, T.Dpi(10)); head.Controls.Add(tools);
            var list = new TList { Sortable = false }; list.Col("상태", 110).Col("파일", 220).Col("보낼 곳", 210).Col("맡긴 때", 130).Col("내용", 250); list.SetRowHeight(30);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; list.Dock = DockStyle.Fill; frame.Controls.Add(list);
            var note = new Label { Dock = DockStyle.Bottom, Height = T.Fh(30), ForeColor = t.SubText, BackColor = t.Window, TextAlign = ContentAlignment.MiddleLeft }; p.Controls.Add(frame); p.Controls.Add(note); p.Controls.Add(head);
            string Info(LaterItem x)
            {
                if (x.Id == Later.Current) { var j = Later.Now?.Snapshot().Where(y => !y.IsDir).ToList(); if (j != null && j.Count > 0) return Fmt(j.Sum(y => y.Done)) + " / " + Fmt(j.Sum(y => y.Size)); }
                return x.State == "done" ? I18n.F("{0} · 파일 {1}개 · {2}", x.Ended, x.Files, Fmt(x.Bytes)) : x.Error;
            }
            void Fill()
            {
                var l = _demo ? _demoLater : Later.All(); list.SetRows(l.Select(x => new TRow(x, Program.LaterText(x), x.Title, x.Site + "  " + x.Remote, x.Created, Info(x)) { Fore = x.State == "fail" ? t.Danger : x.State == "done" ? (Color?)t.SubText : null }));
                now.Enabled = l.Any(x => x.Waiting); again.Enabled = l.Any(x => x.State == "fail"); del.Enabled = l.Count > 0; clear.Enabled = l.Any(x => x.State == "done"); note.Text = l.Count == 0 ? I18n.T("맡겨 둔 것이 없습니다.") : l.Any(x => x.Waiting) ? I18n.T("1분마다 상대가 켜졌는지 봅니다. 파일은 그 자리에 두세요 — 보낼 때의 내용이 갑니다.") : "";
            }
            List<LaterItem> Sel() => list.SelectedRows.Select(r => (LaterItem)r.Tag).ToList();
            add.Click += (s, e) => { if (AddLater(null)) Fill(); };
            now.Click += async (s, e) => { if (_demo) return; now.Enabled = false; int n = 0; try { n = await Task.Run(() => Later.Pass(null)); } catch (Exception ex) { Dialogs.Error(this, ex.Message); } if (IsDisposed || list.IsDisposed) return; Fill(); if (n == 0 && Later.AnyWaiting) Banner(I18n.T("아직 상대가 보이지 않습니다. 켜지면 저절로 보냅니다."), ("닫기", () => Banner(null), false)); };
            again.Click += (s, e) => { foreach (var x in Sel().Concat((Sel().Count == 0 && !_demo ? Later.All() : new List<LaterItem>())).Where(x => x.State == "fail")) Later.Again(x.Id); Fill(); };
            del.Click += (s, e) => { var l = Sel(); if (_demo) return; if (l.Count == 0) { Dialogs.Info(this, "지울 것을 고르세요."); return; } foreach (var x in l) Later.Remove(x.Id); Fill(); SyncTray(); };
            clear.Click += (s, e) => { if (_demo) return; Later.ClearDone(); Fill(); };
            Fill(); _onSecond = () => { if (_demo || list.SelectedRows.Any() && Later.Current.Length == 0) return; Fill(); }; return p;
        }
        bool AddLater(List<string> paths)
        {
            var t = T.Cur; var sites = Sites.All.Where(s => !s.Auto).ToList(); if (_demo) sites = Sites.Shown; if (sites.Count == 0) { Dialogs.Info(this, "먼저 보낼 곳을 사이트로 저장해 주세요 (사이트 › 추가). 비밀번호도 저장해 두어야 저절로 보낼 수 있습니다."); return false; }
            TCombo site = null; TInput remote = null; Label what = null; var files = new List<string>(paths ?? new List<string>());
            int r = Dialogs.Custom(this, "맡겨 두기", null, new[] { "맡기기", "취소" }, b =>
            {
                Control Lab(string s) => new Label { Text = I18n.T(s), AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(2)) };
                what = L.Text("", true, 540); void Show_() => what.Text = files.Count == 0 ? I18n.T("아직 고르지 않았습니다.") : string.Join("\n", files.Take(6)) + (files.Count > 6 ? "\n… +" + (files.Count - 6) : ""); Show_();
                var bf = new TButton("파일 더하기…", BtnKind.Normal, "\uE8A5"); bf.Click += (o, e) => { using (var d = new OpenFileDialog { Multiselect = true }) if (d.ShowDialog(b) == DialogResult.OK) { files.AddRange(d.FileNames.Except(files)); Show_(); } };
                var bd = new TButton("폴더 더하기…", BtnKind.Normal, "\uE838"); bd.Click += (o, e) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(b) == DialogResult.OK && !files.Contains(d.SelectedPath)) { files.Add(d.SelectedPath); Show_(); } };
                site = new TCombo(320, sites.Select(s => (object)s.Name).ToArray()); remote = new TInput(320); void Path_() { var s = sites[Math.Max(0, site.SelectedIndex)]; remote.Box.Text = s.Path.Length > 0 && s.Proto != "dav" && s.Proto != "davs" ? RPath.Norm(s.Path) : "/"; } Path_(); site.SelectedIndexChanged += (o, e) => Path_();
                b.Body.Controls.Add(Lab("보낼 것")); b.Body.Controls.Add(L.Row(bf, bd)); b.Body.Controls.Add(what); b.Body.Controls.Add(Lab("보낼 곳")); b.Body.Controls.Add(site); b.Body.Controls.Add(Lab("서버의 폴더")); b.Body.Controls.Add(remote);
                b.CanClose = res =>
                {
                    if (res != 0) return true; if (files.Count == 0) { Dialogs.Error(b, "보낼 파일이나 폴더를 고르세요."); return false; }
                    var s = sites[Math.Max(0, site.SelectedIndex)]; if (s.User.Length > 0 && s.PassEnc.Length == 0 && !(s.Proto == "sftp" && SshKeys.Likely(s.KeyFile)) && s.Proto != "smb") { Dialogs.Error(b, "이 사이트에는 비밀번호가 저장되어 있지 않아 저절로 보낼 수 없습니다. 사이트 편집에서 저장해 주세요."); return false; }
                    return true;
                };
            }, 600);
            if (r != 0 || _demo) return false; Later.Add(sites[Math.Max(0, site.SelectedIndex)].Name, remote.Box.Text.Trim(), files); SyncTray(); return true;
        }
        static bool _laterOn;
        /// <summary>앱에서 한 번: 기다리는 것이 있으면 시작하고, 끝나면 알림</summary>
        static void HookLater()
        {
            if (_laterOn || _demo) return; _laterOn = true;
            Later.Ended += x => { var f = Cur; if (f == null || f.IsDisposed || !f.IsHandleCreated) return; f.BeginInvoke(new Action(() => { string s = x.State == "done" ? I18n.F("맡겨 둔 '{0}' 을(를) {1} 에 보냈습니다.", x.Title, x.Site) : I18n.F("맡겨 둔 '{0}' 을(를) 보내지 못했습니다: {1}", x.Title, x.Error); if (f.Visible) f.Banner(s, ("보기", () => { f.Banner(null); f.ShowPage("later"); }, true), ("닫기", () => f.Banner(null), false)); else if (_tray != null && _tray.Visible) _tray.ShowBalloonTip(5000, "SyncPier", s, x.State == "done" ? ToolTipIcon.Info : ToolTipIcon.Warning); SyncTray(f.Visible); })); };
            Later.Start();
        }

        // ═══════════ 서버가 남긴 앞의 버전 (NOW) ═══════════
        void OldVersions(string path, bool gone)
        {
            var ses = _sess; if (ses == null || _demo) return; List<NowRemote.Old> l = null; bool on = false, write = false;
            try { l = ses.Use(r => (r as NowRemote)?.Versions(path, gone, out on, out write)); } catch (Exception ex) { Dialogs.Error(this, ex.Message); return; }
            if (l == null) { Dialogs.Info(this, "앞의 버전은 NOW 로 접속한 SyncPier 1.4.0 부터 볼 수 있습니다."); return; }
            if (l.Count == 0) { Dialogs.Info(this, on ? "남은 것이 없습니다." : "이 서버는 앞의 버전을 남기지 않습니다. 서버 PC 의 SyncPier 설정 › 보안에서 켤 수 있습니다."); return; }
            TList list = null; NowRemote.Old pick = null;
            int r0 = Dialogs.Custom(this, gone ? I18n.T("지운 파일") : I18n.F("앞의 버전 — {0}", RPath.Name(path)), I18n.T(gone ? "되돌리면 이 폴더에 다시 나타납니다." : "되돌리면 지금 파일도 앞의 버전으로 남습니다."), new[] { "되돌리기", "받기…", "닫기" }, b =>
            {
                list = new TList { Sortable = true, Width = T.Dpi(620), Height = T.Dpi(260) }; if (gone) list.Col("이름", 250); list.Col("때", 160).Col("크기", 100, 1).Col("사용자", 100); list.SetRowHeight(28);
                list.SetRows(l.Select(x => new TRow(x, (gone ? new[] { x.Name } : new string[0]).Concat(new[] { x.At.ToString("yyyy-MM-dd HH:mm"), Fmt(x.Size), x.User }).ToArray()))); b.Body.Controls.Add(list);
                b.CanClose = res => { if (res != 0 && res != 1) return true; pick = list.SelectedRows.FirstOrDefault()?.Tag as NowRemote.Old ?? (l.Count == 1 ? l[0] : null); if (pick == null) { Dialogs.Info(b, "목록에서 하나를 고르세요."); return false; } if (res == 0 && !write) { Dialogs.Error(b, "이 폴더는 읽기 전용이라 되돌릴 수 없습니다. '받기' 로 받을 수 있습니다."); return false; } return true; };
            }, 680);
            if (pick == null || r0 > 1 || r0 < 0) return; string full = gone ? RPath.Join(path, pick.Name) : path;
            if (r0 == 0) { try { ses.Use(r => ((NowRemote)r).Restore(full, pick.Id)); LoadRemote(_remote); } catch (Exception ex) { Dialogs.Error(this, ex.Message); } return; }
            using (var d = new SaveFileDialog { FileName = Transfers.SafeName(RPath.Name(full)), InitialDirectory = Directory.Exists(_local) ? _local : null })
                if (d.ShowDialog(this) == DialogResult.OK) Dialogs.Progress(this, "받는 중", (say, ct) => Task.Run(() => { long n = 0; string tmp = d.FileName + ".part"; using (var c = (NowRemote)ses.NewConnection()) using (var f = new FileStream(tmp, FileMode.Create)) c.GetOld(full, pick.Id, f, k => say((n += k) / (double)Math.Max(1, pick.Size), Fmt(n)), ct); if (File.Exists(d.FileName)) File.Delete(d.FileName); File.Move(tmp, d.FileName); }));
        }

        static void DemoSync()
        {
            _demoPairs = new List<SyncPair> { new SyncPair { Id = "demo1", Name = "Work", Local = @"D:\Work", Site = "STUDIO", Remote = "/Work", LastRun = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd HH:mm") }, new SyncPair { Id = "demo2", Name = "Photos", Local = @"D:\Photos", Site = "NAS", Remote = "/media/Photos" } };
            var c = new[] { SyncDo.Up, SyncDo.Down, SyncDo.Skip }; _planOf = "demo1"; _plan = new SyncPlan { Same = 1204 };
            void A(SyncDo d, string rel, long l, long r, string note = "") => _plan.Items.Add(new SyncItem { Do = d, Rel = rel, LS = l, RS = r, Note = note, Choices = d == SyncDo.Both ? new[] { SyncDo.Both, SyncDo.Up, SyncDo.Down, SyncDo.Skip } : d == SyncDo.DelLocal ? new[] { SyncDo.DelLocal, SyncDo.Up, SyncDo.Skip } : c });
            A(SyncDo.Up, "2027/poster-final.psd", 184_320_512, 181_022_720); A(SyncDo.Up, "2027/storyboard.pdf", 831_488, -1); A(SyncDo.Down, "Audio/narration-take3.wav", -1, 52_428_844); A(SyncDo.Down, "notes.txt", 3_912, 4_208); A(SyncDo.Both, "budget.xlsx", 48_112, 49_870, "양쪽에서 모두 바뀌었습니다"); A(SyncDo.DelLocal, "Old/draft-01.psd", 92_274_688, -1, "서버에서 지웠습니다"); A(SyncDo.DelRemote, "Old/draft-02.psd", -1, 90_177_536, "여기서 지웠습니다");
            _demoLater = new List<LaterItem> { new LaterItem { Site = "LAPTOP", Remote = "/Inbox", Paths = new List<string> { @"D:\Work\2027\poster-final.psd", "b" }, Created = DateTime.Now.AddMinutes(-40).ToString("yyyy-MM-dd HH:mm") }, new LaterItem { Site = "NAS", Remote = "/media/Backup", Paths = new List<string> { @"D:\Photos\2026 Jeju" }, Created = DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd HH:mm"), State = "done", Ended = DateTime.Now.AddHours(-9).ToString("yyyy-MM-dd HH:mm"), Files = 214, Bytes = 1_932_735_283 } };
        }
    }
}

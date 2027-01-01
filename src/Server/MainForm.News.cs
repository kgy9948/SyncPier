// 서버 쪽 화면: 누가 들어왔나 · 링크와 받기함 · 앞의 버전 설정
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
        // ═══════════ 누가 왔나 ═══════════
        static List<Visit> _demoVisits; static int _visitDays = 30;
        Control BuildVisits()
        {
            var t = T.Cur; var p = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(16)) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = t.Window };
            Header(head, "누가 왔나", "활동 기록을 사용자와 주소로 묶어 보여 줍니다. 처음 보는 주소와 비밀번호를 틀린 주소를 살펴보세요.");
            int[] ds = { 1, 7, 30, 90 }; var pick = new TCombo(150, ds.Select(d => (object)I18n.F("최근 {0}일", d)).ToArray()); pick.SelectedIndex = Math.Max(0, Array.IndexOf(ds, _visitDays));
            var block = new TButton("이 주소 막기…", BtnKind.Danger); var free = new TButton("막힌 주소 풀기…", BtnKind.Normal); var tools = L.Row(pick, block, free); tools.Margin = new Padding(0, 0, 0, T.Dpi(10)); head.Controls.Add(tools);
            var list = new TList { Sortable = true }; list.Col("사용자", 130).Col("주소", 200).Col("처음", 140).Col("마지막", 140).Col("한 일", 420); list.SetRowHeight(28);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; list.Dock = DockStyle.Fill; frame.Controls.Add(list);
            var note = new Label { Dock = DockStyle.Bottom, Height = T.Fh(30), ForeColor = t.SubText, BackColor = t.Window, TextAlign = ContentAlignment.MiddleLeft }; p.Controls.Add(frame); p.Controls.Add(note); p.Controls.Add(head);
            void Fill()
            {
                int d = ds[Math.Max(0, pick.SelectedIndex)]; _visitDays = d; Task.Run(() => (_demo ? _demoVisits : Visits.Read(d), _demo ? new Dictionary<string, DateTime>() : BanFile.Read())).ContinueWith(x => Ui(() =>
                {
                    if (list.IsDisposed || x.IsFaulted) return; var (l, bans) = x.Result;
                    list.SetRows(l.Select(v => new TRow(v, v.Came || v.User.Length > 0 ? v.User : I18n.T("들어오지 못함"), v.Address + (v.New ? "   ● " + I18n.T("새 주소") : ""), v.First.ToString("yyyy-MM-dd HH:mm"), v.Last.ToString("yyyy-MM-dd HH:mm"), Program.VisitText(v)) { Fore = !v.Came && v.Fails > 0 ? t.Danger : v.New ? (Color?)t.Accent : null }.K(v.User, v.Address, v.First, v.Last, v.Logins + v.Fails)));
                    free.Enabled = bans.Count > 0; note.Text = bans.Count > 0 ? I18n.T("지금 막힌 주소") + ": " + string.Join(", ", bans.Take(6).Select(b => BanFile.Show(b.Key) + " (" + I18n.F("{0} 까지", b.Value.ToLocalTime().ToString("HH:mm")) + ")")) : l.Count == 0 ? I18n.T("기록이 없습니다.") : I18n.T("비밀번호를 8번 틀린 주소는 15분 동안 저절로 막힙니다.");
                }));
            }
            pick.SelectedIndexChanged += (s, e) => Fill();
            free.Click += (s, e) =>
            {
                var m = BanFile.Read(); var k = m.Keys.ToList(); if (k.Count == 0) { Fill(); return; } int i = Dialogs.Pick(this, "어느 주소를 풀까요?", new[] { I18n.T("모두") }.Concat(k.Select(BanFile.Show)).ToList(), 0, I18n.T("막힌 주소 풀기")); if (i < 0) return;
                if (i == 0) m.Clear(); else m.Remove(k[i - 1]); BanFile.Write(m); Hub.LoadBans(); Fill();
            };
            block.Click += (s, e) =>
            {
                var v = list.SelectedRows.FirstOrDefault()?.Tag as Visit; if (v == null) { Dialogs.Info(this, "목록에서 막을 주소를 고르세요."); return; } if (_demo) return;
                if (v.Address == "127.0.0.1" || v.Address == "::1") { Dialogs.Info(this, "이 PC 자신의 주소는 막지 않습니다."); return; }
                if (!Dialogs.Confirm(this, I18n.F("{0} 에서 오는 연결을 모두 막을까요? 지금 연결도 끊깁니다. 설정 › 보안 › 차단 주소에서 풀 수 있습니다.", v.Address), "막기", "취소", true)) return;
                Hub.Update(c => c.DenyIps = IpList.Normalize(c.DenyIps + ", " + v.Address)); foreach (var x in Hub.Sessions.Values.Where(x => x.Remote.StartsWith(v.Address + ":")).ToList()) try { x.Kick?.Invoke(); } catch { }
                Banner(I18n.F("{0} 을(를) 막았습니다.", v.Address), ("닫기", () => Banner(null), false));
            };
            Fill(); return p;
        }

        // ═══════════ 링크 · 받기함 ═══════════
        Control BuildLinks()
        {
            var t = T.Cur; var p = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(16)) };
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = t.Window };
            Header(head, "링크 · 받기함", "받기함은 계정이 없는 사람이 주소만으로 파일을 올리는 자리입니다. 안에 무엇이 있는지 보이지 않고, 있던 파일을 덮지 않습니다. 내려받는 공유 링크는 웹 화면에서 만듭니다.");
            var add = new TButton("받기함 만들기…", BtnKind.Primary, "\uE710"); var off = new TButton("주소 끊기", BtnKind.Danger, "\uE74D"); var web = new TButton("웹 서버 켜기", BtnKind.Normal) { Visible = !Hub.Config.Web }; var tools = L.Row(add, off, web, L.Text(Hub.Config.Web ? "" : I18n.T("링크와 받기함은 웹 서버가 켜져 있어야 열립니다."), true, 500)); tools.Margin = new Padding(0, 0, 0, T.Dpi(10)); head.Controls.Add(tools);
            var list = new TList { Sortable = true }; list.Col("종류", 100).Col("폴더 · 파일", 300).Col("사용자", 100).Col("기한", 140).Col("받은 것", 190).Col("상태", 80); list.SetRowHeight(28);
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; list.Dock = DockStyle.Fill; frame.Controls.Add(list); p.Controls.Add(frame); p.Controls.Add(head);
            void Fill()
            {
                var c = Hub.Config; var rows = c.Drops.Select(d => new TRow(d, I18n.T("받기함"), (d.Title.Length > 0 ? d.Title + " — " : "") + d.Path, d.User, d.Expires.Length > 16 ? d.Expires.Substring(0, 16) : d.Expires, I18n.F("{0}개", d.Files) + " · " + Kit.Size(d.Bytes) + " / " + Kit.Size((double)d.MaxMB * 1048576), I18n.T(d.Dead ? "끝남" : "켜짐")) { Fore = d.Dead ? (Color?)t.SubText : null })
                    .Concat(c.Links.Select(l => new TRow(l, I18n.T("공유 링크"), l.Path, l.User, l.Expires.Length > 16 ? l.Expires.Substring(0, 16) : "-", I18n.F("{0}번", l.Count) + (l.Max > 0 ? " / " + l.Max : ""), I18n.T(l.Dead ? "끝남" : "켜짐")) { Fore = l.Dead ? (Color?)t.SubText : null })).ToList(); list.SetRows(rows); off.Enabled = rows.Count > 0;
            }
            web.Click += (s, e) => { if (_demo) return; Hub.Config.Web = true; Hub.Config.Save(); Servers.Apply(); RefreshPage(); };
            off.Click += (s, e) =>
            {
                var sel = list.SelectedRows.Select(r => r.Tag).ToList(); if (sel.Count == 0) { Dialogs.Info(this, "목록에서 끊을 것을 고르세요."); return; } if (_demo || !Dialogs.Confirm(this, "이 주소를 끊을까요? 주소를 받은 사람은 더 이상 쓸 수 없습니다. 이미 받은 파일은 그대로 있습니다.", "끊기", "취소", true)) return;
                foreach (var x in sel) if (x is DropLink d) DropLink.Remove(d.Id); else if (x is ShareLink l) ShareLink.Remove(l.Id); Fill();
            };
            add.Click += (s, e) => { if (NewDrop()) Fill(); };
            Fill(); int seen = Seen(); int Seen() => Hub.Config.Drops.Sum(d => d.Files + 1) + Hub.Config.Links.Sum(l => l.Count + 1); _onSecond = () => { int n = Seen(); if (n != seen) { seen = n; Fill(); } }; return p;
        }
        bool NewDrop()
        {
            var t = T.Cur; var dirs = Hub.Config.Users.Where(u => u.Active).SelectMany(u => u.Mounts.Where(m => m.Write).Select(m => (u, m))).ToList(); if (dirs.Count == 0) { Dialogs.Info(this, "먼저 읽기 · 쓰기로 내준 폴더가 있는 사용자를 만드세요. 받은 파일은 그 폴더에 들어갑니다."); return false; }
            TCombo where = null, days = null; TInput sub = null, title = null; TNumber gb = null; int[] ds = { 1, 3, 7, 30, 90 };
            int r = Dialogs.Custom(this, "받기함 만들기", null, new[] { "만들기", "취소" }, b =>
            {
                Control Lab(string s) => new Label { Text = I18n.T(s), AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(2)) };
                where = new TCombo(420, dirs.Select(x => (object)(x.u.Name + " — " + x.m.Name + "  (" + x.m.Path + ")")).ToArray()); sub = new TInput(300); Cue(sub, I18n.T("(폴더 그대로)")); title = new TInput(420); Cue(title, I18n.T("예: 사진을 여기에 올려 주세요")); days = new TCombo(150, ds.Select(d => (object)I18n.F("{0}일", d)).ToArray()); days.SelectedIndex = 2; gb = new TNumber(1, 10000, 110) { Value = 2 };
                b.Body.Controls.Add(Lab("받을 폴더")); b.Body.Controls.Add(where); b.Body.Controls.Add(Lab("그 안의 폴더 (없으면 만듦)")); b.Body.Controls.Add(sub); b.Body.Controls.Add(Lab("올리는 사람에게 보일 글")); b.Body.Controls.Add(title); b.Body.Controls.Add(Lab("언제까지 · 모두 합쳐 얼마까지")); b.Body.Controls.Add(L.Row(days, gb, L.Text("GB", true)));
            }, 560);
            if (r != 0 || _demo) return false; var (us, mo) = dirs[Math.Max(0, where.SelectedIndex)];
            try
            {
                var fs = us.Fs(); string v = us.Mounts.Count == 1 ? "/" : "/" + mo.Name; foreach (var part in RPath.Norm(sub.Box.Text.Trim()).Split('/').Where(x => x.Length > 0)) { v = Vfs.Join(v, part); var q = fs.Resolve(v); if (fs.Stat(q) == null) fs.Mkdir(q); }
                if (fs.Stat(fs.Resolve(v))?.IsDir != true) { Dialogs.Error(this, I18n.F("폴더가 없습니다: {0}", v)); return false; }
                var url = Program.WebBase() + "/d/" + DropLink.Create(us.Name, v, title.Box.Text, ds[Math.Max(0, days.SelectedIndex)], (int)gb.Value * 1024, out _); TInput box = null;
                Dialogs.Custom(this, "받기함을 만들었습니다", I18n.T("이 주소를 보내 주세요. 주소는 지금만 보입니다.") + (Hub.Config.LanOnly ? "\n" + I18n.T("지금은 같은 네트워크에서만 열립니다 (설정 › 보안).") : ""), new[] { "닫기" }, b => { box = new TInput(430); box.Box.Text = url; box.Box.ReadOnly = true; var copy = new TButton("복사", BtnKind.Primary, "\uE8C8"); copy.Click += (s, e) => { try { Clipboard.SetText(url); copy.Text = I18n.T("복사했습니다"); } catch { } }; b.Body.Controls.Add(L.Row(box, copy)); }, 620);
                if (!Hub.Config.Web && Dialogs.Confirm(this, "웹 서버가 꺼져 있어 아직 열리지 않습니다. 지금 켤까요?", "켜기", "나중에")) { Hub.Update(c => c.Web = true); Servers.Apply(); RefreshPage(); } return true;
            }
            catch (Exception ex) { Dialogs.Error(this, VfsException.From(ex).Message); return false; }
        }

        // ═══════════ 설정 › 앞의 버전 · 디스크 ═══════════
        void BuildKeepSettings(FlowLayoutPanel f)
        {
            var c = Hub.Config; var card = new TCard("앞의 버전", "접속한 기기가 덮거나 지운 파일의 앞의 내용을 공유 폴더 안 숨은 폴더에 남깁니다. 잘못 덮었거나 지웠을 때 웹 화면과 SyncPier 에서 되돌릴 수 있습니다.");
            var on = new TCheck("덮이거나 지워진 파일의 앞의 버전 남기기") { Checked = c.Versions }; TNumber N(int v, int max) => new TNumber(1, max, T.Dpi(96)) { Value = v }; var d = N(c.VersionsDays, 3650); var n = N(c.VersionsCount, 1000); var pc = N(c.VersionsPercent, 50);
            void Save() { if (_demo) return; c.Versions = on.Checked; c.VersionsDays = (int)d.Value; c.VersionsCount = (int)n.Value; c.VersionsPercent = (int)pc.Value; c.Save(); } on.CheckedChanged += (s, e) => Save(); foreach (var x in new[] { d, n, pc }) x.ValueChanged += (s, e) => Save();
            Full(card, on); Row(card, "남기는 날 수", d); Row(card, "파일마다 몇 개까지", n); Row(card, "디스크의 몇 % 까지", pc);
            var size = L.Text("", true, 400); var clear = new TButton("모두 비우기…", BtnKind.Danger) { Visible = false }; Full(card, L.Row(clear, size)); void Show_() => Task.Run(() => _demo ? (38, 1_288_490_188L) : Versions.Size()).ContinueWith(x => Ui(() => { if (size.IsDisposed || x.IsFaulted) return; var (k, b) = x.Result; clear.Visible = k > 0; size.Text = k == 0 ? "" : I18n.F("지금 {0}개, {1}", k, Kit.Size(b)); })); Show_();
            clear.Click += (s, e) => { if (_demo || !Dialogs.Confirm(this, "남겨 둔 앞의 버전을 모두 지울까요? 되돌릴 수 없습니다.", "모두 지우기", "취소", true)) return; Task.Run(() => Versions.CleanAll(true)).ContinueWith(x => Show_()); };
            Full(card, Sub("파일을 열어 일부만 고쳐 쓰는 프로그램, Windows 공유(SMB)로 바꾼 것, 이 PC 에서 직접 바꾼 것은 남지 않습니다.")); f.Controls.Add(card);

            var disk = new TCard("디스크 · 링크"); var free = new TNumber(0, 10000000, T.Dpi(120)) { Value = c.KeepFreeMB }; free.ValueChanged += (s, e) => { if (_demo) return; c.KeepFreeMB = (int)free.Value; c.Save(); }; Row(disk, "남겨 둘 공간 (MB)", free);
            Full(disk, Sub("디스크에 이만큼 남으면 올리기를 멈춥니다. 작은 디스크는 전체의 5% 까지만 남깁니다. 0 = 끝까지 씀."));
            var lk = new TCheck("공유 폴더 밖을 가리키는 링크(정션)도 열기") { Checked = !_demo && Vfs.LinksOut }; lk.CheckedChanged += (s, e) => { if (!_demo) Vfs.LinksOut = lk.Checked; }; Full(disk, lk); Full(disk, Sub("켜면 접속한 사람이 그 링크가 가리키는 폴더까지 볼 수 있습니다.")); f.Controls.Add(disk);
        }
        static void DemoNews()
        {
            Visit V(string u, string ip, int first, int last, int lo, int up, int dn, int de, int fa, bool nw = false, string tried = null) { var v = new Visit { User = u, Address = ip, First = DateTime.Now.AddHours(-first), Last = DateTime.Now.AddMinutes(-last), Logins = lo, Ups = up, Downs = dn, Deletes = de, Fails = fa, New = nw }; if (tried != null) foreach (var x in tried.Split(',')) v.Tried.Add(x); return v; }
            _demoVisits = new List<Visit> { V("family", "192.168.0.35", 1900, 1, 64, 212, 530, 4, 0), V("laptop", "192.168.0.21", 2400, 9, 118, 86, 41, 0, 0), V("family", "192.168.0.77", 30, 300, 2, 0, 12, 0, 0, true), V("", "192.168.0.50", 50, 1200, 0, 0, 0, 0, 8, false, "admin,guest"), };
            string At(int d) => DateTime.Now.AddDays(d).ToString("yyyy-MM-dd HH:mm:ss");
            Hub.Config.Drops.Add(new DropLink { Id = "a", Hash = "a", User = "family", Path = "/Photos/Wedding", Title = "결혼식 사진을 올려 주세요", Created = At(-2), Expires = At(5), Files = 46, Bytes = 412_090_368, MaxMB = 4096 });
            Hub.Config.Links.Add(new ShareLink { Id = "b", Hash = "b", User = "laptop", Path = "/Work/2027/poster-final.psd", Created = At(-1), Expires = At(6), Count = 3 }); Hub.Config.Links.Add(new ShareLink { Id = "c", Hash = "c", User = "family", Path = "/Movies/Trip.mp4", Created = At(-9), Expires = At(-2), Count = 1, Max = 1 });
        }
    }
}

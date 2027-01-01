// 받기함: 계정이 없는 사람이 주소만으로 파일을 올리는 자리. 안에 무엇이 있는지는 보이지 않고, 덮어쓰지도 않음.
//   주소는 /d/<토큰> (웹 서버), 토큰은 SHA-256 만 저장. 기한과 모두 합친 크기를 꼭 정함
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NowKit;

namespace NowNet
{
    public sealed class DropLink
    {
        public string Id = "", Hash = "", User = "", Path = "", Title = "", Created = "", Expires = ""; public int Files, MaxMB = 2048; public long Bytes;
        static DateTime Day(string s) => DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
        public bool Dead => DateTime.Now > Day(Expires) || Left <= 0;
        public long Left => Math.Max(0, ((long)MaxMB << 20) - Bytes);
        public object ToJson() => MiniJson.O("id", Id, "hash", Hash, "user", User, "path", Path, "title", Title, "created", Created, "expires", Expires, "files", (double)Files, "bytes", (double)Bytes, "maxMB", (double)MaxMB);
        public object Public() => MiniJson.O("id", Id, "user", User, "path", Path, "title", Title, "created", Created, "expires", Expires, "files", (double)Files, "bytes", (double)Bytes, "maxMB", (double)MaxMB, "dead", Dead);
        public static DropLink FromJson(object o)
        {
            var l = new DropLink { Id = MiniJson.Str(o, "id") ?? "", Hash = MiniJson.Str(o, "hash") ?? "", User = MiniJson.Str(o, "user") ?? "", Path = MiniJson.Str(o, "path") ?? "", Title = MiniJson.Str(o, "title") ?? "", Created = MiniJson.Str(o, "created") ?? "", Expires = MiniJson.Str(o, "expires") ?? "", Files = (int)MiniJson.Num(o, 0, "files"), Bytes = (long)MiniJson.Num(o, 0, "bytes"), MaxMB = (int)MiniJson.Num(o, 2048, "maxMB") };
            return l.Id.Length > 0 && l.Hash.Length > 0 ? l : null;
        }
        /// <summary>만들기. 돌려주는 토큰은 이때 한 번만 보임</summary>
        public static string Create(string user, string vpath, string title, int days, int maxMB, out DropLink link)
        {
            var b = new byte[24]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(b); string tok = Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            title = new string((title ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim(); if (title.Length > 80) title = title.Substring(0, 80);
            string At(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            var l = link = new DropLink { Hash = NowNet.User.HashToken(tok), User = user, Path = vpath, Title = title, Created = At(DateTime.Now), Expires = At(DateTime.Now.AddDays(Math.Max(1, Math.Min(365, days)))), MaxMB = Math.Max(1, Math.Min(10 << 20, maxMB)) };
            l.Id = l.Hash.Substring(0, 10).Replace('+', 'x').Replace('/', 'y'); Hub.Update(c => { c.Drops.RemoveAll(x => x.Dead && DateTime.Now > Day(x.Expires).AddDays(30)); c.Drops.Add(l); }); return tok;
        }
        public static DropLink Find(string tok) { if (string.IsNullOrEmpty(tok) || tok.Length > 64) return null; var h = NowNet.User.HashToken(tok); return Hub.Config.Drops.FirstOrDefault(x => x.Hash == h); }
        public static bool Remove(string id, string user = null) { bool Mine(DropLink x) => x.Id == id && (user == null || string.Equals(x.User, user, StringComparison.OrdinalIgnoreCase)); if (!Hub.Config.Drops.Any(Mine)) return false; int n = 0; Hub.Update(c => n = c.Drops.RemoveAll(Mine)); return n > 0; }

        // 동시에 여럿이 올려도 정한 크기를 넘지 않게: 받기 전에 자리를 맡음
        static readonly Dictionary<string, long> Held = new Dictionary<string, long>(); static readonly Dictionary<string, int> Busy = new Dictionary<string, int>();
        public bool Hold(long n) { lock (Held) { Held.TryGetValue(Hash, out var h); Busy.TryGetValue(Hash, out var k); if (k >= 6 || h + n > Left) return false; Held[Hash] = h + n; Busy[Hash] = k + 1; return true; } }
        public void Free(long n, bool ok)
        {
            string h = Hash; if (ok) Hub.Update(c => { var x = c.Drops.FirstOrDefault(y => y.Hash == h); if (x != null) { x.Files++; x.Bytes += n; } });
            lock (Held) { Held[h] -= n; if (--Busy[h] == 0) { Busy.Remove(h); Held.Remove(h); } }
        }
        /// <summary>올리는 쪽이 보낸 이름에서 이름만. 쓸 수 없으면 null</summary>
        public static string CleanName(string n)
        {
            n = (n ?? "").Replace('\\', '/'); n = n.Substring(n.LastIndexOf('/') + 1); n = new string(n.Where(c => !char.IsControl(c)).ToArray()).Trim();
            foreach (var c in ":*?\"<>|") n = n.Replace(c, '_'); n = n.TrimEnd('.', ' '); string ext = System.IO.Path.GetExtension(n); if (ext.Length > 20) ext = ""; while (System.Text.Encoding.UTF8.GetByteCount(n) > 200) { n = n.Substring(0, n.Length - ext.Length); n = n.Substring(0, n.Length - (char.IsLowSurrogate(n[n.Length - 1]) ? 2 : 1)) + ext; }
            if (n.Length == 0 || n.EndsWith(Keep.Ext)) return null; return n.StartsWith(".") || n.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || n.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase) ? "_" + n : n;
        }
    }
}

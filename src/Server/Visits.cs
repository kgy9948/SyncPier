// 누가 들어왔나: 활동 기록(activity.log · activity.old.log)을 사람 · 주소로 묶음. 따로 모으는 것은 없음 + 막힌 주소를 bans.json 에 (다시 켜도 이어지고, 창 · 명령줄에서 풀 수 있게)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using NowKit;

namespace NowNet
{
    public sealed class Visit
    {
        public string User, Address; public DateTime First, Last; public int Logins, Ups, Downs, Deletes, Fails; public readonly HashSet<string> Protos = new HashSet<string>(), Tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>이 사용자가 이 주소에서 들어온 것이 기록 안에서 처음 (그 전 기록이 사흘은 있을 때만 말할 수 있음)</summary>
        public bool New;
        public bool Came => Logins > 0;
    }
    public static class Visits
    {
        /// <summary>최근 days 일. 들어온 것과 못 들어온 것(실패만 있는 주소)</summary>
        public static List<Visit> Read(int days)
        {
            var m = new Dictionary<string, Visit>(StringComparer.OrdinalIgnoreCase); DateTime start = DateTime.MaxValue, from = DateTime.Now.AddDays(-days);
            foreach (var n in new[] { "activity.old.log", "activity.log" })
            {
                var f = Path.Combine(Kit.DataDir, n); if (!File.Exists(f)) continue;
                try
                {
                    using (var rd = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8))
                    {
                        string line; while ((line = rd.ReadLine()) != null)
                        {
                            var c = line.Split('\t'); if (c.Length < 5 || c[3].Length == 0 || !DateTime.TryParseExact(c[0].TrimStart('\uFEFF'), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) continue;
                            if (at < start) start = at; string ip = c[3], x = c[4]; bool fail = x.Contains("로그인 실패") || x.Contains("로그인 거부") || x.StartsWith("1시간 차단"), login = !fail && (x.StartsWith("로그인") || x == "관리자 로그인");
                            if (!fail && !login && c[2].Length == 0) continue; string who = fail ? "" : c[2], key = who + "|" + ip;
                            if (!m.TryGetValue(key, out var v)) { if (!login && !fail) continue; m[key] = v = new Visit { User = who, Address = ip, First = at }; }
                            v.Last = at; if (at < from) continue; if (c[1].Length > 0) v.Protos.Add(c[1]);
                            if (fail) { v.Fails++; if (c[2].Length > 0 && v.Tried.Count < 20) v.Tried.Add(c[2]); } else if (login) v.Logins++; else if (x.StartsWith("업로드") || x.StartsWith("올림") || x.StartsWith("이어 올리기")) v.Ups++; else if (x.StartsWith("다운로드") || x.StartsWith("받음") || x.StartsWith("ZIP 받음")) v.Downs++; else if (x.StartsWith("삭제") || x.StartsWith("폴더 삭제") || x.StartsWith("지움")) v.Deletes++;
                        }
                    }
                }
                catch (IOException ex) { Kit.Log("활동 기록 읽기: " + ex.Message); }
            }
            foreach (var v in m.Values) v.New = v.Came && v.First > from && (v.First - start).TotalDays >= 3 && (DateTime.Now - v.First).TotalDays <= 7;
            return m.Values.Where(v => v.Last >= from && (v.Logins + v.Fails + v.Ups + v.Downs + v.Deletes) > 0).OrderByDescending(v => v.Last).ToList();
        }
    }

    public static class BanFile
    {
        static string FilePath => Path.Combine(Kit.DataDir, "bans.json"); static string _last = "";
        public static Dictionary<string, DateTime> Read()
        {
            var d = new Dictionary<string, DateTime>(); if (!File.Exists(FilePath)) return d;
            foreach (var x in MiniJson.Obj(SafeFile.ReadJson(FilePath)) ?? new Dictionary<string, object>()) if (x.Value is double t) { var u = NowProto.FromMs((long)t); if (u > DateTime.UtcNow) d[x.Key] = u; }
            return d;
        }
        public static void Write(Dictionary<string, DateTime> d)
        {
            var j = MiniJson.Write(d.Where(x => x.Value > DateTime.UtcNow).ToDictionary(x => x.Key, x => (object)(double)NowProto.ToMs(x.Value))); if (j == _last || j == "{}" && !File.Exists(FilePath)) return; _last = j;
            try { SafeFile.Write(FilePath, j, false); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Kit.Log("막힌 주소 저장 실패: " + ex.Message); }
        }
        /// <summary>보기 쉬운 주소 (IPv6 는 앞 64비트)</summary>
        public static string Show(string key) { var b = key.Split('-'); return b.Length == 8 ? string.Join(":", Enumerable.Range(0, 4).Select(i => (b[i * 2] + b[i * 2 + 1]).TrimStart('0').ToLowerInvariant().PadLeft(1, '0'))) + "::/64" : key; }
    }
}

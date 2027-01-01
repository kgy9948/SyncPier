// 명령줄: 맡겨 두기 (syncpier later …)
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
        internal static string LaterText(LaterItem x) => I18n.T(x.Id == Later.Current ? "보내는 중" : x.State == "done" ? "보냄" : x.State == "fail" ? "안 됨" : "기다리는 중");
        static int LaterCmd(List<string> a)
        {
            string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "list"; if (a.Count > 0) a.RemoveAt(0);
            switch (sub)
            {
                case "list": case "ls":
                    {
                        var l = Later.All();
                        if (Cli.Json) { Cli.JsonOut(l.Select(x => (object)MiniJson.O("id", x.Id, "site", x.Site, "remote", x.Remote, "paths", x.Paths, "state", x.State, "error", x.Error, "created", x.Created, "ended", x.Ended, "files", (double)x.Files, "bytes", (double)x.Bytes)).ToList()); return 0; }
                        if (l.Count == 0) { Cli.Out(I18n.T("맡겨 둔 것이 없습니다.")); return 0; }
                        Cli.Table(new[] { "id", I18n.T("상태"), I18n.T("파일"), I18n.T("보낼 곳"), I18n.T("맡긴 때") }, l.Select(x => (IList<string>)new[] { x.Id, LaterText(x) + (x.Error.Length > 0 ? ": " + x.Error : ""), x.Title, x.Site + " " + x.Remote, x.Created })); return 0;
                    }
                case "add":
                    {
                        string to = Cli.Opt(a, "--to"); if (a.Count < 2) { Cli.Err("later add <site> <path>… [--to PATH]"); return 2; }
                        var s = Sites.Find(a[0]); if (s == null || s.Auto) { Cli.Err(I18n.F("저장한 사이트가 아닙니다: {0}. 먼저 'syncpier sites add' 로 저장하세요.", a[0])); return 1; }
                        foreach (var p in a.Skip(1)) if (!File.Exists(p) && !Directory.Exists(p)) { Cli.Err(I18n.F("없음: {0}", p)); return 1; }
                        var it = Later.Add(s.Name, to ?? (s.Path.Length > 0 && s.Proto != "smb" ? s.Path : "/"), a.Skip(1).ToList());
                        Cli.Out(I18n.F("맡겼습니다 ({0}). SyncPier 가 켜져 있는 동안 '{1}' 이(가) 보이면 보냅니다.", it.Id, s.Name)); return 0;
                    }
                case "del": case "rm": if (a.Count == 0 || !Later.Remove(a[0])) { Cli.Err(I18n.F("없는 이름: {0}", a.Count > 0 ? a[0] : "")); return 1; } Cli.Out(I18n.T("지웠습니다.")); return 0;
                case "retry": if (a.Count == 0) { Cli.Err("later retry <id>"); return 2; } Later.Again(a[0]); Later.Stop(); Cli.Out(I18n.T("다시 기다립니다.")); return 0;
                case "run":
                    {
                        bool wait = Cli.Flag(a, "--wait"); var pw = Cli.Opt(a, "--password") ?? Environment.GetEnvironmentVariable("SYNCPIER_PASSWORD"); int n = 0; Later.Stop();
                        do { n += Later.Pass(s => s.Password ?? pw); if (wait && Later.AnyWaiting) Thread.Sleep(15000); } while (wait && Later.AnyWaiting);
                        var left = Later.All(); if (Cli.Json) Cli.JsonOut(MiniJson.O("sent", (double)n, "waiting", (double)left.Count(x => x.Waiting), "failed", (double)left.Count(x => x.State == "fail")));
                        else Cli.Out(I18n.F("보냄 {0} · 기다림 {1} · 안 됨 {2}", n, left.Count(x => x.Waiting), left.Count(x => x.State == "fail"))); return left.Any(x => x.State == "fail") ? 1 : 0;
                    }
            }
            Cli.Err("later list | add | run [--wait] | retry <id> | del <id>"); return 2;
        }
    }
}

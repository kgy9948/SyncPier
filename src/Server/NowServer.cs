// ClientNow 전용 서버 (NOW1 over TLS) + LAN 찾기 (UDP)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NowKit;
using static NowNet.NowProto;

namespace NowNet
{
    public sealed class NowServer : IListener
    {
        TcpListener _l;
        volatile bool _run;
        public string Name => "NOW";
        public int Port { get; private set; }
        public string Error { get; private set; }
        public bool Running => _run;
        /// <summary>NOW 서버를 꺼 두었지만 서버는 켜져 있음: '이 PC' 사이트만 쓰도록 127.0.0.1 에서만 받음</summary>
        public bool LocalOnly { get; private set; }
        public bool Shared => _run && !LocalOnly;
        public bool Start(int port, bool localOnly) { LocalOnly = localOnly; return Start(port); }
        readonly List<Socket> _socks = new List<Socket>();
        // 같은 클라이언트가 연결을 더 열 때 PBKDF2 를 다시 안 하도록 토큰 (12시간)
        internal static readonly ConcurrentDictionary<string, (string user, DateTime until, IPAddress ip, string hash)> Tokens = new ConcurrentDictionary<string, (string, DateTime, IPAddress, string)>();

        public bool Start(int port)
        {
            Port = port; Error = null;
            try
            {
                Cert.Get();
                _l = Net.Listen(port, LocalOnly); _run = true;
                new Thread(Loop) { IsBackground = true, Name = "now-accept" }.Start();
                return true;
            }
            catch (Exception ex) { Error = Net.Friendly(ex, port); return false; }
        }
        public void Stop()
        {
            _run = false; try { _l?.Stop(); } catch { }
            Socket[] a; lock (_socks) a = _socks.ToArray();
            foreach (var s in a) try { s.Close(); } catch { }
        }
        void Loop()
        {
            while (_run)
            {
                Socket s;
                try { s = _l.AcceptSocket(); } catch { break; }
                var ip = Net.Clean((s.RemoteEndPoint as IPEndPoint)?.Address);
                if (!Hub.Accept(ip, out var why)) { Hub.Refused(Name, ip, why); try { s.Close(); } catch { } continue; }
                var door = Door.Enter(s, ip, Name); if (door == null) continue;
                lock (_socks) _socks.Add(s);
                new Thread(() =>
                {
                    try { new NowConn(s) { Gate = door }.Run(); }
                    catch (Exception ex) when (ex is IOException || ex is AuthenticationException || ex is ObjectDisposedException || ex is SocketException) { }
                    catch (Exception ex) { Kit.Log("now: " + ex); }
                    finally { door.Dispose(); lock (_socks) _socks.Remove(s); try { s.Close(); } catch { } }
                }) { IsBackground = true, Name = "now-conn" }.Start();
            }
        }
    }

    sealed class NowConn
    {
        public Door Gate;
        readonly Socket _sock; readonly IPEndPoint _ep;
        Stream _s; User _u; Vfs _fs; Hub.Session _sess; bool _main;
        IPAddress Ip => Net.Clean(_ep?.Address);
        public NowConn(Socket s) { _sock = s; _ep = s.RemoteEndPoint as IPEndPoint; s.NoDelay = true; s.SendBufferSize = s.ReceiveBufferSize = 4 << 20; }

        void Ok(Dictionary<string, object> h = null, byte[] body = null, int len = -1) { h = h ?? new Dictionary<string, object>(); h["ok"] = true; NowProto.Write(_s, h, body, len); _s.Flush(); }
        void Fail(string msg, string code = "fail") { NowProto.Write(_s, MiniJson.O("ok", false, "err", msg, "code", code)); _s.Flush(); }

        public void Run()
        {
            var ssl = new SslStream(new NetworkStream(_sock, true), false);
            _sock.ReceiveTimeout = 30000;
            ssl.AuthenticateAsServer(Cert.Get(), false, SslProtocols.None, false);
            _s = new BufferedStream(ssl, 256 * 1024);
            var magic = new byte[4]; NowProto.ReadExactly(_s, magic, 0, 4);
            if (Encoding.ASCII.GetString(magic) != Magic) return;
            try
            {
                while (true)
                {
                    var r = NowProto.Read(_s, _u == null ? 64 * 1024 : 16 << 20);
                    if (r == null) break;
                    string op = S(r, "op") ?? "";
                    try
                    {
                        if (op == "hello") { if (!Hello(r)) break; continue; }
                        if (_u == null) { Fail("not logged in", "auth"); break; }
                        Do(op, r);
                    }
                    catch (VfsException ex) { Skip(r); Fail(ex.Message, ex.Code.ToString()); }
                }
            }
            finally
            {
                if (_sess != null) { if (_main) Hub.Event("NOW", _u?.Name, Ip, "연결 끊김"); Hub.Close(_sess); }
            }
        }

        /// <summary>처리 못 한 요청의 본문은 버려야 다음 요청을 읽을 수 있음</summary>
        void Skip(Dictionary<string, object> r)
        {
            long n = L(r, "len"); if (n <= 0 || r.ContainsKey("_read")) return;
            var b = new byte[65536];
            while (n > 0) { int k = _s.Read(b, 0, (int)Math.Min(b.Length, n)); if (k <= 0) throw new EndOfStreamException(); n -= k; }
        }

        static bool IsLocal(IPAddress ip) => ip != null && IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);

        bool Hello(Dictionary<string, object> r)
        {
            User u = null;
            var token = S(r, "token");
            if (token != null && NowServer.Tokens.TryGetValue(token, out var t) && t.until > DateTime.UtcNow && t.ip.Equals(Ip)) { u = Hub.Config.Find(t.user); if (u != null && u.Hash != t.hash) u = null; }   // 비밀번호를 바꾸면 전의 토큰은 끝
            else if (token != null && token.StartsWith("loc1.") && IsLocal(Ip) && LocalLink.Match(token))
            {
                // 이 앱의 파일 전송 쪽에서 들어온 '이 PC' (같은 Windows 계정의 SNCNow 만 토큰을 읽을 수 있음)
                u = Hub.Config.LocalUser;
                if (u == null) { Fail("no user", "nouser"); return true; }
                _main = true; token = null;
            }
            else if (token != null && token.StartsWith("nl1.") && IsLocal(Ip))
            {
                // NowLink: 이 PC 의 ClientNow (LauncherNow 가 짝지어 줌) — 원격 주소에서는 통하지 않음
                var hsh = User.HashToken(token);
                u = Hub.Config.Users.FirstOrDefault(x => x.Active && x.LinkHash.Length > 0 && x.LinkHash == hsh);
                if (u == null) { Thread.Sleep(700); Fail("link expired", "auth"); return true; }
                _main = true; token = null;
            }
            if (u == null || !u.Active)
            {
                u = Hub.Login(S(r, "user"), S(r, "pass"), Ip, "NOW");
                if (u == null) { Thread.Sleep(700); Fail("login failed", "auth"); return !Hub.IsBanned(Ip); }
                _main = true;
            }
            if (_main)
            {
                string deny = Throttle.Deny(u.Name);
                if (deny != null) { Hub.Event("NOW", u.Name, Ip, "접속 거부: " + deny); Fail("too many connections: " + deny, "limit"); return false; }
            }
            if (_sess != null) Hub.Close(_sess);   // 같은 연결에서 인사를 되풀이함
            _u = u; _fs = u.Fs(); Gate.In(); _sock.ReceiveTimeout = 15 * 60000;
            _sess = Hub.Open("NOW", _ep, () => { try { _sock.Close(); } catch { } }); _sess.User = u.Name; _sess.Aux = !_main;
            if (_main) Hub.Event("NOW", u.Name, Ip, "로그인 (" + (S(r, "client") ?? "?") + ")");
            if (_main || token == null)
            {
                var b = new byte[24]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(b);
                token = Convert.ToBase64String(b);
                if (NowServer.Tokens.Count > 1000) foreach (var x in NowServer.Tokens.Where(x => x.Value.until < DateTime.UtcNow).ToList()) NowServer.Tokens.TryRemove(x.Key, out _);
                NowServer.Tokens[token] = (u.Name, DateTime.UtcNow.AddHours(12), Ip, u.Hash);
            }
            Ok(MiniJson.O("server", Hub.Config.ServerName, "version", Kit.Version, "token", token, "user", u.Name, "single", u.Mounts.Count == 1));
            return true;
        }

        static Dictionary<string, object> Item(VEntry e) => MiniJson.O("n", e.Name, "d", e.IsDir, "s", (double)e.Size, "m", (double)ToMs(e.MTime), "ro", e.ReadOnly);

        void Do(string op, Dictionary<string, object> r)
        {
            var path = S(r, "path") ?? "/";
            switch (op)
            {
                case "ping": Ok(); return;
                case "list":
                    {
                        var vp = _fs.Resolve(path);
                        var items = _fs.List(vp).Select(e => (object)Item(e)).ToList();
                        Ok(MiniJson.O("path", vp.Virtual, "items", items, "write", vp.CanWrite));
                        return;
                    }
                case "stat":
                    {
                        var vp = _fs.Resolve(path); var e = _fs.Stat(vp);
                        if (e == null) { Fail("not found", "NoSuchFile"); return; }
                        var h = Item(e); h["path"] = vp.Virtual; h["write"] = vp.CanWrite; Ok(h); return;
                    }
                case "space":
                    {
                        var (total, free) = _fs.Space(_fs.Resolve(path));
                        Ok(MiniJson.O("total", (double)total, "free", (double)free)); return;
                    }
                case "versions":   // 앞의 버전: 파일이면 그 파일의 것, 폴더면 거기서 지워진 것
                    {
                        var vp = _fs.Resolve(path); var l = B(r, "gone") ? Versions.Gone(vp) : Versions.List(vp);
                        Ok(MiniJson.O("on", Versions.On, "write", vp.CanWrite, "items", l.Select(x => (object)MiniJson.O("id", x.Id, "n", x.Name, "s", (double)x.Size, "m", (double)ToMs(x.At.ToUniversalTime()), "u", x.User, "c", (double)x.Count)).ToList())); return;
                    }
                case "restore":
                    {
                        var vp = _fs.Resolve(path); Versions.Restore(_fs, vp, S(r, "id"), _u.Name); Hub.Event("NOW", _u.Name, Ip, "앞의 버전으로 되돌림 " + vp.Virtual); Ok(); return;
                    }
                case "hash":   // 맞추기: 내용이 같은지 (파일을 보내지 않고)
                    {
                        string h; using (var f = _fs.OpenRead(_fs.Resolve(path))) using (var sha = Sha()) h = Convert.ToBase64String(sha.ComputeHash(f));
                        Ok(MiniJson.O("sha256", h)); return;
                    }
                case "get": Get(r, path); return;
                case "put": Put(r, path); return;
                case "mkdir": { var vp = _fs.Resolve(path); if (_fs.Stat(vp)?.IsDir == true && B(r, "p")) { Ok(); return; } _fs.Mkdir(vp); Ok(); return; }
                case "delete":
                    {
                        var vp = _fs.Resolve(path); var e = _fs.Stat(vp);
                        if (e == null) { Fail("not found", "NoSuchFile"); return; }
                        if (e.IsDir) _fs.Rmdir(vp, B(r, "recursive")); else _fs.Delete(vp);
                        Hub.Event("NOW", _u.Name, Ip, (e.IsDir ? "폴더 삭제 " : "삭제 ") + vp.Virtual);
                        Ok(); return;
                    }
                case "rename":
                    {
                        var a = _fs.Resolve(path); var b = _fs.Resolve(S(r, "to"));
                        _fs.Rename(a, b, B(r, "overwrite"));
                        if (!a.Virtual.EndsWith(".clientnow-part")) Hub.Event("NOW", _u.Name, Ip, "이름 변경 " + a.Virtual + " → " + b.Virtual);   // 병렬 올리기 마무리는 기록 안 함
                        Ok(); return;
                    }
                case "settime":
                    {
                        var vp = _fs.Resolve(path); _fs.SetTimes(vp, FromMs(L(r, "m")), null); Ok(); return;
                    }
                case "log":   // 여러 연결로 나눠 보낸 큰 파일이 끝났을 때 클라이언트가 한 번만 알려 줌
                    Hub.Event("NOW", _u.Name, Ip, (S(r, "what") == "up" ? "업로드 " : "다운로드 ") + Vfs.Normalize(path) + " (" + SftpServer.Fmt(L(r, "size")) + ")");
                    Ok(); return;
                default: Skip(r); Fail("unknown op " + op, "Unsupported"); return;
            }
        }

#if LINUX
        static SHA256 Sha() => SHA256.Create();
#else
        static SHA256 Sha() => new SHA256Cng();   // .NET Framework 의 기본(Managed)은 몇 배 느림
#endif
        long Sent;
        void Get(Dictionary<string, object> r, string path)
        {
            var vp = _fs.Resolve(path);
            long off = L(r, "off"), want = L(r, "count", -1);
            using (var f = S(r, "ver") is string ver ? Versions.Open(_fs, vp, ver) : _fs.OpenRead(vp))
            {
                long size = Sent = f.Length;
                if (off > size) off = size;
                long n = want < 0 ? size - off : Math.Min(want, size - off);
                f.Position = off;
                NowProto.Write(_s, MiniJson.O("ok", true, "size", (double)size, "len", (double)n, "m", (double)ToMs(File.GetLastWriteTimeUtc(f.Name))));
                var buf = new byte[1 << 20];
                while (n > 0)
                {
                    int k = f.Read(buf, 0, (int)Math.Min(buf.Length, n));
                    if (k <= 0) { Array.Clear(buf, 0, buf.Length); k = (int)Math.Min(buf.Length, n); }  // 보내는 중 줄어든 파일
                    _s.Write(buf, 0, k); n -= k; _sess.Down += k;
                }
                _s.Flush();
            }
            if (B(r, "log")) Hub.Event("NOW", _u.Name, Ip, "다운로드 " + vp.Virtual + " (" + SftpServer.Fmt(L(r, "count", 0) > 0 ? L(r, "count") : Sent) + ")");
        }

        void Put(Dictionary<string, object> r, string path)
        {
            var vp = _fs.Resolve(path);
            long off = L(r, "off"), n = L(r, "len"), total = L(r, "total", -1);
            bool trunc = B(r, "trunc");
            FileStream f;
            try { f = _fs.OpenWrite(vp, off == 0 && trunc ? FileMode.Create : FileMode.OpenOrCreate); }
            catch (Exception ex) { Skip(r); var v = VfsException.From(ex); Fail(v.Message, v.Code.ToString()); return; }
            r["_read"] = true;
            using (f)
            {
                if (n == 0 && total >= 0 && f.Length != total && off == 0 && trunc) { try { f.SetLength(total); } catch { } }  // 여러 연결로 나눠 받을 자리. 한 연결로 받을 때는 잡지 않음: 끊겼을 때 크기가 곧 받은 만큼이 되게
                f.Position = off;
                var buf = new byte[1 << 20];
                while (n > 0)
                {
                    int k = _s.Read(buf, 0, (int)Math.Min(buf.Length, n));
                    if (k <= 0) throw new EndOfStreamException();
                    f.Write(buf, 0, k); n -= k; _sess.Up += k;
                }
                Vfs.Finish(f);
            }
            long m = L(r, "m", 0);
            if (m > 0 && B(r, "last")) try { _fs.SetTimes(vp, FromMs(m), null); } catch { }
            if (B(r, "log")) Hub.Event("NOW", _u.Name, Ip, "업로드 " + vp.Virtual + " (" + SftpServer.Fmt(total >= 0 ? total : L(r, "len")) + ")");
            Ok();
        }
    }

    /// <summary>LAN 찾기: UDP 7981 에서 "NOWDISCOVER1" 을 받으면 서버 정보를 돌려줌</summary>
    public static class Discovery
    {
        static UdpClient _u;
        public static void Apply()
        {
            bool want = Hub.Config.Discovery && Servers.All.Any(l => l == Servers.Now ? Servers.Now.Shared : l.Running);
            if (want && _u == null) Start();
            else if (!want && _u != null) Stop();
        }
        static void Start()
        {
            try
            {
                _u = new UdpClient(AddressFamily.InterNetwork);
                _u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _u.Client.Bind(new IPEndPoint(Net.LoopbackOnly ? IPAddress.Loopback : IPAddress.Any, DiscoveryPort));
                var u = _u;
                new Thread(() =>
                {
                    while (true)
                    {
                        try
                        {
                            var ep = new IPEndPoint(IPAddress.Any, 0);
                            var b = u.Receive(ref ep);
                            if (Encoding.ASCII.GetString(b) != DiscoverMagic) continue;
                            if (!Hub.IsLan(ep.Address)) continue;   // 인터넷에서 온 물음에는 늘 답하지 않음 (주소를 속여 남에게 몰아 보내는 데 쓰이지 않게)
                            var c = Hub.Config;
                            var info = MiniJson.O("name", c.ServerName, "host", Environment.MachineName, "app", "SyncPier", "ver", Kit.Version,
                                "now", Servers.Now.Shared ? (double)Servers.Now.Port : 0.0, "sftp", Servers.Ssh.Running ? (double)Servers.Ssh.Port : 0.0,
                                "ftp", Servers.Ftp.Running ? (double)Servers.Ftp.Port : 0.0, "dav", Servers.Dav.Running ? (double)Servers.Dav.Port : 0.0, "davTls", Servers.Dav.Tls, "ftpTls", true);
                            var r = Encoding.UTF8.GetBytes(MiniJson.Write(info));
                            u.Send(r, r.Length, ep);
                        }
                        catch (ObjectDisposedException) { break; }
                        catch (SocketException) { if (_u != u) break; }
                        catch (Exception ex) { Kit.Log("discovery: " + ex.Message); }
                    }
                }) { IsBackground = true, Name = "discovery" }.Start();
            }
            catch (Exception ex) { Kit.Log("찾기 시작 실패: " + ex.Message); _u = null; }
        }
        public static void Stop() { try { _u?.Close(); } catch { } _u = null; }
    }
}

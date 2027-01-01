// 모르는 사람이 닿는 자리 지키기: 로그인 전 연결 수 · 시간, 깊이 · 크기를 막은 XML, 디스크에 남길 공간
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;
using NowKit;

namespace NowNet
{
    /// <summary>아직 로그인하지 않은 연결 하나. 한 주소 · 전체에서 몇 개까지만 받고, 정한 때까지 아무 일도 없으면 끊음</summary>
    public sealed class Door : IDisposable
    {
        const int PerAddress = 40, Total = 240, First = 45000;
        static readonly HashSet<Door> Open = new HashSet<Door>(); static Timer _tick;
        readonly Socket _s; readonly string _key; long _until; bool _in;
        Door(Socket s, string key) { _s = s; _key = key; Wait(First); }

        /// <summary>같은 사람으로 볼 주소: IPv6 는 한 사람이 /64 를 통째로 가지므로 앞의 8바이트만</summary>
        public static string Key(IPAddress ip)
        {
            ip = Net.Clean(ip); if (ip == null) return "";
            if (ip.AddressFamily != AddressFamily.InterNetworkV6 || IPAddress.IsLoopback(ip)) return ip.ToString();
            return BitConverter.ToString(ip.GetAddressBytes(), 0, 8);
        }
        /// <summary>새 연결. 너무 많으면 소켓을 닫고 null</summary>
        public static Door Enter(Socket s, IPAddress ip, string proto)
        {
            var d = new Door(s, Key(ip));
            lock (Open)
            {
                if (Open.Count < Total && Open.Count(x => x._key == d._key) < PerAddress)
                {
                    Open.Add(d); if (_tick == null) _tick = new Timer(_ => Sweep(), null, 5000, 5000);
                    return d;
                }
            }
            Hub.Refused(proto, ip, "로그인하지 않은 연결이 너무 많음"); try { s.Close(); } catch { }
            return null;
        }
        /// <summary>로그인함: 더 세지도 재촉하지도 않음</summary>
        public void In() { if (_in) return; _in = true; Dispose(); }
        /// <summary>지금부터 ms 안에 다음 일이 있어야 함</summary>
        public void Wait(int ms) => Interlocked.Exchange(ref _until, Environment.TickCount & 0x7FFFFFFFL | (long)ms << 32);
        /// <summary>일하는 중 (공유 링크로 큰 파일을 받는 동안 등)</summary>
        public void Busy() => Interlocked.Exchange(ref _until, 0);
        public void Dispose() { lock (Open) { Open.Remove(this); if (Open.Count == 0) { _tick?.Dispose(); _tick = null; } } }
        static void Sweep()
        {
            List<Door> l; lock (Open) l = Open.ToList();
            long now = Environment.TickCount & 0x7FFFFFFFL;
            foreach (var d in l) { long u = Interlocked.Read(ref d._until); if (u != 0 && ((now - (u & 0x7FFFFFFF)) & 0x7FFFFFFF) > u >> 32) try { d._s.Close(); } catch { } }
        }
    }

    public static class SafeXml
    {
        /// <summary>DTD 를 받지 않고 깊이를 막은 XML. 깊이 겹친 XML 은 스택이 넘쳐 프로그램이 통째로 꺼짐</summary>
        public static XmlDocument Load(byte[] b)
        {
            var set = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1 << 20 };
            using (var r = XmlReader.Create(new MemoryStream(b), set)) while (r.Read()) if (r.Depth > 64) throw new XmlException("too deep");
            var d = new XmlDocument { XmlResolver = null };
            using (var r = XmlReader.Create(new MemoryStream(b), set)) d.Load(r);
            return d;
        }
    }

    /// <summary>올리기가 디스크를 끝까지 채우지 않게 남겨 두는 공간 (설정 · 기본 1 GB, 작은 디스크는 전체의 5% 까지만)</summary>
    public static class Room
    {
        static readonly string Fake = Environment.GetEnvironmentVariable("SNCNOW_FAKE_FREE_MB");   // 시험용
        sealed class At { public long Free, Total; public int Tick; }
        static readonly Dictionary<string, At> Seen = new Dictionary<string, At>(StringComparer.OrdinalIgnoreCase);
#if !LINUX
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetDiskFreeSpaceEx(string dir, out ulong avail, out ulong total, out ulong free);
#endif
        /// <summary>(전체, 쓸 수 있는 공간). 모르면 (0, 0)</summary>
        public static (long total, long free) Space(string dir)
        {
            if (Fake != null) return (100L << 30, long.Parse(Fake) << 20);
            try
            {
#if LINUX
                while (dir.Length > 1 && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
                var d = new DriveInfo(dir); return (d.TotalSize, d.AvailableFreeSpace);
#else
                return GetDiskFreeSpaceEx(dir.TrimEnd('\\') + "\\", out var a, out var t, out _) ? ((long)t, (long)a) : (0, 0);
#endif
            }
            catch { return (0, 0); }
        }
        public static long Reserve(long total) => Math.Min((long)Hub.Config.KeepFreeMB << 20, total / 20);

        /// <summary>n 바이트를 더 써도 되나. 안 되면 '공간 없음' 오류. 드라이브마다 1초에 한 번만 실제로 봄</summary>
        public static void Need(string file, int n)
        {
            if (Hub.Config.KeepFreeMB <= 0) return;
            string dir = Path.GetDirectoryName(file), key = Path.GetPathRoot(file); if (string.IsNullOrEmpty(key) || key == "/") key = dir;
            lock (Seen)
            {
                if (!Seen.TryGetValue(key, out var a) || unchecked(Environment.TickCount - a.Tick) > 1000) { if (Seen.Count > 200) Seen.Clear(); var (t, f) = Space(dir); Seen[key] = a = new At { Total = t, Free = f, Tick = Environment.TickCount }; }
                if (a.Total <= 0) return;
                if (a.Free - n >= Reserve(a.Total)) { a.Free -= n; return; }
                Seen.Remove(key);
            }
            throw new VfsException(VErr.Failure, "No space left: the server keeps some space free on this disk");
        }
    }
}

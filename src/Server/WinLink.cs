#if !LINUX
// Windows 의 링크(심볼릭 링크 · 정션 · 붙인 볼륨)가 공유 폴더 밖을 가리키는지
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NowNet
{
    static class WinLink
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct Find { public uint Attr; public long C, A, W; public uint SizeH, SizeL, Tag, R1; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFile(string p, out Find f);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFileAttributes(string p);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string p, uint access, uint share, IntPtr sec, uint mode, uint flags, IntPtr t);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, StringBuilder s, uint n, uint flags);

        static string Long(string p) => p.Length < 248 || p.StartsWith(@"\\?\") ? p : p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : @"\\?\" + p;
        /// <summary>다른 곳을 가리키는 것만 (내려받지 않은 OneDrive 파일도 재분석 지점이지만 링크가 아님)</summary>
        public static bool IsLink(string p)
        {
            uint a = GetFileAttributes(Long(p)); if (a == 0xFFFFFFFF || (a & 0x400) == 0) return false;
            var h = FindFirstFile(Long(p), out var f); if (h == (IntPtr)(-1)) return true; FindClose(h);
            return f.Tag == 0xA000000C || f.Tag == 0xA0000003;
        }
        public static string Final(string p)
        {
            using (var h = CreateFile(Long(p), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (h.IsInvalid) return null; var s = new StringBuilder(1024); uint n = GetFinalPathNameByHandle(h, s, 1024, 0);
                if (n > 1024) { s = new StringBuilder((int)n + 1); n = GetFinalPathNameByHandle(h, s, n + 1, 0); }
                return n == 0 ? null : s.ToString();
            }
        }
        /// <summary>local 로 가는 길에 링크가 있으면 그 끝이 root 안인지. 끊긴 링크로는 쓰지도 못하게 (가리키는 자리에 파일이 생김)</summary>
        public static bool Inside(string root, string local)
        {
            root = root.TrimEnd('\\'); string last = null;
            for (int i = root.Length; i >= 0 && i < local.Length;)
            {
                int j = local.IndexOf('\\', i + 1); string at = j < 0 ? local : local.Substring(0, j);
                if (at.Length > root.Length + 1 && IsLink(at)) last = at;
                if (j < 0) break; i = j;
            }
            if (last == null) return true;
            string t = Final(last), top = Final(root.Length == 2 ? root + "\\" : root)?.TrimEnd('\\');
            return t != null && top != null && (t.TrimEnd('\\').Equals(top, StringComparison.OrdinalIgnoreCase) || t.StartsWith(top + "\\", StringComparison.OrdinalIgnoreCase));
        }
    }
}
#endif

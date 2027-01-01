"""모르는 사람이 서버를 괴롭힐 때: 비밀번호 대입 · 폴더 밖 경로 · 깊은 JSON/XML · 끝없는 줄 · 빈 연결 몰아치기 · 공유 링크 횟수 · 기록 위조 · 바꾼 비밀번호.
  python tests/attack.py <SyncPier 폴더 또는 리눅스 실행 파일> <작업 폴더> <첫 포트>   — 127.0.0.1 에서만. paramiko 가 있으면 SSH 창(window) 도 봄"""
import base64, http.client, json, os, shutil, socket, ssl, struct, subprocess, sys, threading, time, urllib.parse as U
sys.stdout.reconfigure(encoding="utf-8"); WIN = os.name == "nt"; src, work, B = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]), int(sys.argv[3]); shutil.rmtree(work, True); os.makedirs(work); PW = "test-pass-1"
E = dict(os.environ, SNCNOW_BIND="127.0.0.1", SNCNOW_PASSWORD="", CLIENTNOW_PASSWORD="", NOW_NO_KEYRING="1", LANG="ko_KR.UTF-8")
if WIN: d = work + "/app"; shutil.copytree(src, d, ignore=shutil.ignore_patterns("data")); open(d + "/portable.txt", "w").close(); X = d + "/SyncPier.exe"; DATA = d + "/data"
else: X = src; E.update(HOME=work, XDG_RUNTIME_DIR=work + "/run"); os.makedirs(work + "/run", 0o700); DATA = work + "/.config/SyncPier"
SH = os.path.join(work, "share"); os.makedirs(SH); open(work + "/secret.txt", "w").write("SECRET"); bad = n = 0; P = None
def ok(t, c, more=""):
    global bad, n; n += 1; bad += not c; print(("ok   " if c else "FAIL ") + t, "" if c else str(more)[:300], flush=True)
def run(*a): p = subprocess.run([X, *a], capture_output=True, env=E, timeout=90, stdin=subprocess.DEVNULL); return p.returncode, (p.stdout + p.stderr).decode("utf-8", "replace")
def start():
    global P; P = subprocess.Popen([X, "server", "serve"], env=E, stdout=open(work + "/serve.log", "ab"), stderr=subprocess.STDOUT)
    for _ in range(80):
        try: socket.create_connection(("127.0.0.1", B + 3), .2).close(); time.sleep(.3); return
        except OSError: time.sleep(.1)
    raise SystemExit("server did not start")
def stop(): P.kill(); P.wait()
def again():   # 막힌 주소는 다시 켜도 이어지므로 지움
    stop(); os.path.exists(DATA + "/bans.json") and os.remove(DATA + "/bans.json"); start()
def alive(t):
    time.sleep(.6); a = P.poll() is None; ok(t, a, "server died")
    if not a: start()
def mem():
    if not WIN: return int(next(l for l in open(f"/proc/{P.pid}/status") if l.startswith("VmRSS")).split()[1]) >> 10
    o = subprocess.run(["tasklist", "/FI", f"PID eq {P.pid}", "/FO", "CSV", "/NH"], capture_output=True).stdout.decode("utf-8", "replace"); return int("".join(c for c in o.rsplit('","', 1)[1] if c.isdigit())) >> 10
for u in ("tester", "guest1"): run("server", "user", "add", u, "--password", PW, "--path", SH, "--write")
run("server", "set", "admin-password", "admin-pass-1")
for k, v in {"sftp-port": B, "ftp-port": B + 1, "dav-port": B + 2, "now-port": B + 3, "web-port": B + 4, "pasv-min": B + 10, "pasv-max": B + 40, "dav": "on", "web": "on", "discovery": "off", "recycle": "off"}.items(): run("server", "set", k, str(v))
start(); import atexit; atexit.register(lambda: P.kill())
def web(m, p, body=None, ck=None, h={}):
    c = http.client.HTTPConnection("127.0.0.1", B + 4, timeout=20); c.request(m, p, body if body is None or isinstance(body, (bytes, str)) else json.dumps(body), {"X-SN": "1", **({"Cookie": ck} if ck else {}), **h}); r = c.getresponse(); return r.status, r.read(), dict(r.getheaders())
def login(u="tester", pw=PW, admin=False):
    s, b, h = web("POST", "/api/login", {"user": u, "pass": pw, "admin": admin}); return s, (h.get("Set-Cookie") or "").split(";")[0]
def dav(m, p, body=None, h={}, pw=PW):
    c = http.client.HTTPConnection("127.0.0.1", B + 2, timeout=20); c.request(m, p, body, {"Authorization": "Basic " + base64.b64encode(("tester:" + pw).encode()).decode(), **h}); r = c.getresponse(); return r.status, r.read(), dict(r.getheaders())
CTX = ssl.create_default_context(); CTX.check_hostname = False; CTX.verify_mode = ssl.CERT_NONE
class Now:
    def __init__(s): s.s = CTX.wrap_socket(socket.create_connection(("127.0.0.1", B + 3), 20)); s.s.sendall(b"NOW1")
    def __call__(s, **o): j = json.dumps(o).encode(); s.s.sendall(struct.pack(">I", len(j)) + j); return s.read()
    def read(s):
        h = s.get(4); return json.loads(s.get(struct.unpack(">I", h)[0]))
    def get(s, k):
        b = b""
        while len(b) < k:
            d = s.s.recv(k - len(b))
            if not d: raise EOFError
            b += d
        return b
def quiet(f):
    try: return f()
    except (OSError, EOFError, http.client.HTTPException, ssl.SSLError) as e: return e
# ── 깊이 겹친 데이터: 스택이 넘치면 프로그램 전체가 꺼짐 ──
quiet(lambda: web("POST", "/api/login", b"[" * 900000)); alive("깊은 JSON (웹, 로그인 전)")
def f():
    w = Now(); b = b"[" * 900000; w.s.sendall(struct.pack(">I", len(b)) + b); w.read()
quiet(f); alive("깊은 JSON (NOW, 로그인 전)")
deep = b'<?xml version="1.0"?><D:lockinfo xmlns:D="DAV:"><D:owner>' + b"<a>" * 120000 + b"</a>" * 120000 + b"</D:owner></D:lockinfo>"
quiet(lambda: dav("LOCK", "/x", deep)); alive("깊은 XML (WebDAV)")
lol = '<?xml version="1.0"?><!DOCTYPE l [<!ENTITY a "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa">' + "".join(f'<!ENTITY {chr(98+i)} "{("&"+chr(97+i)+";")*10}">' for i in range(8)) + ']><D:lockinfo xmlns:D="DAV:"><D:owner>&i;</D:owner></D:lockinfo>'
m0 = mem(); t = time.time(); quiet(lambda: dav("LOCK", "/x", lol.encode())); alive("XML 부풀리기"); ok("XML 부풀리기: 메모리 · 시간", mem() - m0 < 150 and time.time() - t < 8, (mem() - m0, time.time() - t))
# ── 끝없는 줄 ──
m0 = mem()
def f():
    s = socket.create_connection(("127.0.0.1", B + 1), 10); s.recv(200)
    for _ in range(160): s.sendall(b"A" * (1 << 20))
quiet(f); ok("FTP 끝없는 줄", mem() - m0 < 60, f"+{mem() - m0} MB"); alive("FTP 끝없는 줄 뒤")
# ── 폴더 밖 ──
open(SH + "/keep.txt", "w").write("keep"); os.makedirs(SH + "/sub", exist_ok=True); s, ck = login(); ok("웹 로그인", s == 200)
for p in ["/../secret.txt", "/.. /secret.txt", "/%2e%2e/secret.txt", "/..%5csecret.txt", "/sub/.. /.. /secret.txt", "/.../secret.txt", "/sub/.. ./.. ./secret.txt", "//127.0.0.1/c$/x", "/keep.txt::$DATA", "/..\\..\\secret.txt", "/ .. /secret.txt"]:
    a = quiet(lambda: dav("GET", U.quote(p, safe="/%"))); b = quiet(lambda: web("GET", "/dl?p=" + U.quote(p), ck=ck)); ok("밖 " + p, all(isinstance(x, Exception) or b"SECRET" not in x[1] and not (x[0] == 200 and "$DATA" in p) for x in (a, b)), (a, b))
for p in ["/...", "/ ", "/. ", "/. .", "/.. ", "/sub/.. ", "/sub/...", "/sub/ ", "/./. "]:
    os.makedirs(SH + "/sub", exist_ok=True); open(SH + "/sub/in.txt", "w").write("x"); quiet(lambda: web("POST", "/api/rm", {"ps": [p]}, ck)); quiet(lambda: dav("DELETE", U.quote(p))); quiet(lambda: web("POST", "/api/mv", {"from": p, "to": "/moved"}, ck))
    ok("공유 폴더 자체 " + repr(p), os.path.exists(SH + "/keep.txt") and os.path.exists(SH + "/sub/in.txt"), os.listdir(work))
    if not os.path.isdir(SH): os.makedirs(SH)
    open(SH + "/keep.txt", "w").write("keep"); shutil.rmtree(SH + "/moved", True)
# ── 올린 그림 · 문서가 이 사이트의 화면으로 실행되지 않음 ──
open(SH + "/e.svg", "w").write('<svg xmlns="http://www.w3.org/2000/svg"><script>1</script></svg>'); open(SH + "/e.html", "w").write("<script>1</script>"); open(SH + "/e.xml", "w").write("<a/>")
for x in ("svg", "xml"): h = web("GET", f"/dl?inline=1&p=/e.{x}", ck=ck)[2]; ok("웹 안에서 보기 ." + x, "sandbox" in h.get("Content-Security-Policy", ""), h)
for x in ("svg", "html", "xml"): h = dav("GET", f"/e.{x}")[2]; ok("WebDAV ." + x, "sandbox" in h.get("Content-Security-Policy", ""), h)
# ── 공유 링크 횟수 ──
open(SH + "/one.bin", "wb").write(os.urandom(300000)); tok = json.loads(web("POST", "/api/share", {"p": "/one.bin", "days": 1, "max": 1}, ck)[1])["url"]; got = sum(len(web("GET", tok, h={"Range": "bytes=0-"})[1]) == 300000 for _ in range(4)); ok("한 번 링크를 Range 로 여러 번", got <= 1, got)
tok = json.loads(web("POST", "/api/share", {"p": "/one.bin", "days": 1, "max": 1}, ck)[1])["url"]; a = web("GET", tok); b = web("GET", tok, h={"Range": "bytes=150000-"}); c = web("GET", tok); ok("끊긴 받기 잇기는 됨", a[0] == 200 and b[0] == 206 and len(b[1]) == 150000 and c[0] == 404, (a[0], b[0], c[0]))
# ── 바꾼 비밀번호 ──
w = Now(); tk = w(op="hello", user="tester", **{"pass": PW})["token"]; ok("NOW 토큰", Now()(op="hello", token=tk).get("ok"))
_, ack = login("", "admin-pass-1", True); _, ack2 = login("", "admin-pass-1", True); ok("관리자", web("GET", "/api/a/state", ck=ack)[0] == 200)
ok("관리자 비밀번호 바꾸기", web("POST", "/api/a/adminpw", {"old": "admin-pass-1", "new": "admin-pass-2"}, ack)[0] == 200); r = web("GET", "/api/a/state", ck=ack2); ok("다른 관리자 화면은 끝남", r[0] == 401, (r[0], r[1][:200], ack == ack2))
run("server", "user", "passwd", "tester", "--password", "test-pass-2"); time.sleep(1.5)
ok("비밀번호를 바꾸면 웹 로그인 끝", web("GET", "/api/ls?p=/", ck=ck)[0] == 401); ok("비밀번호를 바꾸면 NOW 토큰 끝", not Now()(op="hello", token=tk).get("ok")); run("server", "user", "passwd", "tester", "--password", PW); time.sleep(1.5)
w = Now(); w(op="hello", user="tester", **{"pass": PW}); [quiet(lambda: w(op="hello", user="tester", **{"pass": PW})) for _ in range(5)]; _, ack = login("", "admin-pass-2", True); k = sum(x["proto"] == "NOW" for x in json.loads(web("GET", "/api/a/state", ck=ack)[1])["sessions"]); w.s.close(); ok("NOW 인사를 되풀이해도 접속은 하나", k <= 3, k)
# ── 기록 위조 ──
quiet(lambda: login("x\r\n2020-01-01 00:00:00\tWeb\tboss\t1.2.3.4\t로그인", "no")); again(); L = open(DATA + "/activity.log", encoding="utf-8-sig").read().split("\n"); ok("활동 기록에 줄을 끼워 넣지 못함", not any(x.startswith("2020-01-01") for x in L))
# ── 비밀번호 대입: 한꺼번에 · 남의 계정으로 세기를 되돌리며 ──
def fails(): return open(DATA + "/activity.log", encoding="utf-8-sig").read().count("로그인 실패")
k0 = fails(); T = [threading.Thread(target=lambda i=i: quiet(lambda: login("tester", f"guess{i}"))) for i in range(60)]; [t.start() for t in T]; [t.join() for t in T]; ok("동시에 60번 대입 → 8번만 확인", fails() - k0 <= 8, fails() - k0); again()
k0 = fails()
for i in range(20):
    quiet(lambda: login("tester", f"g{i}"))
    if i % 4 == 3: quiet(lambda: login("guest1"))
ok("자기 계정 로그인으로 세기를 되돌리지 못함", fails() - k0 <= 8, fails() - k0); again()
quiet(lambda: login("tester", "typo")); ok("한 번 틀린 뒤 바로 맞으면 됨", login()[0] == 200)
# ── 로그인 전에 붙잡고만 있는 연결 ──
for port, name in ((B, "SFTP"), (B + 1, "FTP"), (B + 2, "WebDAV"), (B + 3, "NOW"), (B + 4, "웹")):
    S = []
    for _ in range(400):
        try: x = socket.create_connection(("127.0.0.1", port), 3); S.append(x)
        except OSError: break
    time.sleep(1.2); live = 0
    for x in S:
        x.setblocking(False)
        try:
            while x.recv(4096): pass
        except BlockingIOError: live += 1
        except OSError: pass
    [x.close() for x in S]; ok(f"빈 연결 400개 ({name}) 은 일부만 받음", live <= 130, live)
time.sleep(1); ok("그 뒤에도 접속됨", login()[0] == 200 and dav("GET", "/keep.txt")[1] == b"keep" and Now()(op="hello", user="tester", **{"pass": PW}).get("ok"))
# ── 폴더 밖을 가리키는 링크 · 디스크를 끝까지 채우는 올리기 ──
stop(); OUT = os.path.join(work, "outside"); os.makedirs(OUT, exist_ok=True); open(OUT + "/s.txt", "w").write("SECRET"); os.makedirs(SH + "/real", exist_ok=True); open(SH + "/real/r.txt", "w").write("in")
def link(a, b): subprocess.run(["cmd", "/c", "mklink", "/J", a.replace("/", "\\"), b.replace("/", "\\")], capture_output=True) if WIN else os.symlink(b, a)
link(SH + "/out", OUT); link(SH + "/inn", os.path.join(SH, "real")); link(SH + "/loop", SH); E["SNCNOW_FAKE_FREE_MB"] = "1100"; run("server", "set", "links-out", "off"); start(); _, ck = login()
L = web("GET", "/api/ls?p=/", ck=ck)[1].decode(); ok("밖을 가리키는 링크는 안 보임", '"out"' not in L and '"inn"' in L, L); a = [web("GET", "/dl?p=/out/s.txt", ck=ck), dav("GET", "/out/s.txt"), dav("PUT", "/out/new.txt", b"x"), dav("DELETE", "/out/s.txt")]; ok("밖을 가리키는 링크로 읽고 쓰지 못함", all(x[0] in (403, 404) for x in a) and os.listdir(OUT) == ["s.txt"], [x[0] for x in a]); ok("안을 가리키는 링크는 됨", dav("GET", "/inn/r.txt")[1] == b"in")
z = quiet(lambda: web("GET", "/zip?p=/real&p=/loop", ck=ck)); alive("서로를 가리키는 링크를 ZIP 으로")
r = quiet(lambda: dav("PUT", "/fill.bin", b"F" * (200 << 20))); ok("남길 공간(1 GB) 앞에서 멈춤", isinstance(r, Exception) or r[0] >= 400, r); ok("작은 것은 됨", dav("PUT", "/small.txt", b"s")[0] in (201, 204)); ok("멈춘 뒤에도 접속됨", dav("GET", "/small.txt")[1] == b"s")
del E["SNCNOW_FAKE_FREE_MB"]; run("server", "set", "links-out", "on"); again(); ok("켜면 밖의 링크도 됨", dav("GET", "/out/s.txt")[1] == b"SECRET"); [os.rmdir(SH + x) if WIN else os.remove(SH + x) for x in ("/out", "/inn", "/loop")]
# ── SSH: 창보다 많이 보내기 ──
try: import paramiko
except ImportError: print("paramiko 없음: SSH 창 시험은 건너뜀")
else:
    t = paramiko.Transport(("127.0.0.1", B)); t.connect(username="tester", password=PW); c = t.open_session(); c.out_window_size = 1 << 40; m0 = mem()
    def f():
        c.settimeout(20)
        for _ in range(3000): c.out_window_size = 1 << 40; c.sendall(b"Z" * 65536)
    try: f()
    except Exception: pass
    ok("SSH 창을 넘긴 자료를 쌓아 두지 않음", mem() - m0 < 60, f"+{mem() - m0} MB"); t.close(); alive("SSH 뒤")
stop(); print(f"{n - bad}/{n}"); sys.exit(bad > 0)

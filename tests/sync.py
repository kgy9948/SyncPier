"""양쪽 맞추기: 셈(모형과 견줌) · 둘 다 바뀜 · 지우기 · 위험한 지우기 · 도중에 꺼짐(아무 데서나) · 끊긴 연결. 한 번이라도 있던 내용은 반드시 어딘가(제 자리 또는 .syncpier-kept)에 남아야 함.
  python tests/sync.py <SyncPier 폴더 또는 리눅스 실행 파일> <작업 폴더> <첫 포트> [무작위 횟수] [프로토콜 now,sftp,ftp,dav]   — 127.0.0.1 에서만"""
import hashlib, json, os, random, shutil, socket, struct, subprocess, sys, threading, time
sys.stdout.reconfigure(encoding="utf-8"); WIN = os.name == "nt"; src, work, B = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]), int(sys.argv[3]); N = int(sys.argv[4]) if len(sys.argv) > 4 else 12; PROTOS = (sys.argv[5] if len(sys.argv) > 5 else "now,sftp,ftp,dav").split(","); shutil.rmtree(work, True); os.makedirs(work); PW = "test-pass-1"
E = dict(os.environ, SNCNOW_BIND="127.0.0.1", SYNCPIER_PASSWORD=PW, NOW_NO_KEYRING="1", LANG="ko_KR.UTF-8")
if WIN: d = work + "/app"; shutil.copytree(src, d, ignore=shutil.ignore_patterns("data")); open(d + "/portable.txt", "w").close(); X = d + "/SyncPier.exe"
else: X = src; E.update(HOME=work, XDG_RUNTIME_DIR=work + "/run"); os.makedirs(work + "/run", 0o700)
SH = os.path.join(work, "share"); os.makedirs(SH); bad = n = 0
def ok(t, c, more=""):
    global bad, n; n += 1; bad += not c
    if not c: print("FAIL", t, str(more)[:900], flush=True)
def run(*a, env=None, t=170): p = subprocess.run([X, *a], capture_output=True, env=dict(E, **(env or {})), timeout=t, stdin=subprocess.DEVNULL); return p.returncode, (p.stdout + p.stderr).decode("utf-8", "replace")
run("server", "user", "add", "tester", "--password", PW, "--path", SH, "--write")
for k, v in {"sftp-port": B, "ftp-port": B + 1, "dav-port": B + 2, "now-port": B + 3, "web-port": B + 4, "pasv-min": B + 10, "pasv-max": B + 60, "dav": "on", "discovery": "off", "recycle": "off"}.items(): run("server", "set", k, str(v))
P = subprocess.Popen([X, "server", "serve"], env=E, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); time.sleep(3); import atexit; atexit.register(P.kill)
class Cut:
    """정한 바이트 뒤에 모든 연결을 끊는 가운데 사람"""
    def __init__(s, to): s.l = socket.create_server(("127.0.0.1", 0)); s.port = s.l.getsockname()[1]; s.to = to; s.at = None; s.k = 0; threading.Thread(target=s.loop, daemon=True).start()
    def loop(s):
        while True:
            try: c, _ = s.l.accept()
            except OSError: return
            try: u = socket.create_connection(("127.0.0.1", s.to))
            except OSError: c.close(); continue
            def pipe(a, b):
                try:
                    while d := a.recv(65536):
                        s.k += len(d)
                        if s.at and s.k > s.at:
                            s.at = None if random.random() < .6 else s.k + random.randrange(2000, 60000)
                            for x in (a, b): x.setsockopt(socket.SOL_SOCKET, socket.SO_LINGER, struct.pack("hh" if WIN else "ii", 1, 0)); x.shutdown(2); x.close()   # 리눅스: shutdown 이 없으면 다른 스레드가 recv 중인 소켓은 안 끊김
                            return
                        b.sendall(d)
                except OSError: pass
                for x in (a, b):
                    try: x.shutdown(2)
                    except OSError: pass
            threading.Thread(target=pipe, args=(c, u), daemon=True).start(); threading.Thread(target=pipe, args=(u, c), daemon=True).start()
def tree(d, kept=False):
    r = {}
    for p, ds, fs in os.walk(d):
        if not kept: ds[:] = [x for x in ds if x != ".syncpier-kept"]
        for f in fs: q = os.path.join(p, f); r[os.path.relpath(q, d).replace("\\", "/")] = open(q, "rb").read()
    return r
def every(*ds): return {hashlib.sha1(v).digest() for d in ds for v in tree(d, True).values()}
clock = time.time() - 900000
def put(d, rel, data):
    global clock; p = os.path.join(d, rel); os.makedirs(os.path.dirname(p), exist_ok=True); open(p, "wb").write(data); clock += 7; os.utime(p, (clock, clock))
PORT = {"sftp": 0, "ftp": 1, "dav": 2, "now": 3}
for proto in PROTOS:
    for it in range(N):
        random.seed(f"{proto}{it}"); rem = f"{proto}{it}"; LD, RD = os.path.join(work, "l", rem), os.path.join(SH, rem); os.makedirs(LD); os.makedirs(RD); via = Cut(B + PORT[proto]); nm = rem
        run("sites", "add", nm, f"{proto}://tester@127.0.0.1:{via.port}"); c, o = run("sync", "add", nm, LD, nm, "/" + rem, "--exclude", "*.skip"); ok("add", c == 0, o)
        names = [f"{a}{b}.txt" for a in ("", "가 나/", "d/e/") for b in range(5)]; rnd = lambda: os.urandom(random.choice([0, 3, 900, 70000, 400000]))
        for x in names: w = random.random(); (w < .7 and put(LD, x, rnd())); (w > .5 and put(RD, x, rnd()))
        put(LD, "no.skip", b"only here")
        for rnd_no in range(5):
            # 모형: 이번 바뀜
            before = (tree(LD), tree(RD)); mode = random.choice(["ok", "ok", "kill", "cut", "killcut"]) if rnd_no else "ok"
            c, o = run("sync", "preview", nm, "-y", "--json"); ok("미리 보기는 아무것도 바꾸지 않음", (tree(LD), tree(RD)) == before, o)
            if mode in ("cut", "killcut"): via.k = 0; via.at = random.randrange(3000, 500000)
            SEEN = every(LD, RD); c, o = run("sync", "run", nm, "-y", "--allow-delete", env={"SNCNOW_SYNC_CRASH": str(random.randrange(1, 14))} if "kill" in mode else None); via.at = None; time.sleep(.6 if mode != "ok" else 0)   # 죽은 쪽이 보낸 마지막 일을 서버가 마치게
            lost = SEEN - every(LD, RD); ok(f"{rem} #{rnd_no} {mode}: 잃은 것 없음", not lost, (len(lost), o))
            for _ in range(3):
                c, o = run("sync", "run", nm, "-y", "--allow-delete")
                if c == 0 and "건드리지 않았습니다" not in o: break
            a, b = tree(LD), tree(RD); a.pop("no.skip", 0); ok(f"{rem} #{rnd_no} {mode}: 양쪽이 같음", a == b and c == 0, (c, {k for k in {*a, *b} if a.get(k) != b.get(k)}, o)); ok("임시 파일 없음", not [x for x in [*a, *b] if ".part" in x or "~" in x], list(a)); lost = SEEN - every(LD, RD); ok(f"{rem} #{rnd_no} {mode}: 그 뒤에도 잃은 것 없음", not lost, (len(lost), o))
            c, o = run("sync", "preview", nm, "-y", "--json"); j = json.loads(o[o.index("{"):o.rindex("}") + 1]); ok(f"{rem} #{rnd_no}: 다시 보면 할 일 없음", not j["items"], j["items"])
            # 다음 바뀜을 만들고 바람을 적음
            cur = tree(RD); want = {}
            for x in list(cur) + [f"new{rnd_no}{i}.bin" for i in range(4)]:
                w = random.random(); have = x in cur
                if have and w < .12: os.remove(os.path.join(LD, x))
                elif have and w < .24: os.remove(os.path.join(RD, x))
                elif w < .40: put(LD, x, os.urandom(random.choice([5, 800, 90000])))
                elif w < .55: put(RD, x, os.urandom(random.choice([5, 800, 90000])))
                elif w < .62: put(LD, x, b"L" + os.urandom(50)); put(RD, x, b"R" + os.urandom(60))
                elif have and w < .66: put(LD, x, os.urandom(40)); os.remove(os.path.join(RD, x))
            if random.random() < .3 and os.path.isdir(LD + "/d"): shutil.rmtree(LD + "/d")
    print(proto, n - bad, "/", n, flush=True)
# 바람대로인지 (정해진 경우)
LD, RD = os.path.join(work, "l", "x"), SH + "/x"; os.makedirs(LD); os.makedirs(RD); run("sites", "add", "x", f"now://tester@127.0.0.1:{B + 3}"); run("sync", "add", "x", LD, "x", "/x")
for i in range(30): put(LD, f"f{i}", b"%d" % i)
run("sync", "run", "x", "-y"); ok("처음 올리기", len(tree(RD)) == 30)
os.remove(LD + "/f1"); os.remove(RD + "/f2"); put(LD, "f3", b"new3"); put(RD, "f4", b"new4"); put(LD, "f5", b"mine"); put(RD, "f5", b"theirs!"); c, o = run("sync", "run", "x", "-y", "--json"); D = {i["path"]: i["do"] for i in json.loads(o)["items"]}
ok("셈", D == {"f1": "DelRemote", "f2": "DelLocal", "f3": "Up", "f4": "Down", "f5": "Both"}, D); a = tree(LD); ok("둘 다 남김", a["f5"] == b"theirs!" and b"mine" in a.values() and a == tree(RD) and "f1" not in a and "f2" not in a)
k = tree(LD + "/.syncpier-kept"); ok("덮이거나 지운 것이 남음 (내 쪽)", set(k.values()) == {b"2", b"4"}, k); k = tree(RD + "/.syncpier-kept"); ok("덮이거나 지운 것이 남음 (서버)", set(k.values()) == {b"1", b"3"}, k)
shutil.rmtree(RD); os.makedirs(RD); c, o = run("sync", "run", "x", "-y"); ok("서버 폴더가 비면 멈춤", c == 3 and len(tree(LD)) == 29, (c, o)); shutil.rmtree(RD); c, o = run("sync", "run", "x", "-y", "--allow-delete"); ok("서버 폴더가 없으면 멈춤", c == 1 and len(tree(LD)) == 29, (c, o))
os.makedirs(RD); [put(RD, k, v) for k, v in tree(LD).items()]; c, o = run("sync", "preview", "x", "-y", "--json"); ok("내용이 같으면 할 일 없음", json.loads(o)["items"] == [], o)
# 맡겨 두기
LD = work + "/send"; os.makedirs(LD + "/sub"); open(LD + "/sub/a.txt", "wb").write(b"A" * 5000); big = os.urandom(12 << 20); open(LD + "/big.bin", "wb").write(big); os.makedirs(SH + "/in"); open(SH + "/in/big.bin", "wb").write(b"old"); via = Cut(B + 3); run("sites", "add", "far", f"now://tester@127.0.0.1:{via.port}"); via.l.close()
time.sleep(.3); c, o = run("later", "add", "far", LD + "/sub", LD + "/big.bin", "--to", "/in"); ok("맡기기", c == 0, o); c, o = run("later", "run", "--json"); ok("꺼져 있으면 기다림", json.loads(o)["waiting"] == 1, o)
via2 = Cut(B + 3); s = json.load(open((d + "/data" if WIN else work + "/.config/SyncPier") + "/sites.json", encoding="utf-8")); [x.update(port=via2.port) for x in s if x["name"] == "far"]; json.dump(s, open((d + "/data" if WIN else work + "/.config/SyncPier") + "/sites.json", "w", encoding="utf-8")); run("trust", "list")
run("ls", "far", "-y"); via2.k = 0; via2.at = 4 << 20; c, o = run("later", "run", "--json"); half = os.listdir(SH + "/in"); ok("도중에 끊겨도 반쪽이 제 이름으로 남지 않음", open(SH + "/in/big.bin", "rb").read() == b"old" and "big (2).bin" not in half or json.loads(o)["sent"] == 1, (o, half))
for _ in range(4):
    via2.at = None; c, o = run("later", "run", "--json")
    if json.loads(o)["waiting"] == 0: break
c, lo = run("later", "list", "--json"); print(lo) if json.loads(lo)[0]["state"] != "done" else 0
ok("보냄 · 덮지 않음", open(SH + "/in/big.bin", "rb").read() == b"old" and open(SH + "/in/big (2).bin", "rb").read() == big and open(SH + "/in/sub/a.txt", "rb").read() == b"A" * 5000 and not [x for x in os.listdir(SH + "/in") if "part" in x], (o, os.listdir(SH + "/in")))
P.kill(); P.wait(); print(f"{n - bad}/{n}"); sys.exit(bad > 0)

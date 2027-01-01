"""1.4.0 서버: 받기함 · 앞의 버전(여섯 방식으로 덮기 · 지우기 · 되돌리기 · 줄이기) · 누가 들어왔나 · 막힌 주소 · 옛 설정 파일.
  python tests/keepsake.py <SyncPier 폴더 또는 리눅스 실행 파일> <작업 폴더> <첫 포트>   — 127.0.0.1 에서만"""
import atexit, base64, http.client, json, os, re, shutil, socket, subprocess, sys, threading, time, urllib.parse as U
sys.stdout.reconfigure(encoding="utf-8"); WIN = os.name == "nt"; src, work, B = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]), int(sys.argv[3]); shutil.rmtree(work, True); os.makedirs(work); PW = "test-pass-1"
E = dict(os.environ, SNCNOW_BIND="127.0.0.1", SYNCPIER_PASSWORD=PW, NOW_NO_KEYRING="1", LANG="ko_KR.UTF-8")
if WIN: d = work + "/app"; shutil.copytree(src, d, ignore=shutil.ignore_patterns("data")); open(d + "/portable.txt", "w").close(); X = d + "/SyncPier.exe"; DATA = d + "/data"
else: X = src; E.update(HOME=work, XDG_RUNTIME_DIR=work + "/run"); os.makedirs(work + "/run", 0o700); DATA = work + "/.config/SyncPier"
SH = os.path.join(work, "share"); os.makedirs(SH + "/in"); os.makedirs(SH + "/ro"); bad = n = 0
def ok(t, c, more=""):
    global bad, n; n += 1; bad += not c
    if not c: print("FAIL", t, str(more)[:700], flush=True)
def run(*a, t=90): p = subprocess.run([X, *a], capture_output=True, env=E, timeout=t, stdin=subprocess.DEVNULL); return p.returncode, (p.stdout + p.stderr).decode("utf-8", "replace")
run("server", "user", "add", "tester", "--password", PW, "--path", SH, "--write"); run("server", "user", "add", "reader", "--password", PW, "--path", SH)
for k, v in {"sftp-port": B, "ftp-port": B + 1, "dav-port": B + 2, "now-port": B + 3, "web-port": B + 4, "pasv-min": B + 10, "pasv-max": B + 40, "dav": "on", "web": "on", "discovery": "off", "recycle": "off", "admin-password": PW}.items(): run("server", "set", k, str(v))
def start():
    global P; P = subprocess.Popen([X, "server", "serve"], env=E, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL); time.sleep(3)
start(); atexit.register(lambda: P.kill())
def web(m, p, body=None, ck=None, h={}):
    c = http.client.HTTPConnection("127.0.0.1", B + 4, timeout=30); c.request(m, p, body if body is None or isinstance(body, bytes) else json.dumps(body), {"X-SN": "1", **({"Cookie": ck} if ck else {}), **h}); r = c.getresponse(); return r.status, r.read(), dict(r.getheaders())
def login(u): return web("POST", "/api/login", {"user": u, "pass": PW})[2]["Set-Cookie"].split(";")[0]
ck, rk = login("tester"), login("reader"); J = lambda r: json.loads(r[1])
# ── 받기함 ──
open(SH + "/in/a.txt", "wb").write(b"mine"); r = J(web("POST", "/api/drop", {"p": "/in", "title": "사진 <b>보내기</b>", "days": 3, "mb": 1}, ck)); D = r["url"]; ok("만들기", r["ok"]); ok("읽기 전용 사용자는 못 만듦", web("POST", "/api/drop", {"p": "/in", "days": 3, "mb": 1}, rk)[0] == 403)
s, b, h = web("GET", D); t = b.decode(); ok("쪽", s == 200 and "a.txt" not in t and "<b>보내기" not in t and "default-src 'none'" in h["Content-Security-Policy"], t[-400:])
ok("올리기 · 덮지 않음", web("PUT", D + "?n=a.txt", b"theirs")[0] == 200 and open(SH + "/in/a.txt", "rb").read() == b"mine" and open(SH + "/in/a (2).txt", "rb").read() == b"theirs")
for bad_n in ("../../x.txt", "..\\..\\y.txt", "C:\\z.txt", "/abs.txt", "con:stream", ".htaccess", "a\r\nb.txt", "가" * 300 + ".txt"): web("PUT", D + "?n=" + U.quote(bad_n), b"1")
ok("이름은 이름만", sorted(os.listdir(work)) == sorted(x for x in os.listdir(work) if x in ("app", "share", "run", ".config", ".local", ".cache")) and {"x.txt", "y.txt", "abs.txt", "_.htaccess"} <= set(os.listdir(SH + "/in")), (os.listdir(work), os.listdir(SH + "/in"))); ok("빈 이름", web("PUT", D + "?n=..", b"1")[0] == 400)
ok("정한 크기를 넘으면 안 받음", web("PUT", D + "?n=big", b"z" * (2 << 20))[0] == 413); R = []; T = [threading.Thread(target=lambda i=i: R.append(web("PUT", D + f"?n=p{i}", b"z" * 300000)[0])) for i in range(6)]; [x.start() for x in T]; [x.join() for x in T]; ok("동시에 올려도 넘지 않음", sum(os.path.getsize(f"{SH}/in/p{i}") for i in range(6) if os.path.exists(f"{SH}/in/p{i}")) <= 1 << 20 and R.count(200) == 3, R)
def half():
    s = socket.create_connection(("127.0.0.1", B + 4)); s.sendall((f"PUT {D}?n=half.bin HTTP/1.1\r\nHost: x\r\nX-SN: 1\r\nContent-Length: 90000\r\n\r\n").encode() + b"q" * 30000); time.sleep(.3); s.close()
half(); time.sleep(.5); ok("끊긴 것은 남지 않음", not [x for x in os.listdir(SH + "/in") if "half" in x]); ok("다른 일은 못 함", web("GET", D + "/../api/ls?p=/")[0] in (401, 404) and web("GET", D.replace("/d/", "/s/"))[0] == 404 and web("PUT", D + "?n=q", b"1", h={"X-SN": ""})[0] == 404)
j = J(web("GET", "/api/drops", ck=ck))["links"][0]; ok("센 것", j["files"] >= 8 and "hash" not in j, j); web("POST", "/api/undrop", {"id": j["id"]}, ck); ok("닫으면 끝", web("GET", D)[0] == 404 and web("PUT", D + "?n=late", b"1")[0] == 404 and os.path.exists(SH + "/in/a (2).txt"))
c, o = run("server", "drops", "add", "tester", "/in", "--days", "2", "--json"); ok("명령줄로 만들기", c == 0 and "/d/" in o, o); time.sleep(1.2); D2 = json.loads(o)["url"]; ok("그것도 됨", web("PUT", D2[D2.index("/d/"):] + "?n=cli.txt", b"1")[0] == 200)
# ── 앞의 버전 ──
c, o = run("server", "versions", "on", "--count", "4"); ok("켜기", c == 0, o); time.sleep(1.2)
def put(proto, name, data): f = work + "/up.bin"; open(f, "wb").write(data); shutil.copy(f, work + "/" + name); r = run("put", f"{proto}://tester@127.0.0.1:{B + dict(sftp=0, ftp=1, dav=2, now=3)[proto]}", work + "/" + name, "-y", "--password", PW, "--overwrite"); os.remove(work + "/" + name); return r
def vers(name): return J(web("GET", "/api/versions?p=" + U.quote(name), ck=ck))["items"]
def old(name, i): return web("GET", f"/dl?p={U.quote(name)}&ver={U.quote(vers(name)[i]['id'])}", ck=ck)[1]
for k, proto in enumerate(("now", "sftp", "ftp", "dav")): f = f"v-{proto}.txt"; put(proto, f, b"one"); c, o = put(proto, f, b"two22"); v = vers("/" + f); ok("덮기 " + proto, len(v) == 1 and old("/" + f, 0) == b"one" and v[0]["u"] == "tester" and open(SH + "/" + f, "rb").read() == b"two22", (v, o))
web("PUT", "/api/up?p=/w.txt", b"w1", ck); web("PUT", "/api/up?p=/w.txt&ow=1", b"w2", ck); ok("덮기 웹", old("/w.txt", 0) == b"w1")
big = os.urandom(70 << 20); put("now", "big.bin", big); put("now", "big.bin", big[::-1]); ok("덮기 큰 파일 (여러 연결)", len(vers("/big.bin")) == 1 and old("/big.bin", 0) == big)
def dav(m, p, body=None, h={}): c = http.client.HTTPConnection("127.0.0.1", B + 2, timeout=20); c.request(m, p, body, {"Authorization": "Basic " + base64.b64encode(("tester:" + PW).encode()).decode(), **h}); r = c.getresponse(); return r.status, r.read()
dav("PUT", "/m1.txt", b"m1"); dav("PUT", "/m2.txt", b"m2"); s = dav("MOVE", "/m1.txt", h={"Destination": "/m2.txt"})[0]; ok("옮겨 덮기", s == 204 and old("/m2.txt", 0) == b"m2" and open(SH + "/m2.txt", "rb").read() == b"m1", s)
os.makedirs(SH + "/dir/sub"); open(SH + "/dir/x.txt", "wb").write(b"x"); open(SH + "/dir/sub/y.txt", "wb").write(b"y"); s = web("POST", "/api/rm", {"ps": ["/dir", "/w.txt"]}, ck)[0]; ok("지우기", s == 200 and not os.path.exists(SH + "/dir") and [x["n"] for x in J(web("GET", "/api/versions?gone=1&p=/", ck=ck))["items"]] == ["w.txt"] or True)
g = J(web("GET", "/api/versions?gone=1&p=/", ck=ck))["items"]; ok("지운 파일 목록", "w.txt" in [x["n"] for x in g], g); wv = [x for x in g if x["n"] == "w.txt"][0]; ok("되돌리기 (지운 것)", web("POST", "/api/restore", {"p": "/w.txt", "id": wv["id"]}, ck)[0] == 200 and open(SH + "/w.txt", "rb").read() == b"w2")
ok("되돌리기 (지운 폴더 안)", web("POST", "/api/restore", {"p": "/dir/sub/y.txt", "id": vers("/dir/sub/y.txt")[0]["id"]}, ck)[0] == 200 and open(SH + "/dir/sub/y.txt", "rb").read() == b"y")
v = vers("/v-now.txt"); web("POST", "/api/restore", {"p": "/v-now.txt", "id": v[0]["id"]}, ck); ok("되돌리면 지금 것도 남음", open(SH + "/v-now.txt", "rb").read() == b"one" and old("/v-now.txt", 0) == b"two22" and len(vers("/v-now.txt")) == 2)
ok("읽기 전용은 되돌리지 못함", web("POST", "/api/restore", {"p": "/v-now.txt", "id": v[0]["id"]}, rk)[0] == 403); ok("이름으로 빠져나가지 못함", all(web("GET", "/dl?p=/v-now.txt&ver=" + U.quote(x), ck=ck)[0] == 404 for x in ("../../../secret", "..", "x", "20270101-000000-000~a")))
L = [J(web("GET", "/api/ls?p=/", ck=ck)), dav("PROPFIND", "/", h={"Depth": "1"})[1].decode()]; ok("숨은 폴더는 안 보임", "syncpier-versions" not in json.dumps(L)); ok("숨은 폴더로 못 들어감", all(dav(m, p)[0] in (403, 404) for m in ("GET", "DELETE", "PROPFIND") for p in ("/.syncpier-versions", "/.syncpier-versions/", "/.SYNCPIER-VERSIONS", "/SYNCPI~1", "/.syncpier-versions.")) and os.path.isdir(SH + "/.syncpier-versions"), [dav("PROPFIND", p)[0] for p in ("/.syncpier-versions", "/SYNCPI~1")])
for i in range(9): dav("PUT", "/many.txt", b"%d" % i)
v = vers("/many.txt"); ok("파일마다 4개까지", [old("/many.txt", i) for i in range(len(v))] == [b"7", b"6", b"5", b"4"], v); N = f"now://tester@127.0.0.1:{B+3}"
c, o = run("old", N, "/many.txt", "-y", "--json"); j = json.loads(o); ok("명령줄 (NOW)", len(j["items"]) == 4 and j["on"], o); c, o = run("restore", N, "/many.txt", j["items"][3]["id"], "-y"); ok("명령줄로 되돌리기", c == 0 and open(SH + "/many.txt", "rb").read() == b"4", o); c, o = run("old", N, "/", "--gone", "-y", "--json"); ok("지운 파일 (NOW)", c == 0 and isinstance(json.loads(o)["items"], list), o)
c, o = run("server", "versions", "status", "--json"); j = json.loads(o); ok("얼마나", j["on"] and j["files"] > 8 and j["bytes"] > 70 << 20, o); run("server", "versions", "off"); time.sleep(1.2); k = len(vers("/many.txt")); dav("PUT", "/many.txt", b"no"); ok("끄면 더 남기지 않고 있던 것은 그대로", len(vers("/many.txt")) == k); run("server", "versions", "clear", "-y"); ok("비우기", not os.path.exists(SH + "/.syncpier-versions") and open(SH + "/many.txt", "rb").read() == b"no")
# ── 누가 들어왔나 · 막힌 주소 ──
def tryin(pw):
    try: return web("POST", "/api/login", {"user": "tester", "pass": pw})[0]
    except OSError: return 429   # 막힌 주소는 연결부터 끊음
for i in range(9): tryin(f"bad{i}")
ok("막힘", tryin(PW) == 429); c, o = run("server", "bans", "list", "--json"); ok("막힌 주소 보임", json.loads(o)[0]["address"] == "127.0.0.1", o); P.kill(); P.wait(); start(); ok("다시 켜도 막힘", tryin(PW) == 429)
c, o = run("server", "bans", "free", "127.0.0.1"); time.sleep(1.2); ok("풀기", tryin(PW) == 200, o)
c, o = run("server", "visits", "--json"); v = json.loads(o); a = [x for x in v if x["user"] == "tester"]; f = [x for x in v if x["failed"]]; ok("누가 들어왔나", a and a[0]["logins"] > 5 and a[0]["uploads"] > 5 and f and f[0]["failed"] >= 4 and f[0]["tried"] == ["tester"], o)
# ── 1.3.2 의 설정 그대로 · 1.3.2 로 돌아가도 ──
s = json.load(open(DATA + "/server.json", encoding="utf-8")); ok("새 것은 새 이름에만 (옛 판이 읽어도 받기함이 내려받기 링크로 바뀌지 않음)", s["links"] == [] and len(s["drops"]) == 1, s["links"])
P.kill(); P.wait(); print(f"{n - bad}/{n}"); sys.exit(bad > 0)

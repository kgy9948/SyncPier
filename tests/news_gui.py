"""1.4.0 화면을 실제로 눌러 봄 (보이지 않는 데스크톱 · 127.0.0.1 · 따로 둔 데이터): 맞추기 · 맡겨 두기 · 누가 왔나 · 받기함 · 앞의 버전.
  python tests/news_gui.py <SyncPier 폴더> <작업 폴더> <첫 포트>"""
import json, os, shutil, subprocess, sys, time, urllib.request
sys.stdout.reconfigure(encoding="utf-8"); os.environ["SNCNOW_BIND"] = "127.0.0.1"; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gui import App, u
src, work, B = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2]), int(sys.argv[3]); shutil.rmtree(work, True); os.makedirs(work); bad = 0; PW = "test-pass-1"
def ck(n, ok, i=""):
    global bad; bad += not ok; print(("OK   " if ok else "FAIL ") + n + ("" if ok else "  " + str(i)[:900]), flush=True)
d = work + "/app"; shutil.copytree(src, d, ignore=shutil.ignore_patterns("data")); os.makedirs(d + "/data"); open(d + "/portable.txt", "w").close(); X = d + "/SyncPier.exe"; S = work + "/share"; M = work + "/mine"; os.makedirs(S + "/Work"); os.makedirs(M)
json.dump({"lang": "ko", "theme": "light", "boot.anim": False, "update.auto": False, "firstrun.done": True, "tray": False}, open(d + "/data/settings.json", "w"))
def run(*a): p = subprocess.run([X, *a], capture_output=True, timeout=60, stdin=subprocess.DEVNULL); return p.returncode, (p.stdout + p.stderr).decode("utf-8", "replace")
run("server", "user", "add", "me", "--password", PW, "--path", S, "--write")
for k, v in {"sftp-port": B, "ftp-port": B + 1, "dav-port": B + 2, "now-port": B + 3, "web-port": B + 4, "discovery": "off", "recycle": "off", "web": "on"}.items(): run("server", "set", k, str(v))
run("server", "on"); open(M + "/mine.txt", "w").write("mine"); open(M + "/both.txt", "w").write("A"); open(S + "/Work/theirs.txt", "w").write("theirs!"); open(S + "/Work/both.txt", "w").write("BBBB")
a = App(X, d); e = time.time() + 20
while not a.tops() and time.time() < e: time.sleep(.2)
time.sleep(2.5); W = a.tops()[0]
def page(p): open(d + "/data/open.req", "w").write("page:" + p); time.sleep(1.3)
def text(): return "\n".join(t for w in a.tops() for t in [a.text(c) for c in a.kids(w)] if t)
def wait(f, t=12):
    e = time.time() + t
    while time.time() < e:
        if f(): return True
        time.sleep(.2)
    return False
def box(after):   # 이름표 바로 뒤의 글 상자
    w = a.tops()[0]; k = [c for c in a.kids(w)]; y = a.rect(a.find(after, top=w))[1]; l = sorted((c for c in k if "EDIT" in a.cls(c).upper() and a.rect(c)[1] > y), key=lambda c: (a.rect(c)[1], a.rect(c)[0])); return l[0]
def see(c):   # 설정은 길어서 아래로 내려야 눌림
    w = a.tops()[0]; _, wy, _, wh = a.rect(w)
    for _ in range(40):
        y = a.rect(c)[1]
        if wy + 120 < y < wy + wh - 80: return
        for h in sorted((h for h in a.kids(w) if a.rect(h)[3] > 400), key=lambda h: -a.rect(h)[2])[:4]: u.PostMessageW(h, 0x115, 3 if y > wy + wh - 80 else 2, 0)
        time.sleep(.25)
def rd(p): return open(p).read()
# '이 PC' 로 연결해 인증서를 믿게 함 (사이트 하나 저장)
run("trust", "list"); run("ls", f"now://me@127.0.0.1:{B+3}", "-y", "--password", PW); run("sites", "add", "home", f"now://me@127.0.0.1:{B+3}", "--password", PW); time.sleep(.5)
page("sync"); ck("빈 화면", "맞출 폴더를 만들어 주세요" in text(), text()); a.btn("새로…"); time.sleep(.8); ck("새 묶음 창", len(a.tops()) == 2)
w = a.tops()[0]; a.edit(box("이름"), "일"); a.edit(box("내 폴더"), M.replace("/", "\\")); a.edit(box("서버의 폴더 (있어야 합니다)"), "/Work"); a.shot(w, work + "/pair.png")
import ctypes
def combo(name):   # 사이트 고르기: 첫 것이 '이 PC' → 그대로 씀
    return None
a.btn("저장", top=w); ck("저장됨", wait(lambda: run("sync", "list", "--json")[1].count('"name"') == 1), run("sync", "list")); time.sleep(.8)
a.btn("비교하기"); ck("계획이 보임", wait(lambda: "서버로 1 · 내 PC 로 1" in text() and "둘 다 바뀜 1" in text()), text()); a.shot(a.tops()[0], work + "/plan.png"); ck("아직 그대로", not os.path.exists(S + "/Work/mine.txt") and not os.path.exists(M + "/theirs.txt"))
a.btn("이대로 맞추기"); ck("맞춤", wait(lambda: "맞춤 3개 · 안 된 것 0개" in text()), text()); ck("양쪽이 같음", sorted(x for x in os.listdir(M) if x[0] != ".") == sorted(x for x in os.listdir(S + "/Work") if x[0] != ".") and rd(M + "/both.txt") == "BBBB" and rd(S + "/Work/mine.txt") == "mine", (os.listdir(M), os.listdir(S + "/Work"))); a.shot(a.tops()[0], work + "/synced.png")
a.btn("비교하기"); ck("다시 비교하면 같음", wait(lambda: "양쪽이 같습니다 (파일 4개)" in text()), text())
# 맡겨 두기: 서버가 꺼진 사이트 → 켜짐
run("sites", "add", "later", f"now://me@127.0.0.1:{B+33}", "--password", PW); big = work + "/movie.bin"; open(big, "wb").write(os.urandom(3 << 20)); os.makedirs(S + "/In"); run("later", "add", "later", big, "--to", "/In"); page("later"); ck("기다리는 중", "1분마다" in text(), text()); a.btn("지금 보내 보기"); ck("아직 없음을 알림", wait(lambda: "아직 상대가 보이지 않습니다" in text()), text()); a.shot(a.tops()[0], work + "/later.png")
run("sites", "add", "later", f"now://me@127.0.0.1:{B+3}", "--password", PW); page("home"); page("later"); a.btn("지금 보내 보기"); ck("보이면 보냄", wait(lambda: os.path.exists(S + "/In/movie.bin") and rd_b(S + "/In/movie.bin") == rd_b(big), 20) if (rd_b := lambda p: open(p, "rb").read()) else 0); ck("알림", wait(lambda: "맡겨 둔 'movie.bin'" in text()), text()); a.shot(a.tops()[0], work + "/sent.png")
# 누가 왔나
subprocess.run([X, "ls", f"now://me@127.0.0.1:{B+3}", "-y", "--password", "wrong-one"], capture_output=True, stdin=subprocess.DEVNULL); page("visits"); time.sleep(.6); a.shot(a.tops()[0], work + "/visits.png"); ck("누가 왔나 화면", "비밀번호를 8번 틀린 주소" in text(), text())
# 받기함
page("links"); a.btn("받기함 만들기…"); time.sleep(.8); w = a.tops()[0]; a.edit(box("그 안의 폴더 (없으면 만듦)"), "받은 것"); a.edit(box("올리는 사람에게 보일 글"), "여기에"); a.shot(w, work + "/drop.png"); a.btn("만들기", top=w); time.sleep(1.2); w = a.tops()[0]; url = next((a.text(c) for c in a.kids(w) if "/d/" in a.text(c)), ""); a.shot(w, work + "/dropurl.png"); ck("주소가 나옴", "/d/" in url, text())
ck("쪽이 열림", "SyncPier" in urllib.request.urlopen(url).read().decode()); r = urllib.request.Request(url + "?n=hi.txt", b"hello", {"X-SN": "1"}, method="PUT"); urllib.request.urlopen(r); ck("받음", rd(S + "/받은 것/hi.txt") == "hello"); a.btn("닫기", top=w)
# 설정: 앞의 버전 켜기
page("settings"); run("server", "user", "add", "while-open", "--password", PW, "--path", S); time.sleep(1.5); c = a.find("덮이거나 지워진 파일의 앞의 버전 남기기"); see(c); a.click(c, 12); time.sleep(.8); a.shot(a.tops()[0], work + "/set.png"); ck("앞의 버전 켜짐", json.load(open(d + "/data/server.json", encoding="utf-8"))["versions"] is True); ck("설정 화면이 열린 동안 더한 사용자가 남음", "while-open" in open(d + "/data/server.json", encoding="utf-8").read())
open(S + "/Work/mine.txt", "w").write("x"); run("put", "home", M + "/both.txt", "--to", "/Work", "--overwrite", "-y"); c, o = run("old", "home", "/Work/both.txt", "--json"); ck("그 뒤로 남음", len(json.loads(o)["items"]) == 1, o)
a.p.kill(); a.p.wait(5); print("실패", bad); sys.exit(bool(bad))

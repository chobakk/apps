"""Drives the installed app on a real Windows and writes what it saw. Temporary: only for the check of a contractor's day."""
import ctypes, os, re, shutil, subprocess, sys, time, traceback
from ctypes import wintypes
from PIL import ImageGrab
from pywinauto import Desktop, mouse
from pywinauto.keyboard import send_keys

sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
OUT = os.path.abspath("shots"); os.makedirs(OUT, exist_ok=True)
LOCAL = os.environ["LOCALAPPDATA"]
EXE = os.path.join(LOCAL, "ContractorApp.Desktop", "current", "ContractorApp.exe")
HOME, PCS = os.path.join(LOCAL, "ContractorApp"), os.path.abspath("computers")
u = ctypes.windll.user32
proc, results, _t = None, [], time.time()


def say(*a): print(f"  [{time.time() - _t:4.0f}]", *a)


def screen(width, height):
    class DM(ctypes.Structure):
        _fields_ = [("name", wintypes.WCHAR * 32), ("spec", wintypes.WORD), ("driver", wintypes.WORD), ("size", wintypes.WORD), ("extra", wintypes.WORD), ("fields", wintypes.DWORD),
                    ("rest", ctypes.c_byte * 16), ("color", ctypes.c_short), ("duplex", ctypes.c_short), ("yres", ctypes.c_short), ("tt", ctypes.c_short), ("collate", ctypes.c_short),
                    ("form", wintypes.WCHAR * 32), ("log", wintypes.WORD), ("bpp", wintypes.DWORD), ("w", wintypes.DWORD), ("h", wintypes.DWORD), ("flags", wintypes.DWORD), ("freq", wintypes.DWORD), ("tail", wintypes.DWORD * 8)]
    m = DM(); m.size = ctypes.sizeof(DM); u.EnumDisplaySettingsW(None, -1, ctypes.byref(m))
    m.w, m.h, m.fields = width, height, 0x180000
    say("screen", width, height, "result", u.ChangeDisplaySettingsW(ctypes.byref(m), 0), "now", u.GetSystemMetrics(0), u.GetSystemMetrics(1)); time.sleep(1.5)


def shot(name): ImageGrab.grab().save(f"{OUT}/{len(os.listdir(OUT)):02}-{name}.png")


def windows(): return [w for w in Desktop(backend="uia").windows() if w.process_id() == proc.pid]


def hits(name, kind=None):
    for w in windows():
        try:
            for d in w.descendants(title=name, **({"control_type": kind} if kind else {})):
                if d.is_visible(): yield d
        except Exception: pass


def find(name, kind=None, wait=10):
    end = time.time() + wait
    while True:
        # A box and the caption over it have the same name.
        if found := sorted(hits(name, kind), key=lambda x: x.element_info.control_type in ("Text", "Window")): return found[0]
        if time.time() > end: raise LookupError(f"{name!r} not found; there are {names()[:90]}")
        time.sleep(.15)


def names(kind=None): return sorted({f"{d.element_info.name}" for w in windows() for d in w.descendants(**({"control_type": kind} if kind else {})) if d.is_visible() and d.element_info.name})


def texts(): return [t for t in names("Text") if len(t) > 12]


def told(part, wait=15):
    """Waits until the app says this somewhere."""
    end = time.time() + wait
    while time.time() < end:
        for t in names("Text"):
            if part in t: return t
        time.sleep(.3)
    raise LookupError(f"the app never said {part!r}; it says {texts()}")


def click(name, kind=None, pause=.6, wait=10):
    p = find(name, kind, wait).rectangle().mid_point(); mouse.click(coords=(p.x, p.y)); time.sleep(pause)


button = lambda name, **k: click(name, "Button", **k)
tab = lambda name, **k: click(name, "RadioButton", **k)
esc = lambda text: re.sub(r"([+^%~(){}\[\]])", r"{\1}", text).replace(" ", "{SPACE}")


def keys(text, pause=.1): send_keys(esc(text), pause=.01, vk_packet=True); time.sleep(pause)


def fill(name, text):
    """Clicks into a box, and types over what is in it."""
    click(name, pause=.2); send_keys("^a{DELETE}"); keys(text, .2)


def dialog(path=None, folder=None, kind=""):
    """Answers the file window of Windows: with a path, or with the name it proposes in this folder. Returns the path."""
    end = time.time() + 15
    while not (box := [w for w in Desktop(backend="win32").windows(class_name="#32770") if w.process_id() == proc.pid]):
        if time.time() > end: raise LookupError(f"no file window; the app says {texts()}")
        time.sleep(.2)
    time.sleep(.8)
    if folder:
        name = next(e.window_text() for e in box[0].descendants(class_name="Edit") if e.window_text()); path = os.path.join(folder, name if name.endswith(kind) else name + kind); say("proposed name", name)
    send_keys("^a"); keys(path, .3); send_keys("{ENTER}"); time.sleep(1.2); return path


def answer(yes):
    """The yes or no question of the app; No is the default."""
    time.sleep(.6); send_keys("{LEFT}{ENTER}" if yes else "{ENTER}"); time.sleep(.8)


def start():
    global proc
    begun = time.time(); proc = subprocess.Popen([EXE]); find("بدون اتصال", "RadioButton", 60); say(f"started in {time.time() - begun:.1f} s"); time.sleep(.8)


def main(): return next(w for w in windows() if w.window_text() == "سامانه پیمانکاران")


def quit():
    if proc is None or proc.poll() is not None: return
    main().close()
    try: proc.wait(8)
    except subprocess.TimeoutExpired: shot("does-not-close"); proc.kill(); raise AssertionError("does not close")


def kill():
    if proc and proc.poll() is None: proc.kill(); proc.wait()


here = None
def computer(name):
    """Another computer: its own settings and data, the same installed app."""
    global here
    kill(); time.sleep(.5); os.makedirs(PCS, exist_ok=True)
    if here and os.path.isdir(HOME): shutil.move(HOME, os.path.join(PCS, here))
    elif os.path.isdir(HOME): shutil.rmtree(HOME)
    if os.path.isdir(os.path.join(PCS, name)): shutil.move(os.path.join(PCS, name), HOME)
    here = name; say("== computer:", name)


def programs(): return subprocess.run(["powershell", "-c", "(Get-Process | ? MainWindowTitle | % { $_.ProcessName + ': ' + $_.MainWindowTitle }) -join ' | '"], capture_output=True, text=True, encoding="utf-8", errors="replace").stdout.strip()


def tidy():
    if proc is None or proc.poll() is not None: return
    for p in ("notepad.exe", "msedge.exe", "chrome.exe", "firefox.exe", "OpenWith.exe"): subprocess.run(["taskkill", "/f", "/im", p], capture_output=True)
    time.sleep(.5); main().set_focus(); time.sleep(.3)


def check(name):
    def run(f):
        print(f"\n== {name}"); begun = time.time()
        try: f(); results.append((name, "PASS"))
        except Exception as e:
            traceback.print_exc(file=sys.stdout); results.append((name, f"FAIL {type(e).__name__}: {str(e)[:400]}")); shot("fail-" + re.sub(r"\W+", "-", name)[:40]); tidy()
        say(f"took {time.time() - begun:.0f} s"); return f
    return run


def finish():
    kill(); print("\n==== RESULT"); [print(f"{r}  {n}") for n, r in results]; sys.exit(any(r != "PASS" for _, r in results))

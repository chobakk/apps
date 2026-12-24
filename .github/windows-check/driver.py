"""Drives the app on a real Windows and writes what it saw. Temporary: only for the check before 1.3.0."""
import ctypes, glob, html, os, re, subprocess, sys, tempfile, time, traceback
from ctypes import wintypes
import numpy as np
from PIL import ImageGrab
from pywinauto import Desktop, mouse
from pywinauto.keyboard import send_keys

sys.stdout.reconfigure(encoding="utf-8", line_buffering=True)
OUT = os.path.abspath("shots"); os.makedirs(OUT, exist_ok=True)
u = ctypes.windll.user32
proc = None


def screen(width=1920, height=1080):
    class DM(ctypes.Structure):
        _fields_ = [("name", wintypes.WCHAR * 32), ("spec", wintypes.WORD), ("driver", wintypes.WORD), ("size", wintypes.WORD), ("extra", wintypes.WORD), ("fields", wintypes.DWORD),
                    ("rest", ctypes.c_byte * 16), ("color", ctypes.c_short), ("duplex", ctypes.c_short), ("yres", ctypes.c_short), ("tt", ctypes.c_short), ("collate", ctypes.c_short),
                    ("form", wintypes.WCHAR * 32), ("log", wintypes.WORD), ("bpp", wintypes.DWORD), ("w", wintypes.DWORD), ("h", wintypes.DWORD), ("flags", wintypes.DWORD), ("freq", wintypes.DWORD), ("tail", wintypes.DWORD * 8)]
    m = DM(); m.size = ctypes.sizeof(DM)
    u.EnumDisplaySettingsW(None, -1, ctypes.byref(m))
    m.w, m.h, m.fields = width, height, 0x180000
    print("display change", u.ChangeDisplaySettingsW(ctypes.byref(m), 0), "now", u.GetSystemMetrics(0), u.GetSystemMetrics(1), "dpi", u.GetDpiForSystem())


def scale(percent):
    """Sets the screen's scaling the way the Settings page does; programs started afterwards use it."""
    paths, modes = ctypes.c_uint32(), ctypes.c_uint32()
    u.GetDisplayConfigBufferSizes(2, ctypes.byref(paths), ctypes.byref(modes))
    path, mode = (ctypes.c_byte * (72 * paths.value))(), (ctypes.c_byte * (64 * modes.value))()
    print("  query", u.QueryDisplayConfig(2, ctypes.byref(paths), path, ctypes.byref(modes), mode, None), paths.value)
    source = bytes(path)[:12]; import struct
    ask = ctypes.create_string_buffer(struct.pack("<iI", -3, 32) + source + bytes(12), 32)
    print("  get", u.DisplayConfigGetDeviceInfo(ask)); low, now, high = struct.unpack("<iii", ask.raw[20:]); steps = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500]
    print("  possible", steps[:high - low + 1], "now", steps[now - low])
    put = ctypes.create_string_buffer(struct.pack("<iI", -4, 24) + source + struct.pack("<i", steps.index(percent) + low), 24)
    print("  set", u.DisplayConfigSetDeviceInfo(put)); time.sleep(4)
    print("  a new program gets dpi", subprocess.run([sys.executable, "-c", "import ctypes; u=ctypes.windll.user32; u.SetProcessDPIAware(); print(u.GetDpiForSystem())"], capture_output=True, text=True).stdout.strip())


def shot(name, box=None):
    ImageGrab.grab(box).save(f"{OUT}/{name}.png")


def windows():
    return [w for w in Desktop(backend="uia").windows() if w.process_id() == proc.pid]


def find(name, kind=None, wait=10, last=False):
    end = time.time() + wait
    while True:
        hits = []
        for w in windows():
            try:
                for d in w.descendants():
                    if d.element_info.name == name and (kind is None or d.element_info.control_type == kind) and d.is_visible():
                        hits.append(d)
            except Exception:
                pass
        if hits: return hits[-1 if last else 0]
        if time.time() > end:
            names = sorted({d.element_info.name for w in windows() for d in w.descendants()})
            raise LookupError(f"{name!r} not found; there are {names[:80]}")
        time.sleep(.2)


def click(name, kind=None, pause=1.2, **k):
    r = find(name, kind, **k).rectangle()
    at = (r.mid_point().x, r.mid_point().y)
    mouse.click(coords=at); time.sleep(pause)
    return at


def start(exe):
    global proc
    proc = subprocess.Popen([exe]); find("مشاهده با داده نمونه", wait=60); time.sleep(1.5)


def main_window():
    return next(w for w in windows() if w.window_text() == "سامانه پیمانکاران")


def frames(name, action, seconds=2.0):
    """Pictures of the window while the action runs, as fast as this machine takes them."""
    r = main_window().rectangle()
    box = (r.left + 8, r.top, r.right - 8, r.bottom - 8)
    import threading
    pics, end = [], time.time() + seconds
    t = threading.Timer(.4, action); t.start()
    while time.time() < end:
        pics.append((time.time(), np.asarray(ImageGrab.grab(box).convert("L").reduce(2)).astype(int)))
    t.join()
    first, final = pics[0][1], pics[-1][1]
    far = lambda a, b: (abs(a - b) > 24).mean() * 100
    # The mouse over a button changes less than this.
    mid = [i for i, (_, p) in enumerate(pics) if far(p, first) > .3 and far(p, final) > .3]
    begun = next((t for t, p in pics if far(p, first) > .3), 0); done = next((t for t, p in pics if far(p, final) < .3), 0)
    print(f"  {name}: {len(pics) / seconds:.0f} pictures a second, page differs {far(first, final):.1f}%, half-drawn {len(mid)} (worst {max((min(far(pics[i][1], first), far(pics[i][1], final)) for i in mid), default=0):.1f}%), change to finished {max(0, done - begun) * 1000:.0f} ms, click to finished {(done - pics[0][0] - .4) * 1000:.0f} ms")
    from PIL import Image
    for n, i in enumerate(mid[:4]): Image.fromarray(pics[i][1].astype("uint8")).save(f"{OUT}/half-{name}-{n}.png")


def printed():
    files = glob.glob(os.path.join(tempfile.gettempdir(), "contractor-print-*.html"))
    return max(files, key=os.path.getmtime) if files else None


def wait_print(before):
    for _ in range(50):
        if printed() != before: break
        time.sleep(.2)
    time.sleep(.5)
    assert printed() != before, "no print page"
    t = open(printed(), encoding="utf-8").read()
    body = re.sub(r"<(style|script).*?</\1>", "", t, flags=re.S)
    return [[html.unescape(re.sub(r"<[^>]+>", " ", c)).strip() for c in re.findall(r"<t[dh][^>]*>(.*?)</t[dh]>", row, re.S)] for row in re.findall(r"<tr[^>]*>(.*?)</tr>", body, re.S)]


def close_browser():
    for p in ("msedge.exe", "chrome.exe", "firefox.exe"): subprocess.run(["taskkill", "/f", "/im", p], capture_output=True)
    time.sleep(.8)
    w = main_window(); w.set_focus(); time.sleep(.5)


results = []


def check(name):
    def run(f):
        print(f"== {name}")
        try: f(); results.append((name, "PASS"))
        except Exception as e:
            traceback.print_exc(file=sys.stdout); results.append((name, f"FAIL {type(e).__name__}: {str(e)[:300]}"))
            shot("fail-" + re.sub(r"\W+", "-", name))
        return f
    return run


def finish():
    print("\n==== RESULT"); [print(f"{r}  {n}") for n, r in results]
    sys.exit(any(r != "PASS" for _, r in results))

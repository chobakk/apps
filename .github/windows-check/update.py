import driver as d, json, http.server, ssl, threading, pathlib
from driver import *
new, home = pathlib.Path(sys.argv[1]), pathlib.Path(os.environ["LOCALAPPDATA"], "ContractorApp.Desktop")
exe = str(home / "current" / "ContractorApp.exe")
version = lambda: subprocess.run(["powershell", "-c", f"(Get-Item '{exe}').VersionInfo.FileVersion"], capture_output=True, text=True).stdout.strip()
log = []


class Github(http.server.BaseHTTPRequestHandler):
    """The answers of GitHub as they will be once the new version is out."""
    def do_GET(self):
        log.append(self.path); file = new / self.path.split("/")[-1].split("?")[0]
        if self.path.startswith("/repos/"):
            data = json.dumps([{"name": "1.3.0", "prerelease": False, "published_at": "2026-12-24T12:00:00Z", "assets": [{"name": f.name, "url": f"https://api.github.com/f/{f.name}", "browser_download_url": f"https://api.github.com/f/{f.name}", "content_type": "application/octet-stream"} for f in new.iterdir()]}]).encode()
        else: data = file.read_bytes()
        self.send_response(200); self.send_header("Content-Length", str(len(data))); self.end_headers(); self.wfile.write(data)
    def log_message(self, *a): pass


def desktop(name):
    for _ in range(2):
        send_keys("{VK_LWIN down}d{VK_LWIN up}"); time.sleep(2.5)
        if _ == 0: shot("desktop-" + name)


screen()


@check("1.2.0 from GitHub updates itself to 1.3.0 and keeps the settings")
def _():
    print("  installed", version()); assert version().startswith("1.2.0")
    settings = pathlib.Path(os.environ["LOCALAPPDATA"], "ContractorApp", "settings.json"); settings.parent.mkdir(exist_ok=True)
    settings.write_text(json.dumps({"Dark": True, "Server": "keep-me", "Database": "keep-db"}))
    desktop("before")
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 443), Github)
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER); tls.load_cert_chain("cert.pem", "key.pem"); server.socket = tls.wrap_socket(server.socket, server_side=True)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    start(exe)
    for n in range(8): shot(f"update-bar-{n}") if n < 3 else None; time.sleep(2.5)
    shot("update-old-login"); print("  asked for", log)
    texts = [x.window_text() for w in windows() for x in w.descendants()]; print("  says", [t for t in texts if "نسخه" in t or "گیت" in t])
    for w in windows(): w.close()
    time.sleep(3); d.proc.poll() is None and d.proc.kill()
    before = time.time(); subprocess.Popen([exe])
    while time.time() - before < 90 and not version().startswith("1.3.0"): time.sleep(2)
    print(f"  now {version()} after {time.time() - before:.0f} s"); assert version().startswith("1.3.0")
    time.sleep(8); shot("update-new-login"); print("  settings", settings.read_text()); assert "keep-me" in settings.read_text()
    desktop("after")
    out = subprocess.run(["tasklist", "/fi", "imagename eq ContractorApp.exe"], capture_output=True, text=True).stdout; print(out); assert "ContractorApp.exe" in out, "not running after the update"


@check("icons")
def _():
    subprocess.run(["taskkill", "/f", "/im", "ContractorApp.exe"], capture_output=True)
    for name, file in (("installed", exe), ("setup", str(new / "ContractorApp.Desktop-win-Setup.exe"))):
        subprocess.run(["powershell", "-c", f"Add-Type -A System.Drawing; [Drawing.Icon]::ExtractAssociatedIcon('{file}').ToBitmap().Save('{OUT}\\icon-{name}.png')"], check=True)
    links = [str(p) for r in (os.environ["USERPROFILE"] + "/Desktop", os.environ["APPDATA"] + "/Microsoft/Windows/Start Menu") for p in pathlib.Path(r).rglob("*.lnk") if "ontractor" in p.name]; print("  shortcuts", links); assert links
    send_keys("{VK_LWIN down}d{VK_LWIN up}"); time.sleep(2); shot("desktop")


@check("a fresh install of 1.3.0 starts")
def _():
    subprocess.run([str(home / "Update.exe"), "--uninstall", "--silent"], check=False); time.sleep(5); print("  removed", not os.path.exists(exe))
    subprocess.run([str(new / "ContractorApp.Desktop-win-Setup.exe"), "--silent"], check=True, timeout=180); time.sleep(3); print("  installed", version()); assert version().startswith("1.3.0")
    subprocess.run(["taskkill", "/f", "/im", "ContractorApp.exe"], capture_output=True); start(exe); click("مشاهده با داده نمونه", "Button", pause=5); shot("fresh"); send_keys("{F1}"); time.sleep(6); shot("fresh-about")


finish()

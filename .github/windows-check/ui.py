import driver as d
from driver import *
exe = sys.argv[1]
TABS = ["Admin", "CivilTO", "CivilQC", "PipingTO", "PipingQC", "Planning", "DCC", "Warehouse", "Machinery", "Manpower", "Setting", "IndexDCC"]
tab = lambda name, **k: click(name, "RadioButton", **k)
on = lambda: [t for t in TABS if find(t, "RadioButton").iface_selection_item.CurrentIsSelected]
button = lambda name, **k: click(name, "Button", **k)
screen(); scale(int(sys.argv[2])); start(exe); shot("login-light")


@check("opens on IndexDCC, and its Index button keeps that tab")
def _():
    button("مشاهده با داده نمونه", pause=5)
    main_window().set_focus(); shot("start")
    print("  size", main_window().rectangle()); assert on() == ["IndexDCC"], on()
    button("Index", pause=2); shot("index"); assert on() == ["IndexDCC"], on()


@check("every tab opens and is marked")
def _():
    last, menu = find("IndexDCC", "RadioButton").rectangle(), find("سایر بخش‌ها", "Button").rectangle(); print("  last tab ends at", last.right, "and the menus start at", menu.left); assert last.right <= menu.left
    for t in TABS:
        tab(t); shot(f"tab-light-{t}"); assert on() == [t], (t, on())


@check("Machinery: list has machines, print of one machine has only that one")
def _():
    tab("Machinery"); before = printed(); button("Print Preview", pause=.2); every = wait_print(before); time.sleep(3); shot("print-machinery"); close_browser()
    click("Machin", "CheckBox"); send_keys("{DOWN}"); time.sleep(.5)
    box = find("Machin", "ComboBox"); name = box.iface_value.CurrentValue; shot("machinery-chosen"); print("  chosen", name)
    assert name and any(name in " ".join(r) for r in every), "the chosen one is not in the full list"
    before = printed(); button("Print Preview", pause=.2); one = wait_print(before); time.sleep(2); shot("print-one-machine"); close_browser()
    rows = [r for r in one if len(r) > 3][1:]; print("  rows", len([r for r in every if len(r) > 3]) - 1, "->", len(rows), rows[:3])
    others = [r for r in rows if name not in " ".join(r)]; print("  rows without the name", others)
    assert len(rows) < len([r for r in every if len(r) > 3]) - 1 and len(others) <= 1
    button("پاک کردن گزینه‌ها"); assert box.iface_value.CurrentValue == "" and not find("Machin", "CheckBox").iface_toggle.CurrentToggleState


def excel(path):
    button("Excel", pause=2.5); shot("save-dialog")
    send_keys("^a"); send_keys(path.replace(" ", "{SPACE}")); send_keys("{ENTER}"); time.sleep(4); shot("after-excel"); send_keys("{ESC}"); time.sleep(.5)
    import openpyxl
    book = openpyxl.load_workbook(path); return [[("" if c is None else str(c)) for c in row] for row in book.worksheets[0].iter_rows(values_only=True)]


latin = lambda s: str(s).translate(str.maketrans("۰۱۲۳۴۵۶۷۸۹٫", "0123456789.")).replace("٬", "").replace(",", "").strip()


@check("Warehouse: Excel is the same as the print page, with and without a material")
def _():
    tab("Warehouse"); dates = [e.iface_value.CurrentValue for e in (find("Date From", "Edit"), find("Date To", "Edit"))]
    for n in range(2):
        if n:
            click("Material", "CheckBox"); send_keys("{DOWN}"); time.sleep(.5); print("  chosen", find("Material", "ComboBox").iface_value.CurrentValue); shot("warehouse-chosen")
        before = printed(); button("Print Preview", pause=.2); page = wait_print(before); time.sleep(1.5); shot(f"print-warehouse-{n}"); close_browser()
        sheet = excel(os.path.join(OUT, f"wh{n}.xlsx")); subprocess.run(["taskkill", "/f", "/im", "notepad.exe"], capture_output=True)
        have = {latin(c) for r in page for c in r}; sheet = [r for r in sheet if any(r)]
        page = [r for r in page if any(r)]
        def same(c):
            c = latin(c)
            try: return c in have or any(abs(float(c) - float(h)) < .01 for h in have if re.fullmatch(r"-?[\d.]+", h))
            except ValueError: return False
        missing = [c for r in sheet for c in r if c and not same(c)]
        print(f"  print {len(page)} rows, excel {len(sheet)} rows, excel cells not on the page: {missing[:10]}"); print("  ", sheet[:3], page[:3])
        assert len(sheet) > 1 and not missing
    button("پاک کردن گزینه‌ها"); shot("warehouse-cleared")
    assert find("Material", "ComboBox").iface_value.CurrentValue == "" and dates == [e.iface_value.CurrentValue for e in (find("Date From", "Edit"), find("Date To", "Edit"))]


@check("unsaved question: No stays, Yes leaves")
def _():
    tab("Planning"); button("Narrative", pause=2); button("افزایش بیشینه دما"); shot("daily-changed")
    tab("DCC", pause=1.5); shot("question"); send_keys("{ENTER}"); time.sleep(1.5); shot("question-no")
    find("افزایش بیشینه دما", "Button"); assert on() == ["Planning"], on()
    tab("DCC", pause=1.5); send_keys("{LEFT}{ENTER}"); time.sleep(2); shot("question-yes"); assert on() == ["DCC"], on()


def refresh(theme):
    def at(name, kind):
        r = find(name, kind).rectangle(); return r.mid_point().x, r.mid_point().y
    def go(label, name, kind="Button"):
        p = at(name, kind); mouse.move(coords=p); time.sleep(.4); frames(f"{theme}-{label}", lambda: mouse.click(coords=p)); time.sleep(.5)
    for t in ("Planning", "Warehouse", "Machinery", "Planning"): go("tab-" + t, t, "RadioButton")
    go("narrative", "Narrative"); go("back", "Planning", "RadioButton"); go("narrative2", "Narrative")
    for n in [x for x in (e.window_text() for e in main_window().descendants(control_type="RadioButton")) if re.match("نیروی|ماشین|یادداشت|فعالیت", x)]: go("daily-" + n.split(" ")[0], n, "RadioButton")
    go("civil", "CivilTO", "RadioButton"); go("boq", "BOQ"); go("dcc", "DCC", "RadioButton"); go("data", "DATA")


@check("refresh, light")
def _(): refresh("light")


@check("about window")
def _():
    send_keys("{F1}"); time.sleep(1.5); shot("about-light"); send_keys("{ESC}"); time.sleep(.5)


def open_menu():
    return [m.element_info.name for w in windows() for m in w.descendants(control_type="MenuItem") if m.element_info.name == "بانک گزارش روزانه" and m.is_visible()]


@check("dark theme: tabs, user menu, other parts")
def _():
    button("کاربر نمونه"); shot("user-menu-light"); click("پوسته تیره", pause=3); shot("dark-first")
    for t in TABS: tab(t); shot(f"tab-dark-{t}"); assert on() == [t]
    button("کاربر نمونه"); shot("user-menu-dark"); send_keys("{ESC}"); time.sleep(.4)
    button("سایر بخش‌ها"); shot("other-menu-dark"); assert open_menu(); send_keys("{ESC}"); time.sleep(.6); assert not open_menu(), "menu stays after Esc"
    button("سایر بخش‌ها"); assert open_menu(); tab("Setting"); shot("menu-left"); assert not open_menu(), "menu stays after a click elsewhere"
    button("سایر بخش‌ها"); click("صورت‌وضعیت", pause=2.5); shot("invoices-dark"); assert not open_menu(); print("  marked on a page without a tab", on())
    tab("Planning"); button("Narrative", pause=2); shot("daily-dark"); send_keys("{F1}"); time.sleep(1.5); shot("about-dark"); send_keys("{ESC}"); time.sleep(.5)


@check("refresh, dark")
def _(): refresh("dark")


@check("small window 1340x700")
def _():
    main_window().iface_transform.Resize(1340, 700); time.sleep(1); tab("Planning"); shot("small-planning"); button("Narrative", pause=2); shot("small-daily"); tab("Warehouse"); shot("small-warehouse")
    last, menu = find("IndexDCC", "RadioButton").rectangle(), find("سایر بخش‌ها", "Button").rectangle(); print("  small:", main_window().rectangle(), "last tab ends at", last.right, "and the menus start at", menu.left); assert last.right <= menu.left


@check("dark sign-in after a restart")
def _():
    main_window().close(); time.sleep(2); assert d.proc.poll() is not None, "still running"
    start(exe); shot("login-dark"); print("  taskbar icon in login-dark.png"); d.proc.kill()


finish()

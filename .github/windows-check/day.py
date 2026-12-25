import json
import driver as d
from driver import *
SERVER, ADMIN = r"localhost\SQLEXPRESS", r"Server=localhost\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=True;Initial Catalog=OfficeSample"
FILES = os.path.abspath("files"); os.makedirs(FILES, exist_ok=True)
ONE, TWO = "پیمانکار نمونه ۱", "پیمانکار نمونه ۲"
today = time.strftime("%Y-%m-%d"); yesterday = time.strftime("%Y-%m-%d", time.localtime(time.time() - 86400))
office_day = lambda date=today: json.loads(subprocess.run(["dotnet", "office-out/office.dll", "day", ADMIN, date], capture_output=True, text=True, encoding="utf-8", check=True).stdout)
stored = lambda: json.loads(open(os.path.join(HOME, "reports.json"), encoding="utf-8").read())
cell = lambda column, row: f"{column} Row {row}"


def office(user="101"):
    screen(1920, 1080); computer("office"); start()
    if not list(hits("نام سرور", "Edit")) and not list(hits("نام سرور")): tab("شبکه دفتر")
    fill("نام سرور", SERVER); fill("نام کاربری (خالی: حساب ویندوز)", user); fill("رمز عبور", "Office-" + user[-1]); fill("نام پایگاه داده", "OfficeSample")
    button("ورود", pause=0); find("سایر بخش‌ها", "Button", 30); time.sleep(1.5); daily()


def daily():
    button("سایر بخش‌ها"); click("گزارش روزانه", "MenuItem", pause=2); find("ذخیره گزارش", "Button")


def login_file(who, path):
    button("خروجی فایل", pause=1); click("نام پیمانکار", "ComboBox"); send_keys("{ESC}{HOME}"); 
    for _ in range(3):
        if find("نام پیمانکار", "ComboBox").iface_value.CurrentValue == who: break
        send_keys("{DOWN}"); time.sleep(.2)
    say("chosen", find("نام پیمانکار", "ComboBox").iface_value.CurrentValue); shot("export-window"); button("ساخت فایل ورود پیمانکار", pause=0); dialog(path); say(told("ذخیره شد")); button("بستن")


def first_time(file, user, password):
    start(); tab("بدون اتصال"); shot("contractor-first-start"); button("باز کردن فایل ورود", pause=0); dialog(file)
    find("نام کاربری دلخواه", "Edit"); fill("نام کاربری دلخواه", user); fill("رمز عبور دلخواه", password); fill("تکرار رمز", password); shot("choose-password"); begun = time.time(); button("ذخیره و ورود", pause=0); find("سایر بخش‌ها", "Button", 40); say(f"in after {time.time() - begun:.1f} s"); time.sleep(1.5); shot("contractor-first-page")


def sign_in(password, wait=True):
    fill("رمز عبور", password); send_keys("{ENTER}")
    if wait: find("سایر بخش‌ها", "Button", 40); time.sleep(1.5)


def activity(*values):
    """Types one line the way a person does: a letter opens a list, Tab goes on."""
    button("افزودن ردیف", pause=.4)
    for v in values: keys(v, .15); send_keys("{TAB}"); time.sleep(.15)


def part(start_of): return next(n for n in names("RadioButton") if n.startswith(start_of))


def number(column, row, value):
    """A small screen shows only some rows, so the arrows go to the one."""
    click(min((n for n in names() if n.startswith(column + " Row ")), key=lambda n: int(n.split()[-1])), pause=.3); send_keys("^{UP}" + "{DOWN}" * (row - 1), pause=.05); time.sleep(.2); keys(value, .2); send_keys("{ENTER}"); time.sleep(.2)


def excel():
    button("خروجی اکسل", pause=0); path = dialog(folder=FILES, kind=".xlsx"); time.sleep(1.5); say("opened by Windows:", programs()); shot("after-excel"); tidy(); assert os.path.getsize(path) > 3000; return path


def bring(path, button_name="ورود از اکسل"):
    """The office opens a file and stops at the preview."""
    button(button_name, pause=0); dialog(path); find("اعمال", "Button", 20); time.sleep(1.5); say(texts()); shot("import-preview")


def apply():
    button("اعمال", pause=0); say(told("نوشته، ")); shot("import-done"); button("بستن", pause=1.5)


computers = {}


@check("office: signs in, makes a login file for two contractors")
def _():
    office("102"); shot("office-daily"); login_file(ONE, os.path.join(FILES, "login1.gozaresh")); login_file(TWO, os.path.join(FILES, "login2.gozaresh")); quit()


@check("contractor 1, small laptop, no internet: opens the login file and chooses a password")
def _():
    computer("one"); screen(1366, 768); first_time(os.path.join(FILES, "login1.gozaresh"), "ali", "Karun-River-7")
    say("size", d.main().rectangle(), "tabs", names("RadioButton"), "buttons", names("Button")); send_keys("{F1}"); time.sleep(2); say(texts()); shot("about-offline"); send_keys("{ESC}"); time.sleep(.5)


@check("contractor 1: fills in the day and saves")
def _():
    tab("Planning"); shot("planning-contractor"); button("Narrative", pause=2); shot("daily-empty"); say(names("RadioButton")); say(names("Edit"))
    tab("آفتابی"); fill("بیشینه دما", "۱۴"); fill("کمینه", "3"); click("شیفت", "ComboBox"); send_keys("{DOWN}{ENTER}"); time.sleep(.3); shot("daily-weather")
    activity("ش", "واحد ۱۰۰", "قالب‌بندی", "قالب‌بندی فونداسیون محور A تا C", "F-101", "فونداسیون", "A-C", "۱۲.۵", "متر مر"); shot("activity-1")
    activity("ا", "واحد ۲۰۰", "بتن‌ریزی", "بتن‌ریزی پدستال‌ها", "P-210", "پدستال", "1-4", "32", "متر مک"); send_keys("{ENTER}"); time.sleep(.4); shot("activity-2")
    tab(part("نیروی")); time.sleep(.8); say(names()[:60]); number("بومی روز", 7, "5"); number("غیربومی شب", 11, "2"); shot("people")
    tab(part("ماشین")); time.sleep(.8); number("فعال روز", 1, "1"); number("در تعمیر", 5, "1"); shot("machines")
    tab(part("یادداشت")); time.sleep(.5); fill("مسائل پیمانکار", "نقشه محور D لازم است."); shot("notes")
    button("ذخیره گزارش", pause=1.5); say(texts()); shot("saved")
    report = stored()["reports"]; say(json.dumps(report, ensure_ascii=False)); assert len(report) == 1
    r = report[0]; assert [n["qty"] for n in r["narratives"]] == [12.5, 32] and r["narratives"][0]["uom"] == "متر مربع" and r["weather"]["tempMax"] == 14 and r["comments"]["contractor"], r


@check("contractor 1: No keeps the work when closing with unsaved changes, and it is there after a restart")
def _():
    tab(part("فعالیت")); button("افزایش بیشینه دما"); d.main().close(); time.sleep(1); shot("unsaved-question"); answer(False); assert d.proc.poll() is None; button("ذخیره گزارش", pause=1.5); quit()
    start(); shot("contractor-sign-in"); say(names()); sign_in("wrong-password-1", False); say(told("نام کاربری یا رمز عبور درست نیست")); shot("wrong-password"); sign_in("Karun-River-7"); daily(); shot("second-start")
    assert stored()["reports"][0]["weather"]["tempMax"] == 15 and find("بیشینه دما", "Edit").iface_value.CurrentValue == "۱۵"


@check("contractor 1: yesterday gets its own number, then print, PDF and Excel without internet")
def _():
    button("روز قبل", pause=1.5); shot("yesterday"); say("number", find("شماره", "Edit").iface_value.CurrentValue); activity("ا", "واحد ۱۰۰", "آرماتوربندی", "", "", "", "", "4.5", "تن"); button("ذخیره گزارش", pause=1.5); say(texts())
    button("روز بعد", pause=1.5); button("چاپ", pause=9); say("opened by Windows:", programs()); shot("print"); tidy()
    button("PDF", pause=0); pdf = dialog(folder=FILES, kind=".pdf"); end = time.time() + 60
    while not os.path.exists(pdf) and time.time() < end: time.sleep(.5)
    time.sleep(2); say("PDF", os.path.getsize(pdf)); shot("pdf"); tidy(); computers["one"] = excel()


@check("contractor 1: goods received, and the .gozaresh file")
def _():
    tab("Warehouse"); shot("warehouse-contractor"); button("ورود کالا به انبار", pause=2); shot("goods"); button("افزودن ردیف", pause=.5)
    for v in ("1405/10/04", "میلگرد"): keys(v, .2); send_keys("{TAB}"); time.sleep(.6); shot("goods-row")
    if [w for w in windows() if w.window_text() != "سامانه پیمانکاران"] or list(hits("انتخاب", "Button")): send_keys("{ENTER}"); time.sleep(.5)
    for v in ("۱۲۵۰.۵", "BL-77"): keys(v, .2); send_keys("{TAB}"); time.sleep(.2)
    shot("goods-filled"); button("ذخیره", pause=1.5); say(texts()); shot("goods-saved"); say(json.dumps({k: v for k, v in stored().items() if k != "reports"}, ensure_ascii=False)[:3000])
    daily(); button("خروجی فایل", pause=1); shot("contractor-export"); button("ساخت فایل", pause=0); computers["goods"] = dialog(folder=FILES, kind=".gozaresh"); say(told("ذخیره شد")); button("بستن")


@check("contractor 2, Persian Windows: the same day")
def _():
    subprocess.run(["powershell", "-c", "Set-Culture fa-IR"], check=True)
    try:
        computer("two"); first_time(os.path.join(FILES, "login2.gozaresh"), "reza", "Dena-Mountain-8"); daily()
        tab("ابری"); fill("بیشینه دما", "20"); activity("ا", "واحد ۳۰۰", "نصب ستون فلزی", "نصب ستون دهانه اول", "C-301", "ستون", "1-2", "۲٫۲۵", "عدد"); shot("two-activity")
        tab(part("نیروی")); time.sleep(.8); number("بومی روز", 12, "9"); tab(part("ماشین")); time.sleep(.8); number("فعال روز", 1, "2"); button("ذخیره گزارش", pause=1.5); say(texts()); shot("two-saved")
        computers["two"] = excel(); quit()
    finally: subprocess.run(["powershell", "-c", "Set-Culture en-US"], check=True)


@check("office: imports both files into the same day")
def _():
    office()
    for who in ("one", "two"): bring(computers[who]); apply(); say(json.dumps(office_day(), ensure_ascii=False)); shot("office-after-" + who)
    day = office_day(); say(json.dumps(office_day(yesterday), ensure_ascii=False))
    assert [w.split("|")[0] for w in day["Work"]] == [ONE, ONE, TWO] and [w.split("|")[8] for w in day["Work"]] == ["12.5", "32", "2.25"], day["Work"]
    assert sorted(p for p in day["People"]) == sorted([f"{ONE}|استادکار قالب‌بند|5|0|0|0|0|0", f"{ONE}|جوشکار|0|0|0|0|2|0", f"{TWO}|مونتاژکار|9|0|0|0|0|0"]), day["People"]
    assert len(day["Machines"]) == 3 and "نقشه محور D" in day["Notes"] and day["Weather"].startswith("آفتابی"), day


@check("office: the .gozaresh file with the goods of contractor 1")
def _():
    office("102"); bring(computers["goods"], "ورود فایل"); apply(); day = office_day(); say(json.dumps(day, ensure_ascii=False)); assert len(day["Goods"]) == 1 and "1250.5" in day["Goods"][0] and ONE in day["Goods"][0] and len(day["Work"]) == 3, day


@check("office: unsaved work stays marked as unsaved when no file is chosen")
def _():
    office(); button("افزایش بیشینه دما"); button("ورود از اکسل", pause=0); answer(True); time.sleep(1); send_keys("{ESC}"); time.sleep(1); shot("no-file-chosen")
    d.main().close(); time.sleep(1); shot("asks-again"); assert d.proc.poll() is None, "closed without asking, the change is lost"; answer(True); time.sleep(2)


@check("office: the same file again changes nothing")
def _():
    office(); before = office_day(); bring(computers["one"]); assert not find("اعمال", "Button").is_enabled(); button("بستن", pause=1); assert office_day() == before


@check("contractor 1: corrects the day; the office replaces only those rows")
def _():
    quit(); computer("one"); screen(1366, 768); start(); sign_in("Karun-River-7"); daily(); number("مقدار", 1, "13.75"); shot("corrected"); button("ذخیره گزارش", pause=1.5); os.remove(computers["one"]); path = excel(); quit()
    office(); bring(path); button("جایگزینی همه موارد متفاوت"); shot("replace-all"); apply(); day = office_day(); say(json.dumps(day, ensure_ascii=False))
    assert sorted(w.split("|")[8] for w in day["Work"]) == ["13.75", "2.25", "32"], day["Work"]


@check("forgotten password: used, foreign and new login files")
def _():
    office("102"); login_file(ONE, os.path.join(FILES, "login1-new.gozaresh")); quit(); computer("one"); screen(1366, 768); start()
    for file, answer_ in (("login1", "قبلاً استفاده شده"), ("login2", "مال «")): button("رمز را فراموش کرده‌ام", pause=0); dialog(os.path.join(FILES, file + ".gozaresh")); say(told(answer_)); shot("refused-" + file)
    button("رمز را فراموش کرده‌ام", pause=0); dialog(os.path.join(FILES, "login1-new.gozaresh")); fill("رمز عبور دلخواه", "Zagros-Snow-9"); fill("تکرار رمز", "Zagros-Snow-9"); button("ذخیره و ورود", pause=0); find("سایر بخش‌ها", "Button", 40); time.sleep(1); assert len(stored()["reports"]) == 2; quit()
    start(); sign_in("Karun-River-7", False); told("نام کاربری یا رمز عبور درست نیست"); sign_in("Zagros-Snow-9"); daily(); shot("after-reset"); quit()


@check("office: someone of Planning, who imports the Excel files, can make a login file too")
def _():
    office("101"); login_file(TWO, os.path.join(FILES, "login2-new.gozaresh")); shot("planning-login-file")


finish()

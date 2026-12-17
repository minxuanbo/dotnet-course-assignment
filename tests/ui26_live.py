"""#26 仅在 TEST 放行后运行。参数依次为受限配置、Chrome、Edge。"""
import json
import subprocess
import sys
import traceback
from pathlib import Path
from urllib.parse import urlsplit

from playwright.sync_api import sync_playwright
from browser_ui import ROOT, OUTPUT, measure
from ui26_fixture import begin_review, plan, prepare


def confirm(page, button, wording, status=303):
    messages = []
    def accept(dialog):
        messages.append(dialog.message)
        if wording in dialog.message:
            dialog.accept()
        else:
            dialog.dismiss()
    page.once("dialog", accept)
    with page.expect_response(lambda r: r.request.method == "POST") as response:
        button.click()
    assert messages and wording in messages[0] and response.value.status == status


def verify(admin, group, base, folder, checkpoint=None, majors=None):
    rows = []
    def check(page, label, *words):
        body = page.locator("main").inner_text()
        assert all(word in body for word in words), label
        if label in ("P09-double", "P09-invalidated", "P09-after-exit"):
            page.locator("article").first.evaluate("e => e.scrollIntoView()")
        rows.append(measure(page, label, folder))

    pages = prepare(admin, group, majors)
    lead, joint, first, second, third = (pages[k] for k in ("T01", "T02", "S01", "S02", "S03"))
    a, b = group.titles
    one, two = (group.accounts[k] for k in ("S01", "S02"))
    for page in pages.values():
        page.set_default_timeout(12000)
    assert not first.locator('#navigation a[href="/users"]').count()
    assert not lead.locator('#navigation a[href="/me/result"]').count()
    check(joint, "P13-accepted", a, "已接受")
    check(lead, "P12-invite", "邀请进度")
    check(pages["T03"], "P08-published", "发布成功", b)
    admin.goto(base + "/users?q=" + group.prefix)
    check(admin, "P02-users", "共 6 条")
    admin.locator("tr").filter(has_text=one).get_by_text("分配角色").click()
    check(admin, "P04-grant", one, "学生")
    admin.goto(base + "/roles?q=教师")
    check(admin, "P03-roles", "教师")
    admin.goto(f"{base}/batches?year={group.year}")
    check(admin, "P05-batch", "开放中", "可审核")
    first.goto(base + "/account/password")
    check(first, "P01-password", "修改密码")
    first.goto(base + "/me/applications")
    check(first, "P09-empty", "暂无报名")
    first.goto(base + "/topics?pageSize=10")
    first.get_by_text("下一页", exact=True).click()
    assert "第 2 页" in first.locator("main").inner_text()
    first.locator("select[name=year]").select_option(str(group.year))
    first.locator("input[name=q]").fill(group.prefix)
    first.get_by_role("button", name="查询").click()
    check(first, "P06-filter", "第 1 页", "共 2 条", a, b)
    original = first.url
    first.locator("tbody tr").filter(has_text=a).get_by_text("详情").click()
    check(first, "P07-detail", a, "剩余 1 人", group.accounts["T02"])
    first.get_by_text("返回列表").click()
    assert first.url == original
    first.set_viewport_size(dict(width=390, height=844))
    first.locator("#menu").click()
    assert first.locator("#navigation").is_visible()
    first.locator("#menu").click()
    assert first.locator(".catalog-table").evaluate("e=>e.scrollWidth>e.clientWidth")
    check(first, "P06-narrow", a)
    first.set_viewport_size(dict(width=group.width, height=group.height))
    first.locator("input[name=q]").fill(group.prefix+"无匹配")
    first.get_by_role("button", name="查询").click()
    check(first, "P06-empty", "没有符合条件的记录", "清空筛选")
    first.get_by_text("清空筛选").click()
    assert first.locator("input[name=q]").input_value() == ""

    def detail(page, title):
        page.goto(f"{base}/topics?year={group.year}&q={group.prefix}")
        page.locator("tbody tr").filter(has_text=title).get_by_text("详情").click()
    def counts(label, registered, remaining):
        detail(third, a)
        check(third, label, f"已报名 {registered} 人", f"剩余 {remaining} 人",
              group.accounts["T02"], *(majors or []))
    if checkpoint:
        counts("V10-published-A", 0, 1)
        detail(third, b)
        check(third, "V07-published-B", b, "剩余 2 人")
        outsider = pages["T03"]
        detail(third, a)
        assert outsider.goto(base + urlsplit(third.url).path + "/applications").status == 403
        checkpoint("published")

    def apply(page, title):
        detail(page, title)
        page.locator("#statement").fill("希望参与本课题的数据分析与验证。")
        page.get_by_role("button", name="提交报名").click()
        assert "报名已提交" in page.locator("main").inner_text()
    def article(page, key):
        return page.locator("article").filter(has_text=key)
    apply(third, b)
    confirm(third, third.get_by_text("撤回报名", exact=True), "撤回")
    check(third, "P09-withdrawn", "已撤回")
    apply(first, a)
    apply(first, b)
    apply(second, a)
    begin_review(admin, base, group.year)
    first.locator("select[name=year]").select_option(str(group.year))
    first.get_by_role("button", name="查询").click()
    check(first, "P09-double", a, b, "待审核 2 / 3")
    assert first.locator("article .Pending").count() == 2
    for teacher in (lead, joint):
        detail(teacher, a)
        assert "已报名 2 人" in teacher.locator("main").inner_text()
        teacher.get_by_text("报名名单", exact=True).click()
    check(joint, "P10-pending", one, two, "剩余 1 人")
    if checkpoint:
        counts("V10-pending", 2, 1)
        mine = first.url
        first.goto(base + "/me/result")
        check(first, "V21-pending", "尚未匹配")
        first.goto(mine)
        checkpoint("pending")
    confirm(joint, article(joint, one).get_by_text("审核通过", exact=True), "失效")
    check(joint, "P10-approved", "剩余 0 人", "已通过")
    first.reload()
    assert "已通过" in article(first, a).inner_text()
    assert "失效" in article(first, b).inner_text()
    check(first, "P09-invalidated", "已被其他课题录取")
    assert not first.locator("form[data-exit]").count()
    confirm(lead, article(lead, two).get_by_text("审核通过", exact=True), "失效", 409)
    check(lead, "P10-conflict", "名额已满", "仍待审核")
    lead.get_by_text("刷新名单").click()
    assert "待审核" in article(lead, two).inner_text()
    assert not article(lead, two).get_by_text("审核通过", exact=True).count()
    detail(third, a)
    check(third, "P07-full", "已满", "剩余 0 人")
    assert not third.locator("#apply").count()
    if checkpoint:
        counts("V10-approved", 2, 0)
        first.goto(base + "/me/result")
        check(first, "V21-approved", a, "已通过", group.accounts["T01"], group.accounts["T02"])
        assert b not in first.locator("main").inner_text()
        first.goto(mine)
        checkpoint("approved")
    form = article(joint, one).locator("form[data-exit]")
    form.locator("textarea").fill("已完成线下沟通，确认退出。")
    form.get_by_text("办理退出", exact=True).click()
    check(joint, "P10-confirm", "线下沟通", one, a, "释放 1 个名额")
    form.get_by_role("button", name="确认办理退出").click()
    check(joint, "P10-released", "已退出", "剩余 1 人")
    first.reload()
    assert "已退出" in article(first, a).inner_text()
    assert "待审核" in article(first, b).inner_text()
    assert "已被其他课题录取" not in article(first, b).inner_text()
    check(first, "P09-after-exit", "已退出", "待审核 1 / 3")
    first.goto(base + "/me/result")
    check(first, "P11-exited", "已退出，当前没有归属课题")
    if checkpoint:
        counts("V10-exited", 1, 1)
        assert not third.locator("form[data-exit]").count()
        checkpoint("exited")
    lead.reload()
    confirm(lead, article(lead, two).get_by_text("审核通过", exact=True), "失效")
    check(lead, "P10-replaced", "剩余 0 人", "已退出")
    second.goto(base + "/me/result")
    check(second, "P11-result", a, group.accounts["T01"], group.accounts["T02"], "已通过")
    for teacher, role in ((lead, "主指导"), (joint, "联合指导")):
        teacher.goto(f"{base}/me/advisees?year={group.year}")
        check(teacher, "P14-" + role, two, a)
        assert role in teacher.locator("tbody").inner_text() and one not in teacher.locator("tbody").inner_text()
    if checkpoint:
        counts("V10-replaced", 1, 0)
        checkpoint("replaced")
    return rows


def run(pw, config, exe, group, checkpoint=None, majors=None, scenario=verify):
    folder = OUTPUT / "live" / group.prefix
    folder.mkdir(parents=True)
    dll = ROOT / "tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll"
    with subprocess.Popen(["dotnet", dll, "--ui26-host", config], cwd=ROOT / "src/Graduation.Web",
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                          text=True) as host:
        try:
            base = host.stdout.readline().strip().rstrip("/")
            assert urlsplit(base).hostname == "localhost"
            browser = pw.chromium.launch(executable_path=exe)
            try:
                page = browser.new_page(viewport=dict(width=group.width, height=group.height),
                                        locale="zh-CN", ignore_https_errors=True)
                page.goto(base + "/login")
                page.locator("#Account").fill("admin")
                page.locator("#Password").fill(json.loads(config.read_text(encoding="utf-8-sig"))["Passwords"]["admin"])
                page.get_by_role("button", name="登录").click()
                page.wait_for_url(base + "/workspace", timeout=12000)
                rows = scenario(page, group, base, folder, checkpoint, majors)
                record = dict(browser=group.browser, version=browser.version, year=group.year,
                              prefix=group.prefix, measurements=rows)
                (folder / "result.json").write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding="utf8")
                print("PASS", group.browser, browser.version, group.width, group.year, len(rows), flush=True)
            finally:
                browser.close()
        finally:
            host.stdin.close()
            host.wait(timeout=15)


if __name__ == "__main__":
    config, chrome, edge = sys.argv[1:4]
    with sync_playwright() as pw:
        for group in plan():
            if sys.argv[4:] and group.browser + str(group.width) not in sys.argv[4:]:
                continue
            try:
                print("START", group.browser, group.width, group.prefix, group.year, flush=True)
                run(pw, Path(config).resolve(), chrome if group.browser == "Chrome" else edge, group)
            except Exception as error:
                print("FAIL", type(error).__name__, [(Path(f.filename).name, f.lineno)
                      for f in traceback.extract_tb(error.__traceback__) if "ui26" in f.filename])
                sys.exit(1)

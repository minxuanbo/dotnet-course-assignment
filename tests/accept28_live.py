"""Run the isolated #28 browser acceptance with deployer DB checkpoints."""
import json
import sys
import time
import traceback
from pathlib import Path

from playwright.sync_api import sync_playwright
from browser_ui import measure
from ui26_fixture import Group, begin_review, prepare
from ui26_live import confirm, run


def quota_order(admin, group, base, folder, checkpoint, majors):
    actors = prepare(admin, group, majors)
    lead, joint, first, second, third = (actors[key] for key in ("T01", "T02", "S01", "S02", "S03"))
    title = group.titles[0]
    first.goto(f"{base}/topics?year={group.year}&q={group.prefix}")
    first.locator("tbody tr").filter(has_text=title).get_by_text("详情").click()
    detail = first.url.split("?", 1)[0]
    roster = detail + "/applications"
    for student in (first, second, third):
        student.goto(detail)
        student.locator("#statement").fill("独立验收报名陈述。")
        student.get_by_role("button", name="提交报名").click()
        student.get_by_text("报名已提交", exact=False).wait_for()

    def row(page, student):
        return page.locator("article").filter(has_text=group.accounts[student])

    begin_review(admin, base, group.year)
    joint.goto(roster)
    reject = row(joint, "S03").locator('form[action*="/reject"]')
    reject.locator("textarea").fill("课题方向暂不匹配。")
    with joint.expect_response(lambda r: r.request.method == "POST") as rejected:
        reject.get_by_role("button", name="审核不通过").click()
    assert rejected.value.status == 303
    assert "不通过" in row(joint, "S03").inner_text()

    def saved_form(form):
        return form.evaluate("""form => [form.action, Object.fromEntries(new FormData(form))]""")

    first.goto(f"{base}/me/applications?year={group.year}")
    first_withdraw = saved_form(first.locator('form[action*="/withdraw"]'))
    approve_second = saved_form(row(joint, "S02").locator('form[action*="/approve"]'))
    assert "已通过 0 / 1" in joint.locator("main").inner_text()
    rows = [measure(joint, "X11-before-edit", folder)]

    lead.goto(detail)
    lead.get_by_text("编辑课题", exact=True).click()
    lead.locator("#Quota").fill("2")
    with lead.expect_response(lambda r: r.request.method == "POST") as edited:
        lead.get_by_role("button", name="保存修改", exact=True).click()
    assert edited.value.status == 303
    lead.goto(detail)
    assert "已通过 0 / 2" in lead.locator("main").inner_text()
    topic_withdraw = saved_form(lead.locator("form.withdraw-topic"))
    rows.append(measure(lead, "X11-edited-first", folder))

    confirm(joint, row(joint, "S01").get_by_text("审核通过", exact=True), "失效")
    for actor, (url, fields) in ((first, first_withdraw), (lead, topic_withdraw)):
        fields.update(Confirmed="true", Reason="独立验收撤回")
        assert actor.request.post(url, form=fields, max_redirects=0).status == 409
    url, fields = approve_second
    fields["Confirmed"] = "true"
    assert joint.request.post(url, form=fields, max_redirects=0).status == 303
    lead.goto(roster)
    assert "已通过 2 / 2" in lead.locator("main").inner_text()
    assert "已通过" in row(lead, "S01").inner_text() and "已通过" in row(lead, "S02").inner_text()
    rows.append(measure(lead, "X11-new-quota", folder))
    print("PASS X11 edit 303, approve 303, stale application/topic withdraw 409, second approve 303, 2/2",
          flush=True)
    return rows


def main():
    config, edge, work, year = sys.argv[1:5]
    if sys.argv[5:] == ["--quota"]:
        with sync_playwright() as pw:
            run(pw, Path(config), edge, Group("Edge", 1366, 768, int(year), f"A28-{int(year)}"),
                scenario=quota_order)
        return
    shared = Path(work).resolve(strict=True)
    group = Group("Edge", 1366, 768, int(year), f"A28-{int(year)}")
    assert not any(shared.glob("*.request")), "Use a new checkpoint directory"

    def checkpoint(stage):
        (shared / f"{stage}.request").touch(exist_ok=False)
        print("DB CHECKPOINT", stage, flush=True)
        deadline = time.monotonic() + 240
        while time.monotonic() < deadline:
            snapshot = shared / f"{stage}.db.json"
            if snapshot.is_file():
                record = json.loads(snapshot.read_text(encoding="utf-8-sig"))
                assert record, "Empty DB snapshot"
                return
            time.sleep(0.5)
        raise TimeoutError(f"DB checkpoint {stage}")

    with sync_playwright() as pw:
        run(pw, Path(config), edge, group, checkpoint, ["软件工程", "计算机科学与技术"])


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print("FAIL", type(error).__name__, [(Path(f.filename).name, f.lineno)
              for f in traceback.extract_tb(error.__traceback__) if "28" in f.filename or "26" in f.filename])
        sys.exit(1)
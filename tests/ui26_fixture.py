"""#26 独立夹具。直接运行只生成计划，无网络、无配置读取或数据库写入。"""
import secrets
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone


@dataclass(frozen=True)
class Group:
    browser: str
    width: int
    height: int
    year: int
    prefix: str

    @property
    def accounts(self):
        return {key: f"{self.prefix}-{key}" for key in ("T01", "T02", "T03", "S01", "S02", "S03")}

    @property
    def titles(self):
        return (f"{self.prefix} 甲 校园能耗可视化", f"{self.prefix} 乙 实验室预约数据分析")


def plan():
    run = secrets.token_hex(5)
    years = iter(secrets.SystemRandom().sample(range(4000, 9000), 4))
    return [Group(browser, w, h, next(years), f"UI26-{run}-{browser[0]}{w}")
            for browser in ("Chrome", "Edge") for w, h in ((1366, 768), (1920, 1080))]


def fill_batch(page, year):
    now = datetime.now(timezone(timedelta(hours=8)))
    page.locator("#SchoolYear").fill(str(year))
    page.locator("#WishLimit").fill("3")
    for field, days in (("RegStart", -1), ("RegEnd", 1), ("ReviewStart", 1), ("ReviewEnd", 2)):
        value = (now + timedelta(days=days)).strftime("%Y-%m-%dT%H:%M")
        page.locator(f"#{field}").fill(value)


def begin_review(admin, base, year):
    admin.goto(f"{base}/batches?year={year}")
    admin.get_by_text("编辑批次", exact=True).click()
    now = datetime.now(timezone(timedelta(hours=8)))
    transition = (now - timedelta(minutes=1)).strftime("%Y-%m-%dT%H:%M")
    admin.locator("#RegEnd").fill(transition)
    admin.locator("#ReviewStart").fill(transition)
    admin.get_by_role("button", name="保存批次").click()
    admin.get_by_text("已保存批次。").wait_for()


def fill_user(page, account, role):
    page.locator("#Login").fill(account)
    page.locator("#DisplayName").fill(account)
    page.locator("#RoleId").select_option(label=role)
    if role == "学生":
        page.locator("#StudentNo").fill(account)
        page.locator("#MajorId").select_option(label="软件工程")
    else:
        page.locator("#EmployeeNo").fill(account)


def fill_topic(page, year, title, quota):
    page.locator("#BatchId").select_option(label=f"{year}–{year + 1} 学年")
    page.locator("#Title").fill(title)
    page.locator("#Summary").fill(f"{title}，分析校园数据。")
    page.locator("#Requirements").fill("掌握基础数据处理")
    page.locator("#Quota").fill(str(quota))
    page.locator("#MajorIds").select_option(label="软件工程")


def prepare(admin, group, majors=None):
    """放行后由已核定 Graduation_Test 的本机测试站传入管理员页面。返回各自隔离的浏览器会话。"""
    from urllib.parse import urlsplit

    origin = urlsplit(admin.url)
    if origin.scheme != "https" or origin.hostname not in ("localhost", "127.0.0.1"):
        raise ValueError("仅允许本机 HTTPS 测试站")
    base = f"https://{origin.netloc}"
    year_url = f"{base}/batches?year={group.year}"
    admin.goto(year_url)
    if not admin.get_by_text("共 0 条", exact=False).is_visible():
        raise ValueError("无法确认学年空闲，请重新生成夹具")
    admin.goto(base + "/batches/new")
    fill_batch(admin, group.year)
    admin.get_by_role("button", name="保存批次").click()
    admin.get_by_text("已保存批次。").wait_for()
    admin.goto(year_url)
    admin.get_by_role("button", name="打开报名").click()
    admin.get_by_text("已打开报名开关。").wait_for()

    pages = {}
    for key, account in group.accounts.items():
        admin.goto(base + "/users/new")
        fill_user(admin, account, "学生" if key.startswith("S") else "教师")
        admin.get_by_role("button", name="新建用户并生成临时密码").click()
        page = admin.context.browser.new_page(viewport=dict(width=group.width, height=group.height),
                                              locale="zh-CN", ignore_https_errors=True)
        # 发放和首次改密页面不截图、不保存登录状态、不记录表单值。
        try:
            temporary = admin.locator("main code").inner_text()
            password = secrets.token_hex(16)
            for value in (temporary, password):
                page.goto(base + "/login")
                page.locator("#Account").fill(account)
                page.locator("#Password").fill(value)
                page.get_by_role("button", name="登录").click()
                if value == temporary:
                    page.locator("#CurrentPassword").fill(temporary)
                    page.locator("#NewPassword").fill(password)
                    page.locator("#ConfirmPassword").fill(password)
                    page.get_by_role("button", name="保存密码").click()
                    page.wait_for_url(base + "/login")
            page.wait_for_url(base + "/workspace")
        except Exception:
            raise RuntimeError(f"{key} 新建或首次登录失败") from None
        pages[key] = page
    admin.goto(base + "/workspace")

    for teacher, title, quota in zip(("T01", "T03"), group.titles, (1, 2)):
        page = pages[teacher]
        page.goto(base + "/topics/new")
        fill_topic(page, group.year, title, quota)
        if majors and teacher == "T01":
            page.locator("#MajorIds").select_option(label=majors)
        page.get_by_role("button", name="发布课题").click()
        page.get_by_role("heading", name="发布成功").wait_for()

    lead, joint = pages["T01"], pages["T02"]
    lead.get_by_text("邀请联合指导教师", exact=True).click()
    lead.get_by_text("查找教师", exact=True).click()
    lead.locator("#q").fill(group.accounts["T02"])
    lead.get_by_role("button", name="查询").click()
    lead.locator("tbody tr").filter(has_text=group.accounts["T02"]).get_by_text("发送邀请").click()
    joint.goto(base + "/me/invitations")
    joint.locator("tbody tr").filter(has_text=group.titles[0]).get_by_text("接受", exact=True).click()
    joint.get_by_text("已接受", exact=True).wait_for()
    return pages


if __name__ == "__main__":
    for group in plan():
        print(group.browser, group.width, group.height, group.year, group.prefix)

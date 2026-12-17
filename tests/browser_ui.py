"""#26 无库回归。Release 构建后传入 Chrome、Edge 可执行文件路径。"""
import json
import os
import subprocess
import sys
from pathlib import Path

from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "TestResults" / "ui26"
SIZES = [(1366, 768), (1920, 1080), (390, 844)]


def measure(page, label, folder):
    width, height, client, scroll = page.evaluate("""() => [
        innerWidth, innerHeight, document.documentElement.clientWidth,
        document.documentElement.scrollWidth]""")
    assert page.viewport_size == dict(width=width, height=height)
    page.screenshot(path=folder / f"{label}.png")
    print(folder.name, label, width, height, client, scroll)
    assert scroll <= client, f"{label} 页面横向溢出 {scroll - client}px"
    return dict(page=label, width=width, height=height, client=client, scroll=scroll)


def login(page, url, folder):
    assert page.goto(url + "/login").status == 200
    assert page.locator("header").bounding_box()["height"] == 56
    account = page.get_by_label("账号")
    password = page.locator("#Password")
    submit = page.get_by_role("button", name="登录")
    result = [measure(page, "login", folder)]
    page.keyboard.press("Tab")
    assert account.evaluate("e => getComputedStyle(e).outlineWidth") == "2px"
    page.keyboard.press("Tab")
    assert page.locator("#account-error").is_visible()
    submit.click()
    assert account.evaluate("e => e === document.activeElement")
    account.fill(folder.name)
    assert page.locator("#account-error").is_hidden()
    page.locator(".secret button").click()
    assert password.get_attribute("type") == "text"
    page.locator(".secret button").click()
    assert password.get_attribute("type") == "password"
    password.fill("local-example")
    # 在导航发生前记录表单是否锁定，避免靠网络速度推断防重复提交效果。
    page.evaluate("""() => window.addEventListener("submit", e => {
        sessionStorage.locked = e.submitter.disabled
    })""")
    with page.expect_response(lambda r: r.request.method == "POST") as response:
        submit.click()
    assert response.value.status == 503, response.value.status
    assert page.evaluate("sessionStorage.locked") == "true", "U10 提交中仍可重复点击"
    assert "登录服务暂不可用" in page.locator("[role=alert]").inner_text()
    assert account.input_value() == folder.name and not password.input_value()
    assert submit.is_enabled()
    result.append(measure(page, "unavailable", folder))
    return result


def matrix(url, chrome, edge):
    rows = []
    with sync_playwright() as pw:
        for name, path in [("Chrome", chrome), ("Edge", edge)]:
            browser = pw.chromium.launch(executable_path=path)
            print(name, browser.version)
            for width, height in SIZES:
                folder = OUTPUT / f"{name}-{width}"
                folder.mkdir(parents=True, exist_ok=True)
                page = browser.new_page(viewport=dict(width=width, height=height),
                                        locale="zh-CN", ignore_https_errors=True)
                page.set_default_timeout(8000)
                for row in login(page, url, folder):
                    rows.append(dict(browser=name, version=browser.version, **row))
                page.close()
            browser.close()
    (OUTPUT / "login.json").write_text(json.dumps(rows, indent=2), encoding="utf8")


if __name__ == "__main__":
    with subprocess.Popen(
        ["dotnet", "bin/Release/net10.0/Graduation.Web.dll", "--urls=https://127.0.0.1:0",
         "--ConnectionStrings:Graduation="],
        cwd=ROOT / "src/Graduation.Web", stdout=subprocess.PIPE, text=True,
        encoding="utf8", errors="replace", env={**os.environ, "ASPNETCORE_ENVIRONMENT": "Production"}
    ) as server:
        try:
            for line in server.stdout:
                if "Now listening on:" in line:
                    matrix(line.split()[-1], *sys.argv[1:])
                    break
            else:
                raise RuntimeError("Release HTTPS 启动失败")
        finally:
            server.terminate()

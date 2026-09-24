from __future__ import annotations

import ctypes
import subprocess
import time
from pathlib import Path
from ctypes import wintypes

from PIL import Image, ImageDraw, ImageFont, ImageGrab


ROOT = Path(__file__).resolve().parents[2]
EXE = ROOT / "dist" / "RongView.exe"
OUT = ROOT / "软著" / "界面截图"
SAMPLE = OUT / "soft_copyright_sample.png"

user32 = ctypes.windll.user32


SW_RESTORE = 9


def create_sample_image() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    img = Image.new("RGB", (1280, 820), "#f4f7fb")
    draw = ImageDraw.Draw(img)
    try:
        title_font = ImageFont.truetype(r"C:\Windows\Fonts\simhei.ttf", 56)
        body_font = ImageFont.truetype(r"C:\Windows\Fonts\simhei.ttf", 30)
    except Exception:
        title_font = None
        body_font = None
    draw.rectangle((0, 0, 1280, 820), fill="#f4f7fb")
    draw.rectangle((80, 80, 1200, 740), outline="#4169e1", width=8)
    draw.text((150, 170), "荣学长看图软件", fill="#1f2937", font=title_font)
    draw.text((150, 260), "软著申请界面截图测试图", fill="#475569", font=body_font)
    draw.text((150, 335), "用于展示图片浏览、缩放、截图标注和贴图参考功能", fill="#475569", font=body_font)
    for i, color in enumerate(["#ef4444", "#f59e0b", "#22c55e", "#3b82f6", "#8b5cf6"]):
        draw.ellipse((160 + i * 120, 470, 245 + i * 120, 555), fill=color)
    draw.rounded_rectangle((150, 620, 1130, 690), radius=18, fill="#e2e8f0")
    draw.text((190, 638), "荣学长看图 / RongView V1.0 - 本地图片查看与截图标注工具", fill="#334155", font=body_font)
    img.save(SAMPLE)


def enum_windows_for_pid(pid: int) -> list[int]:
    hwnds: list[int] = []
    enum_proc_type = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)

    def callback(hwnd, lparam):
        if not user32.IsWindowVisible(hwnd):
            return True
        proc_id = wintypes.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(proc_id))
        if proc_id.value == pid:
            hwnds.append(hwnd)
        return True

    user32.EnumWindows(enum_proc_type(callback), 0)
    return hwnds


def get_window_text(hwnd: int) -> str:
    length = user32.GetWindowTextLengthW(hwnd)
    buf = ctypes.create_unicode_buffer(length + 1)
    user32.GetWindowTextW(hwnd, buf, length + 1)
    return buf.value


def rect_for(hwnd: int) -> tuple[int, int, int, int]:
    rect = wintypes.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(rect))
    return rect.left, rect.top, rect.right, rect.bottom


def wait_for_window(pid: int, title_contains: str | None = None, timeout: float = 10) -> int:
    deadline = time.time() + timeout
    last: list[int] = []
    while time.time() < deadline:
        hwnds = enum_windows_for_pid(pid)
        last = hwnds
        for hwnd in hwnds:
            title = get_window_text(hwnd)
            if title_contains is None or title_contains in title:
                return hwnd
        time.sleep(0.2)
    raise RuntimeError(f"Window not found. pid={pid} last={[(h, get_window_text(h), rect_for(h)) for h in last]}")


def activate(hwnd: int) -> None:
    user32.ShowWindow(hwnd, SW_RESTORE)
    user32.SetForegroundWindow(hwnd)
    time.sleep(0.5)


def move_window(hwnd: int, x: int, y: int, w: int, h: int) -> None:
    user32.MoveWindow(hwnd, x, y, w, h, True)
    time.sleep(0.5)


def click(x: int, y: int) -> None:
    user32.SetCursorPos(x, y)
    time.sleep(0.1)
    user32.mouse_event(0x0002, 0, 0, 0, 0)
    time.sleep(0.05)
    user32.mouse_event(0x0004, 0, 0, 0, 0)
    time.sleep(0.4)


def right_click(x: int, y: int) -> None:
    user32.SetCursorPos(x, y)
    time.sleep(0.1)
    user32.mouse_event(0x0008, 0, 0, 0, 0)
    time.sleep(0.05)
    user32.mouse_event(0x0010, 0, 0, 0, 0)
    time.sleep(0.4)


def drag(x1: int, y1: int, x2: int, y2: int) -> None:
    user32.SetCursorPos(x1, y1)
    time.sleep(0.1)
    user32.mouse_event(0x0002, 0, 0, 0, 0)
    steps = 24
    for i in range(steps + 1):
        x = int(x1 + (x2 - x1) * i / steps)
        y = int(y1 + (y2 - y1) * i / steps)
        user32.SetCursorPos(x, y)
        time.sleep(0.015)
    user32.mouse_event(0x0004, 0, 0, 0, 0)
    time.sleep(0.8)


def send_key(vk: int) -> None:
    user32.keybd_event(vk, 0, 0, 0)
    time.sleep(0.05)
    user32.keybd_event(vk, 0, 0x0002, 0)
    time.sleep(0.3)


def send_combo(*vks: int) -> None:
    for vk in vks:
        user32.keybd_event(vk, 0, 0, 0)
        time.sleep(0.04)
    for vk in reversed(vks):
        user32.keybd_event(vk, 0, 0x0002, 0)
        time.sleep(0.04)
    time.sleep(0.6)


def find_largest_foreign_window(pid: int, exclude: set[int]) -> int | None:
    candidates: list[tuple[int, int]] = []
    for hwnd in enum_windows_for_pid(pid):
        if hwnd in exclude:
            continue
        left, top, right, bottom = rect_for(hwnd)
        w = right - left
        h = bottom - top
        if left > -2000 and top > -2000 and w > 120 and h > 100:
            candidates.append((w * h, hwnd))
    if not candidates:
        return None
    candidates.sort()
    return candidates[-1][1]


def capture_bbox(path: Path, bbox: tuple[int, int, int, int]) -> bool:
    if bbox[2] <= bbox[0] or bbox[3] <= bbox[1]:
        return False
    img = ImageGrab.grab(bbox=bbox)
    if img.size[0] <= 0 or img.size[1] <= 0:
        return False
    img.save(path)
    return True


def capture_window(path: Path, hwnd: int) -> bool:
    activate(hwnd)
    left, top, right, bottom = rect_for(hwnd)
    return capture_bbox(path, (left, top, right, bottom))


def main() -> None:
    if not EXE.exists():
        raise FileNotFoundError(EXE)
    create_sample_image()

    proc = subprocess.Popen([str(EXE), str(SAMPLE)])
    try:
        main_hwnd = wait_for_window(proc.pid, timeout=12)
        move_window(main_hwnd, 80, 80, 1180, 760)
        capture_window(OUT / "01_主界面.png", main_hwnd)

        left, top, right, bottom = rect_for(main_hwnd)
        width = right - left
        height = bottom - top

        activate(main_hwnd)
        send_key(0x7A)  # F11
        time.sleep(0.8)
        capture_window(OUT / "02_全屏浏览界面.png", main_hwnd)
        send_key(0x7A)
        time.sleep(0.8)
        move_window(main_hwnd, 80, 80, 1180, 760)
        left, top, right, bottom = rect_for(main_hwnd)
        width = right - left
        height = bottom - top

        activate(main_hwnd)
        right_click(left + width // 2, top + height // 2)
        capture_bbox(OUT / "03_右键功能菜单.png", (left, top, right, bottom))
        send_key(0x1B)
        time.sleep(0.4)

        # Settings button is the last toolbar button on the top-right.
        try:
            click(right - 30, top + 52)
            settings_hwnd = wait_for_window(proc.pid, title_contains="设置", timeout=3)
            capture_window(OUT / "04_设置窗口.png", settings_hwnd)
            s_left, s_top, s_right, s_bottom = rect_for(settings_hwnd)
            click(s_right - 55, s_bottom - 35)
            time.sleep(0.5)
        except Exception:
            activate(main_hwnd)

        # Resize dialog via image context menu. Coordinates are bounded to the app window.
        activate(main_hwnd)
        right_click(left + width // 2, top + height // 2)
        # Context menu item order includes Resize after Save As.
        click(left + width // 2 + 55, top + height // 2 + 88)
        time.sleep(0.8)
        hwnds = enum_windows_for_pid(proc.pid)
        resize_candidates = [h for h in hwnds if "调整" in get_window_text(h) or "Resize" in get_window_text(h)]
        if resize_candidates:
            capture_window(OUT / "05_尺寸调整窗口.png", resize_candidates[0])
            send_key(0x1B)
            time.sleep(0.4)

        # Pin image window via context menu. Open the menu high enough that the Pin item is not clipped.
        activate(main_hwnd)
        menu_x = left + min(width - 260, max(280, width // 2))
        menu_y = top + 120
        right_click(menu_x, menu_y)
        # Menu order: previous, next, separator, fit, actual, rotate left, rotate right,
        # separator, save, save as, resize, pin image. WPF menu item height is about 32 DIP.
        click(menu_x + 92, menu_y + 320)
        time.sleep(0.8)
        pin_hwnd = find_largest_foreign_window(proc.pid, {main_hwnd})
        if pin_hwnd:
            try:
                capture_window(OUT / "06_贴图参考窗口.png", pin_hwnd)
                p_left, p_top, p_right, p_bottom = rect_for(pin_hwnd)
                right_click(p_left + 80, p_top + 80)
                time.sleep(0.4)
                capture_bbox(
                    OUT / "06_贴图参考窗口_含菜单.png",
                    (
                        max(0, p_left - 12),
                        max(0, p_top - 12),
                        min(p_right + 330, max(p_right, p_left + 640)),
                        min(p_bottom + 430, max(p_bottom, p_top + 560)),
                    ),
                )
                send_key(0x1B)
                time.sleep(0.2)
                activate(pin_hwnd)
                send_key(0x1B)
                time.sleep(0.5)
            except Exception:
                pass

        # Screenshot annotation overlay: use the configured hotkey first; fall back to the context-menu item.
        activate(main_hwnd)
        click(left + min(width - 80, 420), top + min(height - 80, 260))
        send_combo(0x11, 0x10, 0x43)  # Ctrl + Shift + C
        time.sleep(1.2)
        overlay_hwnd = find_largest_foreign_window(proc.pid, {main_hwnd})
        if not overlay_hwnd:
            activate(main_hwnd)
            menu_x = left + min(width - 260, max(280, width // 2))
            menu_y = top + 120
            right_click(menu_x, menu_y)
            click(menu_x + 92, menu_y + 352)
            time.sleep(1.2)
            overlay_hwnd = find_largest_foreign_window(proc.pid, {main_hwnd})
        if overlay_hwnd:
            o_left, o_top, o_right, o_bottom = rect_for(overlay_hwnd)
        else:
            o_left, o_top, o_right, o_bottom = left, top, right, bottom
        drag(o_left + 260, o_top + 170, o_left + 830, o_top + 555)
        time.sleep(0.8)
        capture_bbox(OUT / "07_截图标注界面.png", (o_left, o_top, o_right, o_bottom))
        send_key(0x1B)

    finally:
        try:
            proc.terminate()
            proc.wait(timeout=3)
        except Exception:
            try:
                proc.kill()
            except Exception:
                pass

    print(OUT)
    for path in sorted(OUT.glob("*.png")):
        print(path)


if __name__ == "__main__":
    main()

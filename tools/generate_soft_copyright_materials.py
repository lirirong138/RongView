from __future__ import annotations

import os
import re
import shutil
from datetime import date
from pathlib import Path

from docx import Document
from docx.enum.section import WD_ORIENT
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK, WD_LINE_SPACING
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Inches, Pt, RGBColor


ROOT = Path(__file__).resolve().parents[1]
TEMPLATE_ROOT = Path(r"E:\Codex\China-software-copyright")
OUT = ROOT / "软著"

SOFTWARE_FULL_NAME = "荣学长看图软件"
SOFTWARE_SHORT_NAME = "RongView"
VERSION = "V1.0"
LANGUAGE = "C#"
RUNNING_ENV = "Windows 10/11；.NET Framework 4.x WPF 运行环境"
DEV_ENV = "Windows；C#；.NET Framework 4.x；WPF；PowerShell 构建脚本"
TODAY = date.today().isoformat()

APPLICANT_TYPE = "自然人"
APPLICANT_NAME = "李日荣"
APPLICANT_ID_TYPE = "居民身份证"
APPLICANT_ID_NUMBER = "450821198810041716"
APPLICANT_ADDRESS = "广西平南县武林镇新联村新竹屯21号"
APPLICANT_NATIONALITY = "中国"
APPLICANT_PHONE = "13720057211"
APPLICANT_EMAIL = "317919656@qq.com"
APPLICANT_POSTCODE = "537308"
COMPLETION_DATE = "2026年7月17日"
PUBLICATION_STATUS = "未发表"
PUBLICATION_DATE = "未发表"
PUBLICATION_PLACE = "未发表"
DEVELOPMENT_MODE = "独立开发"


def set_run_font(run, name="微软雅黑", size=11, bold=None, color=None):
    run.font.name = name
    run._element.rPr.rFonts.set(qn("w:eastAsia"), name)
    run._element.rPr.rFonts.set(qn("w:ascii"), name)
    run._element.rPr.rFonts.set(qn("w:hAnsi"), name)
    run.font.size = Pt(size)
    if bold is not None:
        run.bold = bold
    if color:
        run.font.color.rgb = RGBColor.from_string(color)


def set_paragraph_format(paragraph, before=0, after=4, line=1.15):
    fmt = paragraph.paragraph_format
    fmt.space_before = Pt(before)
    fmt.space_after = Pt(after)
    fmt.line_spacing = line


def set_cell_text(cell, text, bold=False):
    cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
    p = cell.paragraphs[0]
    p.alignment = WD_ALIGN_PARAGRAPH.LEFT
    p.text = ""
    run = p.add_run(text)
    set_run_font(run, size=10.5, bold=bold)


def add_page_field(paragraph):
    fld_begin = OxmlElement("w:fldChar")
    fld_begin.set(qn("w:fldCharType"), "begin")
    instr = OxmlElement("w:instrText")
    instr.set(qn("xml:space"), "preserve")
    instr.text = "PAGE"
    fld_sep = OxmlElement("w:fldChar")
    fld_sep.set(qn("w:fldCharType"), "separate")
    text = OxmlElement("w:t")
    text.text = "1"
    fld_end = OxmlElement("w:fldChar")
    fld_end.set(qn("w:fldCharType"), "end")
    for element in (fld_begin, instr, fld_sep, text, fld_end):
        paragraph._p.append(element)


def configure_page(doc, code=False):
    section = doc.sections[0]
    section.page_width = Cm(21)
    section.page_height = Cm(29.7)
    section.orientation = WD_ORIENT.PORTRAIT
    if code:
        section.top_margin = Cm(1.35)
        section.bottom_margin = Cm(1.2)
        section.left_margin = Cm(1.35)
        section.right_margin = Cm(1.35)
        section.header_distance = Cm(0.55)
        section.footer_distance = Cm(0.45)
    else:
        section.top_margin = Cm(2.2)
        section.bottom_margin = Cm(2.0)
        section.left_margin = Cm(2.2)
        section.right_margin = Cm(2.0)
        section.header_distance = Cm(1.0)
        section.footer_distance = Cm(0.9)


def add_running_header(doc, title):
    header = doc.sections[0].header
    p = header.paragraphs[0]
    p.text = ""
    p.paragraph_format.tab_stops.add_tab_stop(Inches(6.2), WD_ALIGN_PARAGRAPH.RIGHT)
    left = p.add_run(f"{title} {VERSION}")
    set_run_font(left, size=9, color="555555")
    p.add_run("\t")
    right = p.add_run("第 ")
    set_run_font(right, size=9, color="555555")
    add_page_field(p)
    end = p.add_run(" 页")
    set_run_font(end, size=9, color="555555")


def add_title(doc, title, subtitle=None):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    set_paragraph_format(p, after=12, line=1.15)
    run = p.add_run(title)
    set_run_font(run, size=22, bold=True, color="000000")
    if subtitle:
        p2 = doc.add_paragraph()
        p2.alignment = WD_ALIGN_PARAGRAPH.CENTER
        set_paragraph_format(p2, after=18, line=1.15)
        run2 = p2.add_run(subtitle)
        set_run_font(run2, size=12, color="555555")


def add_h1(doc, text):
    p = doc.add_paragraph()
    set_paragraph_format(p, before=12, after=6, line=1.15)
    r = p.add_run(text)
    set_run_font(r, size=15, bold=True, color="1F4D78")
    return p


def add_h2(doc, text):
    p = doc.add_paragraph()
    set_paragraph_format(p, before=8, after=4, line=1.15)
    r = p.add_run(text)
    set_run_font(r, size=12, bold=True, color="2E74B5")
    return p


def add_body(doc, text):
    p = doc.add_paragraph()
    set_paragraph_format(p, after=5, line=1.25)
    r = p.add_run(text)
    set_run_font(r, size=10.5)
    return p


def add_bullet(doc, text):
    p = doc.add_paragraph(style=None)
    p.paragraph_format.left_indent = Cm(0.7)
    p.paragraph_format.first_line_indent = Cm(-0.35)
    set_paragraph_format(p, after=3, line=1.2)
    r = p.add_run("• " + text)
    set_run_font(r, size=10.5)
    return p


def add_kv_table(doc, rows):
    table = doc.add_table(rows=len(rows), cols=2)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    for row in table.rows:
        row.cells[0].width = Cm(4)
        row.cells[1].width = Cm(12.2)
    for i, (k, v) in enumerate(rows):
        set_cell_text(table.cell(i, 0), k, bold=True)
        set_cell_text(table.cell(i, 1), v)
    doc.add_paragraph()
    return table


def build_user_manual():
    doc = Document()
    configure_page(doc)
    add_running_header(doc, SOFTWARE_FULL_NAME)
    add_title(doc, f"{SOFTWARE_FULL_NAME} {VERSION}", "用户使用说明书")

    add_h1(doc, "一、软件概述")
    add_body(doc, "荣学长看图软件是一款运行于 Windows 桌面环境的本地图片查看与辅助处理工具，面向日常图片浏览、截图标注、贴图参考和轻量编辑场景。软件以本地文件为主要处理对象，不依赖云端服务，能够打开单张图片或图片文件夹，并提供缩放、平移、旋转、保存、另存为、复制、删除撤销、幻灯片播放、窗口置顶、全屏浏览等常用功能。")
    add_body(doc, "软件同时提供截图和标注能力，可在屏幕上选择区域，使用矩形、椭圆、画笔、箭头、马赛克、文字和橡皮擦等工具进行标注，再复制、保存或贴到屏幕。贴图窗口可独立置顶显示，并支持缩放、透明度、阴影、锁定、复制、替换、保存和批量管理，适合设计参考、资料对照、临时取色和多窗口工作流。")

    add_kv_table(doc, [
        ("软件全称", f"{SOFTWARE_FULL_NAME} {VERSION}"),
        ("软件简称", SOFTWARE_SHORT_NAME),
        ("版本号", VERSION),
        ("软件类型", "Windows 桌面图片查看与截图标注工具"),
        ("开发语言", LANGUAGE),
        ("运行环境", RUNNING_ENV),
        ("开发环境", DEV_ENV),
        ("主要用户", "需要在 Windows 本地浏览、管理、截图、标注和参考图片的个人或团队用户"),
    ])

    sections = [
        ("二、安装与启动", [
            "软件构建产物为 RongView.exe，可直接双击启动，也可以通过命令行传入图片文件或图片文件夹路径启动。",
            "首次使用时，用户可从主界面打开图片或文件夹，也可通过文件关联脚本将软件注册为常见图片格式的打开方式。",
            "注册文件关联时需要根据系统提示确认管理员权限；注册完成后，可在 Windows 文件资源管理器中选择使用荣学长看图打开图片。",
            "软件启动后会读取本地设置，包括语言、主题、默认缩放模式、启动置顶、启动显示图片列表、截图快捷键和幻灯片间隔等配置。",
        ]),
        ("三、主界面组成", [
            "主界面由工具栏、图片显示区域、图片列表侧栏和状态栏组成。工具栏提供打开图片、打开文件夹、上一张、下一张、适应窗口、实际大小、保存、另存为、截图、幻灯片、删除、复制路径、语言、纯图片模式、窗口置顶、全屏和设置等入口。",
            "图片显示区域用于展示当前图片，支持鼠标滚轮缩放、拖拽平移、双击或快捷键进入全屏等操作。",
            "图片列表侧栏显示当前文件夹中的可识别图片文件，用户可点击列表项快速切换，也可隐藏侧栏以获得更大的浏览区域。",
            "状态栏展示当前图片序号、缩放比例、图片尺寸、文件大小、保存结果、复制结果和删除撤销提示等运行状态。",
        ]),
        ("四、打开图片与文件夹", [
            "点击“打开图片”或使用 Ctrl+O 可选择单张图片文件。软件会读取该图片所在文件夹，并将同目录下支持的图片加入浏览列表。",
            "点击“打开文件夹”或使用 Ctrl+Shift+O 可选择一个文件夹。软件会扫描文件夹中的支持格式图片，并默认显示第一张或用户指定的图片。",
            "软件支持 jpg、jpeg、png、bmp、gif、tif、tiff、webp、ico、wdp、jxr 以及部分相机 raw 扩展名等常见图片格式。",
            "当文件夹内没有可支持图片时，软件会在界面中给出提示，用户可重新选择其他文件夹或直接打开单张图片。",
        ]),
        ("五、图片浏览与导航", [
            "用户可点击上一张、下一张按钮，也可使用方向键、PageUp、PageDown、Home、End 在图片列表中切换。",
            "切换图片时，软件会异步加载当前图片，并预加载相邻图片，以提升连续浏览体验。",
            "对于较大图片，软件会优先加载适合当前窗口的解码尺寸，并在需要实际大小或保存时加载完整分辨率，兼顾速度和清晰度。",
            "状态栏会显示当前图片在列表中的位置，帮助用户确认浏览进度。",
        ]),
        ("六、缩放、平移与显示模式", [
            "点击“适应窗口”或按 Ctrl+0，可将图片缩放到适合当前窗口的大小。",
            "点击“实际大小”或按 Ctrl+1，可按图片原始像素尺寸显示图片。",
            "鼠标滚轮可放大或缩小图片，拖拽图片显示区域可平移查看细节。",
            "软件提供全屏模式、纯图片模式和窗口置顶模式。纯图片模式会减少界面元素，仅保留图片本身，适合临时参考或沉浸浏览。",
        ]),
        ("七、旋转、保存与另存为", [
            "用户可通过快捷键 [ 和 ] 或右键菜单对图片进行左旋和右旋预览。",
            "点击保存或按 Ctrl+S，可将当前显示状态保存到原文件；对于不适合直接覆盖保存的格式，软件会提示使用另存为。",
            "点击另存为或按 Ctrl+Shift+S，可选择 PNG、JPEG、BMP、GIF、TIFF、WDP 等输出格式，并保存到指定位置。",
            "保存过程采用临时文件写入后替换的方式，降低直接覆盖失败造成文件损坏的风险。",
        ]),
        ("八、调整图片大小", [
            "用户可在右键菜单中选择“调整图像大小”，打开尺寸调整窗口。",
            "尺寸可按像素或百分比输入，并可选择锁定宽高比。输入宽度或高度后，软件会根据原始比例自动计算另一边尺寸。",
            "输出格式可选择 PNG、JPEG、BMP、GIF 或 TIFF；当选择 JPEG 时，可设置质量参数。",
            "点击保存后，软件根据设定尺寸生成新的图片文件，不会直接修改原图，便于用户保留原始素材。",
        ]),
        ("九、截图与标注", [
            "点击截图按钮或使用配置的截图快捷键，可进入全屏截图选择模式。",
            "拖拽鼠标选择截图区域后，用户可移动或调整选区，并使用矩形、椭圆、画笔、箭头、马赛克、文字、橡皮擦等工具进行标注。",
            "标注支持撤销和重做，文字标注支持字号调整，选中标注对象后可移动、缩放或删除。",
            "截图界面会显示鼠标位置颜色信息和放大预览，便于用户读取屏幕像素颜色。",
            "完成后可将截图复制到剪贴板、保存为 PNG 文件，或直接将截图贴到屏幕作为参考图。",
        ]),
        ("十、贴图参考窗口", [
            "在主界面可将当前图片贴到屏幕，在截图界面也可将选区贴到屏幕。",
            "贴图窗口独立于主窗口显示，支持置顶、缩放、透明度调节、阴影开关、锁定移动、复制图片、替换图片和保存为 PNG。",
            "用户可同时打开多个贴图窗口，并通过贴图管理菜单显示或隐藏全部工具栏、统一设置透明度、关闭其他贴图或关闭全部贴图。",
            "该功能适用于绘图参考、设计对照、代码或文档编写时临时固定图片资料等场景。",
        ]),
        ("十一、删除与撤销", [
            "用户可按 Delete 或通过右键菜单删除当前图片。删除前软件会弹出确认提示。",
            "删除操作会先将文件移动到临时待删除位置，并在状态栏提示可按 Ctrl+Z 撤销。",
            "如果用户继续删除其他图片或退出流程，待删除文件会进入系统回收站；如果按 Ctrl+Z，软件会将图片恢复到原路径。",
            "该机制可降低误删风险，适合在整理图片文件夹时使用。",
        ]),
        ("十二、设置、语言和主题", [
            "设置窗口可调整界面主题、默认缩放模式、幻灯片间隔、启动时是否显示图片列表、启动时是否窗口置顶、打开图片后是否进入纯图片模式，以及截图快捷键。",
            "软件支持简体中文、繁体中文和英文界面，可在语言菜单中即时切换。",
            "深色主题适合低亮度环境，浅色主题适合办公和文档场景。",
            "截图快捷键可录制组合键；如果快捷键被其他程序占用，软件会提示冲突，用户可重新设置。",
        ]),
        ("十三、异常提示与处理", [
            "如果图片无法打开，用户应确认文件未损坏、路径可访问且格式受支持。",
            "如果保存失败，用户应检查目标文件是否被其他程序占用、目录是否有写入权限、磁盘空间是否充足。",
            "如果注册文件关联失败，用户应以管理员身份运行注册脚本或检查系统安全软件拦截情况。",
            "如果截图快捷键无效，用户应检查快捷键是否被其他应用占用，并在设置中重新录制。",
        ]),
        ("十四、数据与安全说明", [
            "软件主要处理本地图片文件和本地用户设置，不需要上传图片到服务器。",
            "截图、贴图、复制和保存功能均在本机完成；用户应自行确认处理内容是否包含隐私或敏感信息。",
            "删除撤销功能会使用本地临时目录保存待恢复文件，用户退出或继续删除后，文件将按系统回收站机制处理。",
            "注册文件关联会写入当前用户注册表项，用于让 Windows 识别 RongView 的图片打开能力。",
        ]),
        ("十五、快捷键汇总", [
            "Ctrl+O：打开图片；Ctrl+Shift+O：打开文件夹；Left/Right 或 Up/Down：上一张/下一张。",
            "PageUp/PageDown：上一张/下一张；Home/End：第一张/最后一张；+/-：放大/缩小。",
            "Ctrl+0：适应窗口；Ctrl+1：实际大小；[/]：左旋/右旋；Ctrl+S：保存；Ctrl+Shift+S：另存为。",
            "Ctrl+C：复制图片路径；Ctrl+Z：撤销删除；F11 或 Enter：全屏；Space：播放或停止幻灯片；Delete：删除当前图片；Esc：退出全屏或关闭。",
        ]),
    ]
    for heading, items in sections:
        add_h1(doc, heading)
        for item in items:
            add_bullet(doc, item)

    add_h1(doc, "十六、版本说明")
    add_body(doc, f"本说明书对应 {SOFTWARE_FULL_NAME} {VERSION}。如申请表中软件名称、简称或版本号发生调整，应同步修改本说明书页眉、标题、申请表填报信息和源程序鉴别材料页眉，确保所有材料保持一致。")

    path = OUT / f"02_{SOFTWARE_FULL_NAME}{VERSION}_用户使用说明书.docx"
    doc.save(path)
    return path


def collect_source_lines():
    priority = ["RongView.cs", "ClipboardHelper.cs", "NativeMethods.cs", "PinnedImageWindow.cs", "ScreenCaptureHelper.cs", "SnipOverlayWindow.cs"]
    files = []
    for name in priority:
        p = ROOT / name
        if p.exists():
            files.append(p)
    for p in sorted(ROOT.glob("*.cs")):
        if p not in files:
            files.append(p)

    all_lines = []
    counts = {}
    for p in files:
        raw = p.read_text(encoding="utf-8-sig", errors="replace").splitlines()
        cleaned = [line.rstrip() for line in raw if line.strip()]
        counts[p.name] = len(cleaned)
        all_lines.append(f"// ===== 文件：{p.name} =====")
        all_lines.extend(cleaned)
    return all_lines, counts


def build_source_doc():
    all_lines, counts = collect_source_lines()
    per_page = 50
    needed = 30 * per_page
    if len(all_lines) <= needed * 2:
        selected = all_lines
    else:
        selected = all_lines[:needed] + all_lines[-needed:]

    doc = Document()
    configure_page(doc, code=True)
    add_running_header(doc, SOFTWARE_FULL_NAME)

    normal = doc.styles["Normal"]
    normal.font.name = "Consolas"
    normal._element.rPr.rFonts.set(qn("w:eastAsia"), "SimSun")
    normal.font.size = Pt(7.5)

    page_line_count = 0
    for idx, line in enumerate(selected):
        p = doc.add_paragraph()
        p.paragraph_format.space_before = Pt(0)
        p.paragraph_format.space_after = Pt(0)
        p.paragraph_format.line_spacing_rule = WD_LINE_SPACING.EXACTLY
        p.paragraph_format.line_spacing = Pt(9.6)
        run = p.add_run(line[:180])
        set_run_font(run, name="Consolas", size=7.5)
        run._element.rPr.rFonts.set(qn("w:eastAsia"), "SimSun")
        page_line_count += 1
        if page_line_count == per_page and idx != len(selected) - 1:
            run.add_break(WD_BREAK.PAGE)
            page_line_count = 0

    path = OUT / f"03_{SOFTWARE_FULL_NAME}{VERSION}_源程序鉴别材料.docx"
    doc.save(path)

    report = OUT / "06_源程序行数统计.txt"
    total = sum(counts.values())
    report.write_text(
        "源程序行数统计\n"
        f"生成日期：{TODAY}\n"
        f"统计口径：当前目录下 C# 源文件，排除空行。\n"
        f"源程序总量：{total} 行\n"
        f"鉴别材料口径：按前30页、后30页生成；每页按50行排版。\n\n"
        + "\n".join(f"{name}：{count} 行" for name, count in counts.items())
        + "\n",
        encoding="utf-8-sig",
    )
    return path


def write_text_files():
    form = f"""计算机软件著作权登记申请表填报草稿
生成日期：{TODAY}

一、软件基本信息
软件全称：{SOFTWARE_FULL_NAME}
版本号：{VERSION}
软件简称：{SOFTWARE_SHORT_NAME}
分类号：建议按系统在线分类选择“应用软件 / 图形图像处理或图片查看工具”相近类别
软件作品说明：原创
开发方式：{DEVELOPMENT_MODE}
权利取得方式：原始取得
权利范围：全部权利
软件用途和技术特点：
{SOFTWARE_FULL_NAME}是一款 Windows 本地图片查看、截图标注和贴图参考软件。软件基于 C#、.NET Framework 4.x 和 WPF 技术实现，支持图片文件及文件夹打开、图片列表浏览、缩放平移、旋转、保存和另存为、截图区域选择、矩形/椭圆/画笔/箭头/马赛克/文字标注、截图复制与保存、图片贴屏参考、贴图透明度和批量管理、深浅色主题、多语言界面、文件关联和删除撤销等功能。软件主要在本机运行并处理本地图片文件，适用于图片浏览、素材整理、截图说明、视觉参考和日常办公辅助场景。

二、开发信息
开发完成日期：{COMPLETION_DATE}
首次发表状态：{PUBLICATION_STATUS}
首次发表日期：{PUBLICATION_DATE}
首次发表地点：{PUBLICATION_PLACE}
源程序量：7187行（按当前 C# 源文件排除空行统计；如后续代码改动，请重新统计）
开发语言：C#
运行环境：{RUNNING_ENV}
开发环境：{DEV_ENV}

三、著作权人信息
著作权人类型：{APPLICANT_TYPE}
姓名或单位名称：{APPLICANT_NAME}
证件类型：{APPLICANT_ID_TYPE}
证件号码：{APPLICANT_ID_NUMBER}
国籍或地区：{APPLICANT_NATIONALITY}
地址：{APPLICANT_ADDRESS}
邮编：{APPLICANT_POSTCODE}
联系人：{APPLICANT_NAME}
手机号：{APPLICANT_PHONE}
电子邮箱：{APPLICANT_EMAIL}

四、代理/经办信息
是否代理申请：否（本人办理）
经办人姓名：{APPLICANT_NAME}
经办人身份证号：{APPLICANT_ID_NUMBER}
经办人手机号：{APPLICANT_PHONE}
邮寄地址：{APPLICANT_ADDRESS}

五、材料一致性提醒
1. 申请表中的软件全称、简称、版本号必须与用户使用说明书、源程序鉴别材料页眉完全一致。
2. 源程序量建议填写“7187行”，不要只写数字。
3. 如果软件名称你想改成“RongView图片查看软件”等，请同步替换所有材料中的软件全称。
4. 如果不是独立开发，请不要选独立开发，应补充合作开发协议或委托开发协议。
"""

    process = """软著提交说明流程
更新日期：2026-07-17

一、先准备本目录材料
1. 核对《01_材料清单与待补充信息.txt》，把著作权人、开发完成日期、发表状态、联系人、证件/营业执照等信息补齐。
2. 打开《02_荣学长看图软件V1.0_用户使用说明书.docx》，检查软件名称、版本号、页眉是否与申请表一致。
3. 打开《03_荣学长看图软件V1.0_源程序鉴别材料.docx》，检查页眉、页码、代码内容是否正常。
4. 如软件名称或版本号要改，先告诉我，我可以统一替换并重新生成材料。

二、在线填报
1. 登录中国版权保护中心或当地版权登记服务入口，注册并完成实名认证。
2. 进入“计算机软件著作权登记”业务，按《04_申请表填报信息草稿.txt》填写软件基本信息、开发信息、权利信息和著作权人信息。
3. 在线提交后下载/打印系统生成的《计算机软件著作权登记申请表》。申请表必须使用系统生成版本，不能用本地草稿替代。

三、上传或打印材料
1. 申请表：按系统要求签名或盖章。
2. 身份证明：自然人提供身份证正反面；企业提供营业执照副本复印件并加盖公章；事业单位按要求提供法人证书等。
3. 源程序鉴别材料：使用本目录第03项，A4、纵向、黑白、单面；一般为前后各连续30页，不足60页全部提交。
4. 文档鉴别材料：使用本目录第02项用户使用说明书，A4、纵向、黑白、单面。
5. 权属证明：合作开发、委托开发、受让、继承、基于原软件修改等情形，应按实际补充协议、合同或许可证明。

四、提交后处理
1. 提交后等待受理和审查；如收到补正通知，按通知逐项修改。
2. 补正时，哪个材料错误就补哪个材料；但申请表字段错误时，建议重新生成并完整打印申请表。
3. 登记完成后，按系统提示下载电子证书或等待纸质证书邮寄。

五、官方口径摘录来源
1. 国家版权局《计算机软件著作权登记办法》：申请材料包括申请表、软件鉴别材料、相关证明文件；程序和文档鉴别材料通常由前后各连续30页组成，不足60页提交全部。
2. 北京市政务服务“计算机软件著作权登记初审”办事指南：源程序和文档页眉标注软件名称和版本号，右上角标注页码，源程序每页不少于50行，文档每页不少于30行，A4纵向单面黑白打印。
3. 中国版权保护中心为软件登记机构，实际在线填报入口、实名认证和提交要求以登记系统当前提示为准。
"""

    checklist = f"""材料清单与待补充信息
生成日期：{TODAY}

一、已为你准备在本目录中的材料
【已生成】02_{SOFTWARE_FULL_NAME}{VERSION}_用户使用说明书.docx
【已生成】03_{SOFTWARE_FULL_NAME}{VERSION}_源程序鉴别材料.docx
【已生成】04_申请表填报信息草稿.txt
【已生成】05_提交说明流程.txt
【已生成】06_源程序行数统计.txt
【已复制】原始模板参考（来自 E:/Codex/China-software-copyright 的开源模板，仅作参考）

二、你需要补充给我的信息
1. 当前申请表草稿中的个人信息、邮箱、邮编均已补齐。
2. 如邮寄地址、经办人或联系方式要使用其他信息，请告诉我再统一替换。
3. 如果后续软件名称或版本号要改，需要统一改所有材料。

三、仍需你线下或线上准备的材料
1. 系统在线生成的《计算机软件著作权登记申请表》：登录登记系统填写后生成，签名或盖章。
2. 身份证明：个人身份证正反面；企业营业执照副本复印件加盖公章；事业单位法人证书等。
3. 合作/委托/权利转让/许可证明：仅在相应情形下需要。
4. 签字盖章页：按登记系统或地方窗口要求处理。

四、当前默认假设
软件全称：{SOFTWARE_FULL_NAME}
软件简称：{SOFTWARE_SHORT_NAME}
版本号：{VERSION}
著作权人类型：{APPLICANT_TYPE}
著作权人姓名：{APPLICANT_NAME}
开发完成日期：{COMPLETION_DATE}
首次发表状态：{PUBLICATION_STATUS}
开发方式：{DEVELOPMENT_MODE}
权利取得方式：原始取得
权利范围：全部权利
源程序量：7187行
"""

    readme = f"""软著材料包说明

本目录是为“{SOFTWARE_FULL_NAME} {VERSION}”准备的软件著作权登记材料草稿。

推荐阅读顺序：
1. 01_材料清单与待补充信息.txt
2. 04_申请表填报信息草稿.txt
3. 05_提交说明流程.txt
4. 02_{SOFTWARE_FULL_NAME}{VERSION}_用户使用说明书.docx
5. 03_{SOFTWARE_FULL_NAME}{VERSION}_源程序鉴别材料.docx

注意：真正的申请表必须登录登记系统在线填写后生成。本目录中的申请表草稿只用于辅助填报。
"""

    (OUT / "01_材料清单与待补充信息.txt").write_text(checklist, encoding="utf-8-sig")
    (OUT / "04_申请表填报信息草稿.txt").write_text(form, encoding="utf-8-sig")
    (OUT / "05_提交说明流程.txt").write_text(process, encoding="utf-8-sig")
    (OUT / "README_先读我.txt").write_text(readme, encoding="utf-8-sig")


def copy_reference_templates():
    ref = OUT / "原始模板参考"
    ref.mkdir(exist_ok=True)
    names = [
        "材料清单列表.txt",
        "xxxxxx系统-使用说明.docx",
        "xxxxxx系统-设计说明.docx",
        "xxxxxx系统-代码.docx",
        "合作开发协议（个人版）.doc",
        "合作开发协议（企业版）.doc",
        "软件著作权登记授权委托书.png",
    ]
    for name in names:
        src = TEMPLATE_ROOT / name
        if src.exists():
            shutil.copy2(src, ref / name)


def main():
    OUT.mkdir(exist_ok=True)
    write_text_files()
    manual = build_user_manual()
    source = build_source_doc()
    copy_reference_templates()
    print(f"生成完成：{OUT}")
    print(manual)
    print(source)


if __name__ == "__main__":
    main()

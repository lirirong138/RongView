from pathlib import Path
import zipfile

from docx import Document


BASE = Path(r"E:\Codex\RongView\软著")
FILES = [
    "02_荣学长看图软件V1.0_用户使用说明书.docx",
    "03_荣学长看图软件V1.0_源程序鉴别材料.docx",
]


def main():
    for name in FILES:
        path = BASE / name
        doc = Document(str(path))
        text = "\n".join(p.text for p in doc.paragraphs)
        with zipfile.ZipFile(path) as zf:
            xml = zf.read("word/document.xml").decode("utf-8")
            header_names = [n for n in zf.namelist() if n.startswith("word/header")]
            header_text = ""
            for header_name in header_names:
                header_text += zf.read(header_name).decode("utf-8", errors="ignore")
        print(name)
        print(f"  paragraphs: {len(doc.paragraphs)}")
        print(f"  tables: {len(doc.tables)}")
        print(f"  page_breaks: {xml.count('w:type=\"page\"')}")
        print(f"  has_software_name_in_body: {'荣学长看图软件' in text}")
        print(f"  has_software_name_in_header: {'荣学长看图软件' in header_text}")
        print(f"  placeholders_in_body: {text.count('【待补充】')}")


if __name__ == "__main__":
    main()

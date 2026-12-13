"""Dump every HTML table in a file as pipe-separated rows (cell text only)."""
import html
import re
import sys


def cells(row):
    out = []
    for m in re.finditer(r"<t[hd][^>]*>(.*?)</t[hd]>", row, re.S | re.I):
        text = re.sub(r"<[^>]+>", " ", m.group(1))
        out.append(re.sub(r"\s+", " ", html.unescape(text)).strip())
    return out


def tables(page):
    for t in re.finditer(r"<table.*?</table>", page, re.S | re.I):
        rows = [cells(r) for r in re.findall(r"<tr.*?</tr>", t.group(0), re.S | re.I)]
        yield [r for r in rows if r]


if __name__ == "__main__":
    import gzip
    sys.stdout.reconfigure(encoding="utf-8")
    raw = open(sys.argv[1], "rb").read()
    if raw[:2] == b"\x1f\x8b":
        raw = gzip.decompress(raw)
    try:
        page = raw.decode("utf-8")
    except UnicodeDecodeError:
        page = raw.decode("cp1252")
    for i, rows in enumerate(tables(page)):
        print(f"### table {i} ({len(rows)} rows)")
        for r in rows:
            print(" | ".join(r))

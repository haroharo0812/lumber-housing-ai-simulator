r"""公開ページに一節 (anchor) がそのまま載っているかを確かめる。

アプリ (C#) の OfficialText と同じ正規化で比べる:
  - HTML は script/style/head/noscript/svg を捨て、ブロック要素で改行、タグを外して実体参照を戻す
  - PDF は PyMuPDF (fitz) があれば本文を取り出す (アプリは PDF をハッシュ比較だけにするので、PDF 出典は "kind": "pdf" を付ける)
  - 比較は * ` \ と空白 (全角空白を含む) を取り除いた形どうしで部分一致 (大文字小文字は区別する)
    → 日本語の一節は空白の有無に左右されない。英語の一節は単語の区切りの空白が 1 つに詰まる

使い方:
  python -I verify_anchor.py URL "anchor 1" "anchor 2" ...
  python -I verify_anchor.py --json out/xxx.json      (JSON 内の url+anchor を持つ全オブジェクトを検査。anchor が空なら数えない)
  python -I verify_anchor.py --dump URL               (正規化後の本文を表示。anchor 探しに使う)
  python -I verify_anchor.py --dump URL --grep 語     (本文のうち語を含む行だけ表示)
"""
import html
import json
import re
import sys
import urllib.request

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36 LumberAiSim/1.0"
_cache = {}


def fetch(url: str) -> tuple[bytes, str]:
    if url in _cache:
        return _cache[url]
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Accept-Language": "ja,en-US;q=0.8,en;q=0.5", "Accept": "*/*"})
    with urllib.request.urlopen(req, timeout=60) as r:
        raw = r.read()
        ctype = r.headers.get("Content-Type", "")
    _cache[url] = (raw, ctype)
    return raw, ctype


DROP = re.compile(r"<(script|style|head|noscript|svg)\b.*?</\1\s*>", re.I | re.S)
BLOCK = re.compile(r"<\s*/?\s*(p|div|br|li|tr|h[1-6]|section|article|table|ul|ol|dt|dd|td|th)\b[^>]*>", re.I)
TAG = re.compile(r"<[^>]+>")
SP = re.compile(r"[ \t　]+")


def looks_like_html(raw: str) -> bool:
    head = raw[:600].lower()
    return "<!doctype html" in head or "<html" in head or "<head" in head


def html_to_text(s: str) -> str:
    s = DROP.sub(" ", s)
    s = BLOCK.sub("\n", s)
    s = TAG.sub(" ", s)
    s = html.unescape(s)
    out = []
    for line in s.split("\n"):
        t = SP.sub(" ", line).strip()
        if t:
            out.append(t)
    return "\n".join(out) + "\n"


def decode(raw: bytes, ctype: str) -> str:
    m = re.search(r"charset=([\w\-]+)", ctype or "", re.I)
    encs = [m.group(1)] if m else []
    head = raw[:2000].decode("ascii", errors="ignore")
    m2 = re.search(r"charset=[\"']?([\w\-]+)", head, re.I)
    if m2:
        encs.append(m2.group(1))
    encs += ["utf-8", "cp932", "euc_jp"]
    for e in encs:
        try:
            return raw.decode(e)
        except (UnicodeDecodeError, LookupError):
            continue
    return raw.decode("utf-8", errors="replace")


def pdf_to_text(raw: bytes) -> str:
    try:
        try:
            import pymupdf as fitz  # PyMuPDF
        except ImportError:
            # python -I はユーザー site-packages を見ないので、そこだけ足して読み直す
            import site
            sys.path.append(site.getusersitepackages())
            import pymupdf as fitz
    except ImportError:
        try:
            from pypdf import PdfReader
            import io
            return "\n".join((p.extract_text() or "") for p in PdfReader(io.BytesIO(raw)).pages)
        except ImportError:
            return ""
    doc = fitz.open(stream=raw, filetype="pdf")
    return "\n".join(page.get_text() for page in doc)


def normalize(url: str) -> str:
    raw, ctype = fetch(url)
    if raw[:5] == b"%PDF-" or "pdf" in (ctype or "").lower():
        return pdf_to_text(raw)
    text = decode(raw, ctype)
    return html_to_text(text) if looks_like_html(text) else text


def squash(s: str) -> str:
    out = []
    for ch in s:
        if ch in "*`\\":
            continue
        if ch.isspace() or ch == "　":
            continue
        out.append(ch)
    return "".join(out)


def check(url: str, anchor: str) -> bool:
    try:
        text = normalize(url)
    except Exception as e:  # noqa: BLE001
        print(f"FETCH-ERROR {url}: {e}")
        return False
    return squash(anchor) in squash(text)


def main(argv):
    sys.stdout.reconfigure(encoding="utf-8")
    if len(argv) >= 2 and argv[0] == "--dump":
        text = normalize(argv[1])
        if len(argv) >= 4 and argv[2] == "--grep":
            for line in text.split("\n"):
                if argv[3] in line:
                    print(line)
        else:
            print(text)
        return 0
    if len(argv) >= 2 and argv[0] == "--json":
        data = json.load(open(argv[1], encoding="utf-8"))
        bad = 0
        total = 0

        def walk(o):
            nonlocal bad, total
            if isinstance(o, dict):
                if o.get("url") and o.get("anchor"):
                    total += 1
                    if not check(o["url"], o["anchor"]):
                        bad += 1
                        print(f"NG  {o.get('id', '')} {o['url']}\n    {o['anchor']}")
                for v in o.values():
                    walk(v)
            elif isinstance(o, list):
                for v in o:
                    walk(v)

        walk(data)
        print(f"checked={total} ng={bad}")
        return 1 if bad else 0
    url, anchors = argv[0], argv[1:]
    rc = 0
    for a in anchors:
        ok = check(url, a)
        print(("OK  " if ok else "NG  ") + a)
        rc |= 0 if ok else 1
    return rc


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

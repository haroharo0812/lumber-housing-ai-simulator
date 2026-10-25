"""システム仕様書 (A4 の PDF) を作る。
    python docs/spec/build_spec.py   → docs/システム仕様書.pdf
表定義・情報源・クラス・テストの一覧はソースと定義ファイルから読み取って作る。
"""
import json
import os
import re
import sys
from collections import Counter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(ROOT, "docs", "manual"))
from build_manual import CSS, E, SYSTEM, print_pdf  # noqa: E402


def page_map(pdf_path, toc):
    """見出しの載っているページ。目次のページ (見出しが 5 つ以上並ぶページ) は飛ばす。"""
    import pypdfium2 as pdfium
    doc = pdfium.PdfDocument(pdf_path)
    texts = [re.sub(r"\s+", "", doc[i].get_textpage().get_text_range()) for i in range(len(doc))]
    doc.close()
    keys = [re.sub(r"\s+", "", t) for _, t in toc]
    skip = {0}
    for i in range(1, len(texts)):  # 表紙の次から続く目次のページ (見出しが 12 以上並ぶ) を飛ばす
        if sum(k in texts[i] for k in keys) >= 12:
            skip.add(i)
        else:
            break
    found = {}
    for (_, t), k in zip(toc, keys):
        for i, tx in enumerate(texts):
            if i not in skip and k in tx:
                found[t] = i + 1
                break
    return found, len(texts)

DEF = json.load(open(os.path.join(ROOT, "src", "LumberAiSim.Core", "Data", "definitions.json"), encoding="utf-8"))
SQL = open(os.path.join(ROOT, "db", "01_create_schema.sql"), encoding="utf-8").read()

EXTRA_CSS = """
table.grid td.c1 { font-weight: bold; }
h2, h3 { break-after: avoid; } table.grid th { white-space: nowrap; }
table.grid.small { font-size: 8.5pt; }
table.grid.small td, table.grid.small th { padding: 2.5pt 5pt; }
.code { font-family: Consolas, monospace; font-size: 8.8pt; }
pre { background: #f3f5f8; border: 1px solid #d9dee5; padding: 6pt 8pt; font-size: 8.8pt; white-space: pre-wrap; margin: 4pt 0 10pt; }
.arch { width: 100%; margin: 4pt 0 4pt; }
"""


def table(head, rows, cls="grid", first_bold=True):
    h = "".join(f"<th>{E(x)}</th>" for x in head)
    body = ""
    for r in rows:
        cells = []
        for j, c in enumerate(r):
            klass = " class='c1'" if first_bold and j == 0 else ""
            cells.append(f"<td{klass}>{c if isinstance(c, Raw) else E(str(c))}</td>")
        body += "<tr>" + "".join(cells) + "</tr>"
    return f"<table class='{cls}'><tr>{h}</tr>{body}</table>"


class Raw(str):
    pass


# ---------- ソースからの読み取り ----------
def parse_tables():
    tables = []
    for m in re.finditer(r"--\s*([^\n]*)\n\s*CREATE TABLE dbo\.(\w+) \((.*?)\n    \);", SQL, re.S):
        comment, name, body = m.group(1).strip(), m.group(2), m.group(3)
        cols = []
        for line in body.split("\n"):
            line = line.strip().rstrip(",")
            cm = re.match(r"(\w+)\s+([A-Z]+(?:\([^)]*\))?(?:\(\d+\))?)\s*(.*)", line)
            if not cm or cm.group(1).upper() in ("CONSTRAINT",):
                continue
            col, typ, rest = cm.groups()
            note = ""
            if "--" in rest:
                rest, note = rest.split("--", 1)
            null = "NULL" if re.search(r"\bNULL\b", rest) and "NOT NULL" not in rest else "NOT NULL"
            keys = []
            if "PRIMARY KEY" in rest:
                keys.append("PK")
            if "REFERENCES" in rest:
                ref = re.search(r"REFERENCES dbo\.(\w+)", rest).group(1)
                keys.append(f"FK→{ref}")
            if "DEFAULT" in rest:
                d = re.search(r"DEFAULT \(([^)]*)\)", rest)
                if d:
                    keys.append(f"既定 {d.group(1)}")
            cols.append((col, typ.replace(" ", ""), null, " ".join(keys), note.strip()))
        idx = re.findall(r"CREATE INDEX (\w+) ON dbo\.%s \(([^)]*)\)" % name, SQL)
        tables.append((name, comment, cols, idx))
    return tables


def parse_classes():
    out = []
    src = os.path.join(ROOT, "src")
    for dirpath, _, files in os.walk(src):
        if "\\bin" in dirpath or "\\obj" in dirpath or "/bin" in dirpath or "/obj" in dirpath:
            continue
        for f in sorted(files):
            if not f.endswith(".cs"):
                continue
            text = open(os.path.join(dirpath, f), encoding="utf-8").read()
            ns = re.search(r"namespace ([\w\.]+)", text)
            m = re.search(r"((?:\s*///[^\n]*\n)+)\s*(?:\[[^\]]*\]\s*)*public (?:sealed |static |abstract |partial )*(?:class|record|interface|enum) (\w+)", text)
            if m:
                summary = re.sub(r"<[^>]+>|///", " ", m.group(1))
                summary = re.sub(r"\s+", " ", summary).strip()
                cls = m.group(2)
            else:
                c = re.search(r"(?:public|internal) (?:sealed |static |partial )*class (\w+)", text)
                cls, summary = (c.group(1) if c else f[:-3]), ""
            lines = text.count("\n") + 1
            rel = os.path.relpath(os.path.join(dirpath, f), src).replace("\\", "/")
            out.append((rel, ns.group(1) if ns else "", cls, summary, lines))
    return out


def parse_tests():
    out = []
    tdir = os.path.join(ROOT, "tests", "LumberAiSim.Tests")
    for f in sorted(os.listdir(tdir)):
        if not f.endswith(".cs"):
            continue
        text = open(os.path.join(tdir, f), encoding="utf-8").read()
        names = re.findall(r"\[Fact\]\s*public (?:async Task|void) (\w+)", text)
        if names:
            out.append((f, names))
    return out


# ---------- 本文 ----------
def build_html(pages):
    toc = []
    body = []
    fig = {"n": 0, "t": 0}

    def h1(t):
        toc.append((1, t))
        return f"<h1 class='ch'>{E(t)}</h1>"

    def h2(t):
        toc.append((2, t))
        return f"<h2>{E(t)}</h2>"

    def caption(t):
        fig["t"] += 1
        return f"<p style='font-size:9pt;margin:8pt 0 2pt'><b>表 {fig['t']}</b> {E(t)}</p>"

    d = DEF
    tables = parse_tables()
    classes = parse_classes()
    tests = parse_tests()
    n_tests = sum(len(n) for _, n in tests)

    # 1
    body.append(h1("1. はじめに"))
    body.append(h2("1.1 本書の目的"))
    body.append(f"<p>本書は、{E(SYSTEM)} (以下「本システム」) のシステム構成・機能・データ・外部インターフェース・計算方式・非機能要件の仕様を定める。</p>")
    body.append(h2("1.2 適用範囲"))
    body.append("<p>本書は本システム v1.0.0 と、同梱する定義 v1 (出典確認 2026-10-24) に適用する。画面ごとの操作は別冊「機能説明書」に記載する。</p>")
    body.append(h2("1.3 用語"))
    body.append(table(["用語", "意味"], [
        ("定義", "本システムが保持する知識一式 (セグメント・ユースケース・事例・技術・IoT 機器・規制・統計・教訓・部品・構築パターン・情報源・出典・調査メモ)。JSON 形式。"),
        ("出典 (fact)", "定義の項目の根拠となる公開ページの URL と、本文にそのまま載っている一節 (anchor)。"),
        ("情報源 (source)", "手動ダウンロードの取得先。種類 (kind) ごとに解析方法が決まる。"),
        ("保存先", "ファイル (データフォルダ) と SQL Server の 2 種類。利用者が操作ごとに選ぶ。"),
        ("部品 (component)", "構築例を構成するサービス・機器・回線・人員。課金モデル・単価・価格表の照合鍵を持つ。"),
        ("構築パターン (pattern)", "ユースケースを実現する構成の型。クラウドごとの変種 (variant) に部品と数量規則、経路、構築手順を持つ。"),
        ("シナリオ", "構築例の入力値。計算結果 (SimulationResult) と組で保存する。"),
    ]))

    # 2
    body.append(h1("2. システム概要"))
    body.append(h2("2.1 システムの目的"))
    body.append("<p>木材・建材の販売と住宅販売を行う企業が AI システム (生成 AI・文書 AI・画像認識・予測・IoT 分析) を検討するために、(1) 国内外の活用事例・技術と価格・IoT 機器・規制・統計を出典付きで提供し、(2) 最新情報を利用者の操作で取得して SQL Server とファイルに履歴付きで記録し、(3) 会社の規模と構築の選択から現実的な構築例 (構成・費用・工程・効果) を試算する。</p>")
    body.append(h2("2.2 機能概要"))
    body.append(table(["機能 ID", "機能名", "概要"], [
        ("F-01", "定義の読込・参照", "埋め込みまたは取り込み済みの定義を起動時に読み込み、ユースケース・事例・技術・IoT 機器・規制・統計を一覧・検索・詳細表示する。"),
        ("F-02", "手動ダウンロード", "選択した情報源を取得し、種類ごとに解析して、選択した保存先に記録する。"),
        ("F-03", "差分判定", "保存先ごとの前回成功分と比較し、変化の種類・新着・価格改定・新規機器・出典一節の有無を判定する。"),
        ("F-04", "履歴管理", "ダウンロード・価格・機器名・統計・構築例・定義の版・操作を保存先ごとに記録し、参照・差分表示する。"),
        ("F-05", "構築例の試算", "シナリオから部品表・費用・導入工程・効果・対策・リスク・関係する規制と事例・IoT 機器候補を算出する。"),
        ("F-06", "図・報告書の出力", "構成図 (画面・PNG・SVG・クリップボード) と HTML 報告書を出力する。"),
        ("F-07", "構築例の保存・比較", "シナリオと結果を保存先へ保存・復元し、最大 6 件を比較する。"),
        ("F-08", "定義管理", "定義の取り込み (検査・差分・適用)、出典の修正・確認済み化、情報源の編集、版の復元を行う。"),
        ("F-09", "機器の手動登録", "IoT 機器名を手入力で保存先に登録する。"),
        ("F-10", "設定", "データフォルダ・接続文字列・単価の参照元・計算の既定値を管理し、SQL Server の DB と表を作成する。"),
        ("F-11", "コマンドライン実行", "画面を開かずに手動ダウンロード・試算・画面保存を行う。"),
    ], first_bold=True))
    body.append(h2("2.3 システム構成"))
    body.append(ARCH_SVG)
    body.append("<p style='text-align:center;font-size:9pt'>図 2-1 システム構成</p>")
    body.append(table(["構成要素", "内容"], [
        ("クライアント", "Windows デスクトップ アプリケーション (LumberAiSim.exe)。利用者の PC で動作する。"),
        ("定義", "実行ファイルに埋め込んだ definitions.json (約 2 MB)。取り込んだ定義はデータフォルダの definitions\\current.json に置く。"),
        ("ファイル保存先", "データフォルダ (既定 ドキュメント\\LumberAiSim)。取得本文・JSON Lines の履歴・構築例・定義の版を置く。"),
        ("SQL Server", "既定 .\\SQLEXPRESS の LumberAiSimDb。10 表に履歴・価格・機器名・統計・構築例・定義の版・操作を記録する。Windows 統合認証。"),
        ("外部情報源", "HTTPS で公開されている RSS/Atom、価格 API、為替 API、機器カタログ、論文・モデル API、出典ページ。"),
    ]))

    # 3
    body.append(h1("3. ソフトウェア構成"))
    body.append(h2("3.1 動作環境"))
    body.append(table(["項目", "仕様"], [
        ("OS", "Windows 10 / 11 (x64)"),
        ("実行環境", ".NET 10 デスクトップ ランタイム (net10.0-windows)。発行は ReadyToRun・フレームワーク依存"),
        ("データベース", "SQL Server 2022 (Express 可)"),
        ("ネットワーク", "HTTPS で外部情報源へ接続できること。Windows の既定プロキシ設定に従う"),
        ("PDF 等の閲覧", "HTML 報告書はブラウザ、SVG はブラウザ・Office で表示"),
    ]))
    body.append(h2("3.2 開発環境・使用技術"))
    body.append(table(["項目", "内容"], [
        ("言語", "C# (LangVersion latest)、Null 許容参照型有効"),
        ("UI", "Windows Forms (デザイナー不使用、コードで構築)"),
        ("外部パッケージ", "Microsoft.Data.SqlClient 6.1.7 (本体)。テストは xUnit 2.9.3 / Microsoft.NET.Test.Sdk 17.14.1"),
        ("ソリューション", "LumberAiSim.slnx (3 プロジェクト)"),
        ("定義の作成", "Python 3 (research/build_definitions.py、research/verify_anchor.py)"),
    ]))
    body.append(h2("3.3 プロジェクト構成"))
    body.append(table(["プロジェクト", "種類", "役割"], [
        ("LumberAiSim.Core", "クラスライブラリ", "定義モデル・検査、取得・解析、ファイル/SQL Server 保存、シミュレーション、構成図、HTML 報告書"),
        ("LumberAiSim.App", "Windows アプリ (exe)", "メイン画面と 10 タブ、ダイアログ、コマンドライン、画面保存"),
        ("LumberAiSim.Tests", "テスト", f"xUnit による単体・結合・画面起動テスト ({n_tests} 件)"),
    ]))
    body.append(h2("3.4 モジュール一覧"))
    body.append(caption("ソースファイルと主要な型"))
    body.append(table(["ファイル", "主要な型", "説明", "行数"],
                      [(r, c, s[:110] + ("…" if len(s) > 110 else ""), n) for r, ns, c, s, n in classes], cls="grid small"))

    # 4
    body.append(h1("4. 機能仕様"))
    body.append(h2("4.1 F-01 定義の読込・参照"))
    body.append(table(["項目", "仕様"], [
        ("読込順", "データフォルダの definitions\\current.json が存在し検査に合格すればそれを、無い・壊れている・検査に不合格なら埋め込みの定義を使う (不合格時は起動後に警告)。"),
        ("起動時の外部接続", "行わない。ネットワークと SQL Server には利用者の操作時だけ接続する。"),
        ("タブの生成", "各タブの画面部品は初回表示時に生成する (遅延生成)。"),
        ("収録件数", f"セグメント {len(d['segments'])}・ユースケース {len(d['useCases'])}・事例 {len(d['cases'])}・技術 {len(d['technologies'])}・IoT 機器 {len(d['iotDevices'])}・規制 {len(d['regulations'])}・統計 {len(d['stats'])}・教訓 {len(d['lessons'])}・部品 {len(d['components'])}・パターン {len(d['patterns'])}・情報源 {len(d['sources'])}・出典 {len(d['facts'])}・調査メモ {len(d['researchNotes'])}"),
    ]))
    body.append(h2("4.2 F-02 手動ダウンロード"))
    body.append(table(["項目", "仕様"], [
        ("入力", "情報源の選択 (複数)、保存先 (ファイル / SQL Server / 両方)。"),
        ("前処理", "選択した保存先ごとに準備 (フォルダ作成、DB と表の作成) を行う。失敗した保存先は以降の処理から外し、全情報源を保存失敗として結果に含める。"),
        ("取得", "情報源を 1 件ずつ順に取得する。Azure 小売価格 API は NextPageLink を最大 40 ページまで追い、全ページの Items を 1 つの JSON にまとめる。"),
        ("解析", "情報源の種類 (6.1 節) に応じて項目・価格・機器名・統計・出典の照合結果を取り出す。形式が読めない場合は本文を保存し結果を「要確認」とする。"),
        ("記録", "保存先ごとに 1 件のダウンロード記録と付随データを保存する。SQL Server は 1 トランザクションで記録し、付随データは一括挿入する。"),
        ("終了処理", "保存先ごとに操作履歴「手動ダウンロード」を記録する。出典の照合結果を状態ファイル (state\\fact-status.json) に反映する。"),
        ("中止", "利用者が中止すると、それまでに取得した分を残して処理を終える。"),
    ]))
    body.append(h2("4.3 F-03 差分判定"))
    body.append(table(["判定", "条件"], [
        ("失敗", "HTTP 状態が 2xx 以外、通信エラー、時間切れ、サイズ上限超過。本文は保存しない。前回比較の対象にしない。"),
        ("要確認", "出典の一節が 1 件以上見つからない、または本文を解析できない。"),
        ("初回", "保存先に同じ情報源の成功記録が無い。"),
        ("変化なし", "前回成功分とハッシュ (SHA-256) が一致。出典ページは正規化した本文、それ以外は取得したバイト列で計算する。"),
        ("変化あり", "上記以外。"),
    ]))
    body.append(table(["対象", "比較方法"], [
        ("RSS / Atom / JSON 一覧", "項目の鍵 (guid・id・link・題名の順) が前回に無ければ新着。情報源の絞り込み語に当たるか新着の項目を保存する。"),
        ("価格表", "価格鍵 (提供元|サービス|製品|SKU|メーター|リージョン|通貨) で突き合わせ、前回に無ければ「新メーター」、単価が変われば「値上げ」「値下げ」。"),
        ("機器名", "機器鍵 (認証番号|名称、無ければ事業者|名称|型式) が前回に無ければ新規。"),
        ("出典ページ", "HTML を正規化し、記号と空白を除いた形で一節を部分一致検索する。見つからない場合は一節の語 (英数字の語・日本語の 2 文字列) を多く含む行を 3 行まで候補として残す。PDF はハッシュ比較のみ。"),
    ]))
    body.append(h2("4.4 F-04 履歴管理"))
    body.append("<p>保存先ごとに 5 章の構造で記録する。参照時は保存先・種類・情報源で絞り込み、ダウンロード記録は 1 つ前の成功記録との行単位差分 (最長共通部分列、400 万マス超は出現回数差) を表示する。</p>")
    body.append(h2("4.5 F-05 構築例の試算"))
    body.append(table(["手順", "処理"], [
        ("1. 単価表の作成", "設定の参照元 (ファイル / SQL Server / 使わない) から価格鍵ごとの最新単価と為替 USD/JPY の最新値を読む。読めない場合は定義の既定単価のみとする。"),
        ("2. 変種の選択", "パターンごとに選択クラウドの変種を選ぶ。マルチは Azure → AWS の順。該当が無ければ先頭の変種を使い注記する。"),
        ("3. 部品の展開", "変種の部品のうち条件 (7.2 節) を満たすものについて、数量規則 (7.1 節) で数量を求める。"),
        ("4. 単価の決定", "7.3 節の順で単価を決め、円換算する。"),
        ("5. 集約", "同じ部品が複数パターンにある場合、共有種別 (ID・セキュリティ・監視・ネットワーク・データ基盤・連携・API・オンプレ・Copilot・回線・IoT ハブ・ストリーム・機器管理・デジタルツイン) は最大値、それ以外は合算する。"),
        ("6. 工程", "パターンのフェーズを名前で合流し、期間は最大、人月は合算、費用は人月 × 設定の人月単価。"),
        ("7. 関連情報", "選択パターンの用途に関係する規制 (次の期日順)、事例 (国内優先・新しい順・40 件まで)、IoT 機器 (パターンの機器カテゴリまたは入力した台数のカテゴリ) を抽出する。"),
        ("8. 効果", "削減時間 = 利用者数 × 1 人 1 月の削減時間 (未入力時は選択パターンの既定値の最大 + 残りの 0.5 倍の合計)。金額 = 削減時間 × 時間あたり人件費。投資回収 = (初期 + 導入工程) ÷ (金額 − 月額)、差が 0 以下なら算出しない。"),
    ]))
    body.append(h2("4.6 F-06 図・報告書の出力"))
    body.append(table(["出力", "仕様"], [
        ("構成図", "層 (利用者・端末・現場・IoT・接続・ネットワーク(IaaS連携)・取込・連携・データ基盤・AI・アプリ・体験) を列に、パターンの経路の箱を同じ層・名前で 1 つにまとめて配置する。統制・セキュリティと運用は層ごとに 1 箱へ合算して上段に置く。箱の色は区域、札は部品 (最大 6)・月額・セキュリティ (最大 3)。"),
        ("PNG", "2 倍で描画し 192 dpi を設定 (Office に貼っても原寸)。"),
        ("SVG", "画面描画と同じ図形データから生成。日本語の折り返しは全角 1.0・半角 0.55 の幅で概算。"),
        ("クリップボード", "PNG を格納。"),
        ("HTML 報告書", "前提・構成図 (SVG 埋め込み)・構成要素と経路・費用 (部品表と単価の出所)・導入工程・効果試算・セキュリティ対策・リスクと教訓・規制・事例・IoT 機器候補・構築手順・出典の 13 節。外部リンクは target=\"_blank\" rel=\"noopener\"。"),
    ]))
    body.append(h2("4.7 F-07 構築例の保存・比較"))
    body.append("<p>保存はシナリオ名・保存日時・操作者・クラウド・パターン・月額・初期 (導入工程を含む)・為替・定義の版・メモと、結果全体の JSON を記録する。SQL Server では部品表を t_scenario_component に行で記録する。復元は JSON から入力と結果を戻す。比較は同名を置き換えて最大 6 件を保持し、15 項目を横並びで表示する。</p>")
    body.append(h2("4.8 F-08 定義管理"))
    body.append(table(["操作", "仕様"], [
        ("検査", "id の重複・欠落、出典参照切れ、セグメント・層・数量規則・課金モデル・情報源種類の値、URL の https、単価の欠落、部品の代替参照、パターンの用途参照・部品参照などを検査する。誤りがあれば適用しない。"),
        ("適用", "版を現在 + 1 にし、current.json を一時ファイル経由で置き換える。差分 (集合ごとの追加・削除・変更) を要約として版の記録に残す。初回の変更時は元の版も「初期」として記録する。"),
        ("記録先", "ファイルには必ず、SQL Server は設定で SQL Server を使う場合に記録する。SQL Server 側の失敗は適用を止めずに結果へ表示する。"),
        ("出典の修正", "一節・内容・URL・種類・日付を変更して新しい版として適用し、確認済みにする。"),
        ("確認済み", "一節が見つからない状態の出典に確認日時を付け、要確認の表示から外す。再び見つかれば解除する。"),
        ("復元", "選んだ版の定義 JSON を新しい版として適用する。"),
    ]))
    body.append(h2("4.9 F-10 設定"))
    body.append(caption("設定項目 (%APPDATA%\\LumberAiSim\\settings.json)"))
    body.append(table(["項目", "既定値", "内容"], [
        ("ConnectionString", ".\\SQLEXPRESS / LumberAiSimDb / 統合認証 / 接続 5 秒", "SQL Server の接続文字列"),
        ("DataRoot", "空 (ドキュメント\\LumberAiSim)", "ファイル保存先。環境変数を展開する"),
        ("HistoryView", "File", "履歴タブの既定の表示元"),
        ("PriceSource", "File", "試算の単価に使う価格表 (File / Sql / None)"),
        ("MaxDownloadMb", "64", "1 ファイルの取得上限"),
        ("Operator", "空 (Windows のユーザー名)", "履歴に残す操作者名"),
        ("DefaultUsdJpy", "150", "為替の既定値"),
        ("PersonMonthJpy", "1,200,000", "人月単価"),
        ("HourlyCostJpy", "4,000", "時間あたり人件費"),
    ]))
    body.append("<p>設定は一時ファイルに書いてから置き換える。読めない場合は既定値で起動し、元のファイルを .bak に退避する。</p>")

    # 5
    body.append(h1("5. データ仕様"))
    body.append(h2("5.1 定義ファイル"))
    counts = [("segments", "セグメント", len(d["segments"])), ("useCases", "AI ユースケース", len(d["useCases"])), ("cases", "事例", len(d["cases"])),
              ("technologies", "技術・製品 (公表価格を含む)", len(d["technologies"])), ("iotDevices", "IoT 機器", len(d["iotDevices"])),
              ("regulations", "規制・制度", len(d["regulations"])), ("stats", "業界統計", len(d["stats"])), ("lessons", "教訓", len(d["lessons"])),
              ("components", "部品", len(d["components"])), ("patterns", "構築パターン", len(d["patterns"])), ("sources", "情報源", len(d["sources"])),
              ("facts", "出典", len(d["facts"])), ("researchNotes", "調査メモ", len(d["researchNotes"]))]
    body.append(caption("定義ファイルの集合"))
    body.append(table(["キー", "内容", "件数"], counts))
    kinds = Counter(f["kind"] for f in d["facts"])
    body.append(f"<p>出典の種類: HTML {kinds.get('html', 0)} 件・PDF {kinds.get('pdf', 0)} 件・JSON {kinds.get('json', 0)} 件。JSON 形式は camelCase、コメントと末尾カンマを許容する。</p>")
    body.append(h2("5.2 データベース (SQL Server)"))
    body.append(caption("表一覧"))
    body.append(table(["表", "内容", "列数"], [(n, c, len(cols)) for n, c, cols, _ in tables]))
    body.append("<p>表作成スクリプトは db\\01_create_schema.sql (実行ファイルに埋め込み)。存在しない表だけを作成するため繰り返し実行できる。データベースが無い場合は接続文字列の Database 名で作成する。</p>")
    for n, c, cols, idx in tables:
        body.append(f"<h3>{E(n)} — {E(c)}</h3>")
        body.append(table(["列", "型", "NULL", "制約", "備考"], cols, cls="grid small"))
        if idx:
            body.append("<p style='font-size:8.5pt'>索引: " + " / ".join(f"{E(i)} ({E(k)})" for i, k in idx) + "</p>")
    body.append(h2("5.3 ファイル保存先の構成"))
    body.append(table(["パス (データフォルダ配下)", "内容"], [
        ("downloads\\<情報源>\\yyyyMMdd-HHmmss-fff.<拡張子>", "取得した本文 (json / xml / html / pdf / csv / txt)"),
        ("history\\downloads.jsonl", "ダウンロード記録 (1 行 1 件)"),
        ("history\\checks\\<鍵>.json", "出典の照合結果"),
        ("history\\items\\<鍵>.json", "保存した項目"),
        ("history\\prices\\<鍵>.json", "価格表"),
        ("history\\devices.jsonl", "IoT 機器名 (取得分と手動登録)"),
        ("history\\stats.jsonl", "為替などの時系列値"),
        ("scenarios\\<鍵>.json / history\\scenarios.jsonl", "構築例の本体と一覧"),
        ("definitions\\current.json", "適用中の定義"),
        ("definitions\\history\\vNNNN_<日時>.json / history\\definitions.jsonl", "定義の版と記録"),
        ("history\\operations.jsonl", "操作履歴"),
        ("state\\fact-status.json", "出典の最新の照合結果と確認済みの印"),
    ]))
    body.append("<p>JSON Lines は追記で記録し、読込時に壊れた行は読み飛ばす。ダウンロード記録はファイル長が変わらない間は再読込しない。</p>")

    # 6
    body.append(h1("6. 外部インターフェース仕様"))
    body.append(h2("6.1 情報源の種類"))
    body.append(table(["種類", "形式", "解析内容"], [
        ("rss", "RSS 2.0 / RSS 1.0 (RDF) / Atom", "題名・リンク・日付 (RFC822・ISO・和文)・要約・分類・著者"),
        ("azure-prices", "Azure 小売価格 API (JSON)", "従量課金 (Consumption) のメーター: サービス・製品・SKU・メーター・リージョン・単位・単価・通貨・発効日"),
        ("aws-prices", "AWS Price List offer index (JSON)", "OnDemand の価格ディメンション: 製品属性・usagetype・説明・範囲・単位・USD 単価・発効日"),
        ("frankfurter", "Frankfurter API (JSON)", "基準通貨・日付・レート → 時系列値 (USD/JPY など)"),
        ("hf-models", "Hugging Face models API (JSON)", "モデル id・ダウンロード数・いいね・用途・ライブラリ・更新日"),
        ("github-releases", "GitHub releases API (JSON)", "タグ・名称・公開日・プレリリース・本文"),
        ("json-list", "任意の JSON 配列", "パラメーターで指定した配列パスと題名・リンク・日付・要約の項目"),
        ("giteki / device-list", "JSON または XML の一覧", "入れ子を平らにした行から名称・事業者・番号・年月日・無線種別・URL (列名はパラメーターで変更可)"),
        ("html-table", "HTML の表", "行数が最も多い表 (または指定番号) の列番号指定で名称・事業者・型式・番号・日付"),
        ("page-list", "HTML ページ", "正規化した各行に正規表現を当て、名前付きグループ name / vendor / model / category を取り出す"),
        ("page / pdf", "定義の出典ページ", "HTML は一節の照合、PDF はハッシュ比較"),
    ]))
    body.append(h2("6.2 情報源一覧"))
    grp = {"news": "更新情報", "price": "価格表", "stat": "為替・統計", "reg": "規制の新着", "device": "IoT 機器名", "paper": "論文", "model": "モデル・ツール"}
    body.append(caption("定義に収録した情報源 (このほか定義の出典ページが情報源になる)"))
    body.append(table(["グループ", "名称", "種類", "発行元"], [(grp.get(s["group"], s["group"]), s["name"], s["kind"], s["publisher"]) for s in d["sources"]], cls="grid small"))
    body.append(h2("6.3 HTTP 通信"))
    body.append(table(["項目", "仕様"], [
        ("方式", "HTTPS GET。自動リダイレクト、gzip / deflate / brotli の自動展開"),
        ("User-Agent", "一般的なブラウザ相当の値 (Chrome 130)"),
        ("Accept-Language", "ja, en-US;q=0.8"),
        ("時間制限", "接続 20 秒、全体 180 秒"),
        ("サイズ上限", "設定の取得上限 (既定 64 MB)。Content-Length または読込中の累計で判定"),
        ("プロキシ", "Windows の既定プロキシ、既定の資格情報"),
        ("文字コード", "Content-Type または meta の charset、UTF-8、Shift_JIS の順に判定"),
    ]))
    body.append(h2("6.4 出力ファイル"))
    body.append(table(["出力", "形式"], [
        ("HTML 報告書", "UTF-8 (BOM なし) の HTML 1 ファイル。図は SVG を埋め込み"),
        ("構成図", "PNG (192 dpi) / SVG (UTF-8)"),
        ("定義の書き出し", "UTF-8 (BOM なし) の JSON"),
    ]))

    # 7
    body.append(h1("7. 計算仕様"))
    body.append(h2("7.1 数量規則"))
    body.append("<p>月の稼働日 21 日、月の時間 730 時間とする。問合せ数 = 利用者数 × 1 人 1 日の問合せ数 × 21。総頁数 = 月の文書数 × 1 文書の頁数。IoT 日次メッセージ = 総台数 × 86,400 ÷ 送信間隔 (秒)。係数 f は部品ごとに指定する。</p>")
    body.append(table(["規則", "数量"], [
        ("fixed / one", "f"),
        ("users / queries", "利用者数 × f / 問合せ数 × f"),
        ("tokens-in / tokens-out", "問合せ数 × 1 問の入力 (出力) トークン ÷ 100 万 × f。トークン数はパターンの前提値 (既定 3,000 / 600)"),
        ("tokens-in-docs / tokens-out-docs", "総頁数 × 1 頁のトークン (既定 1,500 / 300) ÷ 100 万 × f"),
        ("pages / images", "総頁数 (1,000 頁単価なら ÷1,000) × f / 1 日の画像数 × 30 (1,000 画像単価なら ÷1,000) × f"),
        ("hours / hours-ha", "730 × f / 冗長なら 730 × 2 × f"),
        ("iot-devices[:カテゴリ]", "指定カテゴリ (省略時は全体) の台数 × f"),
        ("iot-msgs", "日次メッセージ × 30 (100 万単価なら ÷100 万) × メッセージ倍率 × f"),
        ("iot-conn-minutes", "総台数 × 43,200 ÷ 100 万 × f"),
        ("iot-hub-units", "切り上げ (日次メッセージ × メッセージ倍率 ÷ 1 ユニットの容量)。容量は f>1 なら f、既定 40 万"),
        ("iot-gateways", "切り上げ (総台数 ÷ f) (既定 50 台に 1 台)"),
        ("sims", "総台数 × f"),
        ("storage-gb", "f + 総頁数 × 0.15 MB × 12 か月 + 月間 IoT データ量 × 12 か月 (GB)"),
        ("gpu-hours", "max(GPU ノード数, ローカル LLM なら 1) × 730 × f"),
        ("sites / warehouses / factories / showrooms / offices / houses", "それぞれの拠点数・年間引渡戸数 × f"),
        ("ops-fte", "運用人員 (FTE) × f"),
    ]))
    body.append("<p>メッセージ倍率 = max(1, 切り上げ (1 通の大きさ ÷ 課金単位))。課金単位はパターンの前提値 messageUnitBytes (既定 4,096 バイト)。数量は小数第 4 位で丸める。</p>")
    body.append(h2("7.2 部品の条件"))
    body.append("<p>条件は「|」で OR、「&amp;」で AND を表す。空は常に採用する。</p>")
    body.append(table(["条件", "成立する場合"], [
        ("hybrid / no-hybrid", "オンプレ接続がなし以外 / なし"),
        ("hybrid-vpn / hybrid-50m / hybrid-100m / hybrid-1g / hybrid-line", "接続が VPN / 専用線 50Mbps / 100Mbps / 1Gbps / 専用線のいずれか"),
        ("redundant", "可用性が冗長"),
        ("residency-japan", "データを日本国内に置く"),
        ("m365 / m365-e5 / no-m365", "Microsoft 365 が E3/E5 / E5 / なし"),
        ("iot / iot:<カテゴリ>", "IoT 総台数 > 0 / 指定カテゴリの台数 > 0"),
        ("llm-standard / llm-high / llm-low / llm-domestic / llm-local / llm-cloud", "LLM の水準が 標準 / 高性能 / 低コスト / 国産 / ローカル / 標準・高性能・低コストのいずれか"),
        ("gpu", "GPU ノード数 > 0 またはローカル LLM"),
        ("core-onprem / core-iaas / core-saas", "基幹システムが オンプレ / IaaS / SaaS"),
        ("crm:<種類> / cloud:<名> / existing:<名>", "CRM / 構築先クラウド (マルチは常に成立) / 既存クラウド (両方は常に成立) が一致"),
    ]))
    body.append(h2("7.3 単価の決定と費用"))
    body.append(table(["順位", "単価の決め方"], [
        ("1", "課金モデルが free は 0、quote (要見積) は 0 として費用に含めず注記する。人月課金で単価未設定なら設定の人月単価。"),
        ("2", "照合鍵 (提供元・サービス・製品・含む語・含まない語) に当たる最新価格。複数当たる場合は日本リージョン優先、メーター名の短い順、発効日の新しい順、メーター名順。倍率 (scale) を掛けて部品の単位にそろえる。"),
        ("3", "定義の既定単価 (JPY があれば JPY、無ければ USD)。"),
    ]))
    body.append("<p>円換算は JPY はそのまま、USD は為替、EUR は為替 × 1.08。為替はシナリオで指定した値、ダウンロードした USD/JPY の最新値、設定の既定値の順に使う。月額 = 数量 × 円単価 (一時費用の部品は 0)、初期 = 数量 × 円単価 (一時費用の部品のみ)。年額 = 月額 × 12、初年度 = 初期 + 導入工程 + 年額、3 年 = 初期 + 導入工程 + 月額 × 36。金額表示は四捨五入 (0.5 は切り上げ)。</p>")

    # 8
    body.append(h1("8. 非機能仕様"))
    body.append(h2("8.1 性能"))
    body.append(table(["項目", "仕様"], [
        ("起動", "起動時に読むのは設定と定義のみ。タブは遅延生成。実測 1〜2 秒"),
        ("取得処理", "UI スレッドを止めない (非同期・スレッドプール)。進捗を逐次表示し中止できる"),
        ("差分表示", "行単位差分は 400 万マスを超える場合に簡易方式へ切り替えてメモリを抑える"),
        ("実行設定", "ワークステーション GC・非同時 GC、階層型コンパイルと PGO、発行時 ReadyToRun"),
    ]))
    body.append(h2("8.2 セキュリティ"))
    body.append(table(["項目", "仕様"], [
        ("データベース認証", "Windows 統合認証。接続文字列にパスワードを持たない既定値"),
        ("SQL", "すべてパラメーター化した SQL と一括挿入。DB 名は角括弧でエスケープ"),
        ("XML", "DTD 処理を無視し、外部実体を解決しない (XXE 対策)。実体の展開文字数を制限"),
        ("正規表現", "利用者が定義する正規表現は 2 秒、照合語は 1 秒で打ち切る"),
        ("外部リンク", "HTML 報告書のリンクは新しいタブで開き、opener を渡さない"),
        ("通信", "HTTPS の情報源のみ収録 (定義の検査で https を要求)"),
    ]))
    body.append(h2("8.3 信頼性"))
    body.append(table(["項目", "仕様"], [
        ("失敗の記録", "取得の失敗も履歴に残し、前回比較の対象から外す"),
        ("原子的な書込み", "設定と current.json は一時ファイルへ書いてから置き換える。SQL Server のダウンロード記録は 1 トランザクション"),
        ("縮退", "保存先の一方が使えなくても他方への保存を続ける。価格表を読めない場合は既定単価で試算する"),
        ("壊れたデータ", "設定・定義・JSON Lines の破損時は既定値・埋め込みの定義・該当行の読み飛ばしで継続する"),
    ]))
    body.append(h2("8.4 保守性"))
    body.append("<p>定義はコードから分離し、取り込みで更新する。情報源の追加・変更は定義の編集で行う。出典の一節は手動ダウンロードで公開ページと照合する。</p>")

    # 9
    body.append(h1("9. コマンドライン仕様"))
    body.append(table(["引数", "動作"], [
        ("(なし)", "メイン画面を表示する。"),
        ("--settings <パス>", "指定した設定ファイルで起動する。"),
        ("--download file|sql|both [--group <グループ>] [--only <id,…>]", "画面を開かずに手動ダウンロードする。グループは news・price・stat・reg・device・paper・model・page・feeds (出典ページ以外)・all。終了コードは失敗件数。"),
        ("--simulate <シナリオ JSON> [<出力 HTML>]", "シナリオを試算して部品表を標準出力し、出力先が指定されれば HTML 報告書を書く。"),
        ("--shots <フォルダ>", "全タブとサブ画面の画面、見本の構成図 (PNG/SVG)、報告書、シナリオを保存する。"),
    ]))
    body.append(table(["スクリプト", "内容"], [
        ("起動.cmd", "dist\\LumberAiSim.exe を起動する (無ければ発行してから起動)。"),
        ("手動ダウンロード.cmd file|sql|both [グループ]", "--download を実行し結果を表示する。"),
        ("build\\create-shortcut.ps1 [-NoPublish] [-Remove]", "Release 発行とデスクトップのショートカット作成・削除。"),
        ("build\\make-icon.ps1", "アプリのアイコン (7 サイズ) を生成する。"),
    ]))

    # 10
    body.append(h1("10. テスト仕様"))
    body.append(f"<p>xUnit によるテスト {n_tests} 件。SQL Server のテストは検証用 DB (LumberAiSimTestDb) を作成して実行後に削除し、接続できない環境では検証を省略する。画面テストは STA スレッドで全タブを生成し試算結果を表示する。</p>")
    rows = []
    for f, names in tests:
        rows.append((f, Raw("<br>".join(E(x) for x in names)), len(names)))
    body.append(table(["テストクラス", "テスト", "件数"], rows, cls="grid small"))

    toc_html = "".join(f"<div class='l{lv}'><span class='t'>{E(t)}</span><span class='dots'></span><span class='p'>{pages.get(t, '')}</span></div>" for lv, t in toc)
    cover = (f"<div class='cover'><div class='band'></div><h1>{E(SYSTEM)}</h1><div class='doc'>システム仕様書</div>"
             "<table><tr><td>版数</td><td>第 1.0 版</td></tr><tr><td>発行日</td><td>2026 年 10 月 25 日</td></tr>"
             "<tr><td>対象</td><td>本システム v1.0.0 (定義 v1)</td></tr></table></div>")
    front = ("<div class='page'><div class='toc-title'>改訂履歴</div><table class='grid'><tr><th>版数</th><th>発行日</th><th>内容</th></tr>"
             "<tr><td>第 1.0 版</td><td>2026-10-25</td><td>初版</td></tr></table>"
             f"<div class='toc-title' style='margin-top:16pt'>目次</div><div class='toc'>{toc_html}</div></div>")
    css = CSS.replace("機能説明書", "システム仕様書") + EXTRA_CSS
    doc = (f"<!doctype html><html lang='ja'><head><meta charset='utf-8'><title>{E(SYSTEM)} システム仕様書</title><style>{css}</style></head><body>"
           + cover + front + "".join(body) + "</body></html>")
    return doc, toc


ARCH_SVG = """<svg class='arch' viewBox='0 0 760 300' xmlns='http://www.w3.org/2000/svg' font-family='Yu Gothic UI, Meiryo, sans-serif' font-size='12'>
<defs><marker id='a' viewBox='0 0 10 10' refX='9' refY='5' markerWidth='7' markerHeight='7' orient='auto-start-reverse'><path d='M0,0 L10,5 L0,10 z' fill='#52606d'/></marker></defs>
<rect x='10' y='10' width='400' height='280' rx='8' fill='#eef2fb' stroke='#2f4f9a'/><text x='22' y='32' font-weight='bold' fill='#2f4f9a'>利用者の PC (Windows)</text>
<rect x='30' y='48' width='170' height='120' rx='6' fill='#fff' stroke='#1e5aa8'/><text x='42' y='70' font-weight='bold'>LumberAiSim.App</text><text x='42' y='92'>メイン画面・10 タブ</text><text x='42' y='112'>ダイアログ</text><text x='42' y='132'>コマンドライン</text><text x='42' y='152'>画面保存</text>
<rect x='220' y='48' width='170' height='120' rx='6' fill='#fff' stroke='#1e5aa8'/><text x='232' y='70' font-weight='bold'>LumberAiSim.Core</text><text x='232' y='92'>定義・検査</text><text x='232' y='112'>取得・解析・差分</text><text x='232' y='132'>保存 (ファイル/SQL)</text><text x='232' y='152'>試算・図・報告書</text>
<line x1='200' y1='108' x2='218' y2='108' stroke='#52606d' stroke-width='1.5' marker-end='url(#a)'/>
<rect x='30' y='190' width='170' height='80' rx='6' fill='#fff8ea' stroke='#8a4b00'/><text x='42' y='212' font-weight='bold'>定義 (埋め込み JSON)</text><text x='42' y='234'>definitions.json</text><text x='42' y='254'>current.json (取り込み)</text>
<rect x='220' y='190' width='170' height='80' rx='6' fill='#fff8ea' stroke='#8a4b00'/><text x='232' y='212' font-weight='bold'>データフォルダ</text><text x='232' y='234'>本文・履歴 (JSONL)</text><text x='232' y='254'>構築例・定義の版</text>
<line x1='305' y1='168' x2='305' y2='188' stroke='#52606d' stroke-width='1.5' marker-end='url(#a)'/>
<line x1='250' y1='168' x2='140' y2='188' stroke='#52606d' stroke-width='1.5' marker-end='url(#a)'/>
<rect x='450' y='20' width='300' height='110' rx='8' fill='#f0f4f4' stroke='#2f6b6b'/><text x='462' y='42' font-weight='bold' fill='#2f6b6b'>外部情報源 (HTTPS)</text>
<text x='462' y='64'>RSS/Atom (クラウド・AI・官公庁)</text><text x='462' y='84'>Azure 小売価格 API / AWS Price List / 為替</text><text x='462' y='104'>技適 Web-API・機器カタログ・論文・モデル</text><text x='462' y='122'>定義の出典ページ</text>
<rect x='450' y='170' width='300' height='110' rx='8' fill='#efeafb' stroke='#5b3fa0'/><text x='462' y='192' font-weight='bold' fill='#5b3fa0'>SQL Server (LumberAiSimDb)</text>
<text x='462' y='214'>t_download・t_fact_check・t_feed_item</text><text x='462' y='234'>t_price・t_device・t_stat</text><text x='462' y='254'>t_scenario・t_scenario_component</text><text x='462' y='272'>t_definition_version・t_operation_log</text>
<line x1='390' y1='80' x2='448' y2='75' stroke='#52606d' stroke-width='1.5' marker-end='url(#a)'/><text x='394' y='68' font-size='10' fill='#52606d'>手動取得</text>
<line x1='390' y1='140' x2='448' y2='215' stroke='#52606d' stroke-width='1.5' marker-end='url(#a)'/><text x='392' y='190' font-size='10' fill='#52606d'>保存・参照</text>
</svg>"""


def main():
    html_path = os.path.join(HERE, "spec.html")
    raw = os.path.join(HERE, "raw.pdf")
    out = os.path.join(os.path.dirname(HERE), "システム仕様書.pdf")
    pages = {}
    for _ in range(2):
        doc, toc = build_html(pages)
        open(html_path, "w", encoding="utf-8").write(doc)
        print_pdf(html_path, raw)
        pages, n = page_map(raw, toc)
    from pypdf import PdfReader, PdfWriter
    w = PdfWriter(clone_from=PdfReader(raw))
    w.add_outline_item("表紙", 0)
    w.add_outline_item("改訂履歴・目次", 1)
    parent = None
    for lv, t in toc:
        if t not in pages:
            continue
        if lv == 1:
            parent = w.add_outline_item(t, pages[t] - 1)
        else:
            w.add_outline_item(t, pages[t] - 1, parent=parent)
    w.add_metadata({"/Title": f"{SYSTEM} システム仕様書"})
    w.write(out)
    os.remove(raw)
    print("pages", n, "toc", len(toc), "missing", [t for _, t in toc if t not in pages], "->", out)


if __name__ == "__main__":
    main()

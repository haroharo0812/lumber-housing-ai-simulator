"""機能説明書 (A4 の PDF) を作る。
    python docs/manual/build_manual.py   → docs/機能説明書.pdf
HTML を作り Edge で PDF にし、見出しのページ番号を読み取って目次に入れて作り直し、しおりを付ける。
"""
import html
import json
import os
import re
import subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
E = html.escape

# (タイトル, 概要, [(画像, 見出し)], [(項目, 説明)])
SECTIONS = [
    ("画面のつくりと共通の操作", "アプリは 1 つの画面に 10 個のタブが並ぶ。上部の題名の帯、タブ、下端の状態表示の 3 段で構成する。",
     [("tab01.png", "起動直後の画面 (①タブ)")],
     [("10 個のタブ", "① 業界と AI ユースケース から ⑩ 設定 まで。タブの中身は初めて開いたときに作られる。"),
      ("状態表示 (下端)", "定義の版と出典確認日、ユースケース・事例・技術・IoT 機器・規制・部品・パターン・出典の件数、要確認の出典数、データフォルダ、起動にかかった秒数を表示する。"),
      ("一覧の操作", "どの一覧も列の幅を変えられ、行にマウスを置くと説明が出る。出典付きの行はダブルクリックで出典ページをブラウザで開く。"),
      ("タブ間の連携", "①から⑥へ「構築例を作る」、④から⑥へ「IoT 台数」を渡すなど、ボタンで関連するタブへ移れる。")]),
    ("① 業界と AI ユースケース", "木材建材・住宅販売のバリューチェーン 7 区分ごとに、AI の使いどころ (ユースケース 25 件) を一覧し、構築例づくりの起点にする。",
     [("tab01.png", "ユースケースの詳細と KPI の目安"), ("tab01_1_02.png", "関係する事例"), ("tab01_1_03.png", "参照パターン (構築例の型)")],
     [("区分の木", "森林・原木 / 製材・加工 / 建材流通・物流 / 住宅営業・設計 / 施工・現場 / アフター・居住 / 本社・共通 の下にユースケースが並ぶ。IoT を使うものには [IoT] が付く。"),
      ("詳細", "選んだユースケースの概要、現場の課題、使う AI 技術、必要なデータ、落とし穴、費用計算の前提値 (トークン数・頁数・送信間隔など)、関係する規制を表示する。"),
      ("KPI の目安", "指標・効果の目安・出典の確認状態。ダブルクリックで出典を開く。"),
      ("関係する事例", "同じ用途の国内・海外の事例を国内優先・新しい順で表示。ダブルクリックで出典を開く。"),
      ("参照パターン", "このユースケースを実現する構築パターンと、対応するクラウド・IoT の有無。"),
      ("この用途で構築例を作る", "参照パターンを⑥の入力に追加して⑥を開く。"),
      ("事例・技術へ移る", "「この用途の事例を見る」で②、「技術・製品を見る」で③を開く。")]),
    ("② 事例 (国内・海外)", "国内 53 件・海外 53 件の AI/IoT 活用事例を絞り込んで読み、出典まで確かめる。",
     [("tab02.png", "事例の一覧と詳細")],
     [("絞り込み", "地域 (国内・海外)、セグメント、用途、IoT を使う事例だけ、確定 (出典本文で確認済み) だけ、語による検索 (企業名・題名・技術・ベンダー)。"),
      ("一覧", "企業・国・セグメント・用途・題名・年・規模・IoT・クラウド・確からしさ・出典種別。件数は国内/海外/IoT 別に表示。"),
      ("詳細", "概要、公表されている効果、使った技術とベンダー、この企業で参考になる点、出典 URL と一節、一節の確認状態。"),
      ("選択中のユースケースで絞る", "①で選んだユースケースの用途に合わせて一覧を絞る。"),
      ("出典を開く", "ボタンまたはダブルクリックで出典ページを開く。")]),
    ("③ 技術・製品・価格", "AI 基盤・LLM・文書 AI・建設 DX・IoT 基盤・GPU・国産 LLM・IaaS 連携など 112 製品と公表価格 388 件を比べ、ダウンロードした最新の価格表を検索する。",
     [("tab03.png", "技術・製品 (定義)"), ("tab03_1_02.png", "価格表の検索 (手動ダウンロードした最新値)")],
     [("絞り込み", "分類・クラウド・語 (名称・ベンダー・メモ) で絞る。"),
      ("一覧", "名称・ベンダー・分類・クラウド・東京リージョン・データ所在・日本語対応・提供状況・課金方式・価格の件数。"),
      ("詳細と価格", "選んだ製品の説明・用途・公式 URL・出典と、公表価格 (項目・価格・通貨・単位・リージョン・時点)。価格はダブルクリックで出典を開く。"),
      ("公式ページを開く", "製品の公式ページをブラウザで開く。"),
      ("価格表の検索", "保存先 (ファイル / SQL Server) から最新の単価を読み込み、製品・SKU・メーター名の語で検索する。改定された単価と新しいメーターは色で示す。")]),
    ("④ IoT 機器", "具体的な製品名の IoT 機器 90 件と、手動ダウンロードや手動登録で集めた機器名を一覧し、構築例の台数に渡す。",
     [("tab04.png", "機器カタログ (事前調査の製品名)"), ("tab04_1_02.png", "収集した機器名")],
     [("機器カタログ", "カテゴリ・製品名・メーカー・国・測るもの・通信・電源・クラウド連携・価格・国内入手・技適。カテゴリ・セグメント・通信方式・語で絞れる。"),
      ("詳細", "測るもの、通信と電源、クラウド連携、API、価格、国内入手、用途区分、公式 URL と出典。"),
      ("公式ページを開く", "製品ページをブラウザで開く。"),
      ("構築例の IoT 台数へ", "選んだ機器のカテゴリの台数を入力し、⑥の入力に入れて⑥を開く。"),
      ("収集した機器名", "保存先を選んで読み込み、出所 (技適 Web-API・機器カタログ・ページ抽出・手動登録) と語で絞る。新規の機器は色で示し、ダブルクリックで製品ページを開く。"),
      ("機器を手動で登録", "機器名・メーカー・カテゴリ・通信・URL・メモを入力して、選んだ保存先に残す。"),
      ("機器名の収集へ", "⑦を開く。")]),
    ("⑤ 規制・制度・統計", "AI・個人情報・建築・木材・電波・労働安全などの法令・ガイドライン 43 件を期日順に確かめ、業界統計 44 件を参照する。",
     [("tab05.png", "規制・制度・標準 (期日順)"), ("tab05_1_02.png", "業界統計・市場")],
     [("絞り込み", "区分 (AI・建築・木材・電波など)、法域 (日本・EU・米国・国際)、今日以降に期日があるものだけ。"),
      ("一覧", "名称・法域・区分・状況・次の期日・次の出来事・関係する用途。1 年以内の期日は色で示す。"),
      ("詳細", "概要、AI/IoT システムへの含意、すべての期日、関係する用途、公式 URL、出典と一節。"),
      ("公式ページを開く", "官公庁などの公式ページを開く。"),
      ("業界統計", "住宅着工・木材自給率・木材価格・建設業就業者・AI 市場・先行企業の規模などの値・単位・期間・出典・傾向・含意。ダブルクリックで出典を開く。"),
      ("為替の最新値を読む", "ファイルまたは SQL Server に保存した為替 (USD/JPY) の最新値を表示する。")]),
    ("⑥ 構築例シミュレーション", "会社の規模と既存 IT、構築の選択を入れると、現実的な構築例の構成・費用・工程・効果を試算する。",
     [("tab06.png", "入力と構成図"), ("tab06_1_02.png", "部品表 (単価の出所つき)"), ("tab06_1_03.png", "費用・効果のまとめ"),
      ("tab06_1_04.png", "導入工程と体制"), ("tab06_1_05.png", "セキュリティ対策"), ("tab06_1_06.png", "リスク"),
      ("tab06_1_07.png", "規制・制度"), ("tab06_1_08.png", "先行企業事例"), ("tab06_1_09.png", "IoT 機器候補"), ("tab06_1_10.png", "比較")],
     [("① 会社プロファイル", "構築例の名前、従業員数、年間引渡戸数、建材流通売上、営業所・展示場・物流センター・工場・同時進行の現場の数、基幹システム、CRM、Microsoft 365、既存クラウド。"),
      ("② 構築の選択", "クラウド (Azure / AWS / マルチ)、LLM の水準 (標準・高性能・低コスト・国産・ローカル)、パターン (20 種から複数)、AI 利用者数、1 人 1 日の問合せ数、文書数と頁数、画像数。"),
      ("③ IoT", "機器カテゴリごとの台数、送信間隔、1 通の大きさ。"),
      ("④ 可用性など", "単一/冗長、データを日本国内に置く、オンプレ基幹との接続 (なし・VPN・専用線 50M/100M/1G)、GPU ノード数、運用人員、為替、1 人 1 月の削減時間、メモ。"),
      ("計算する", "単価表 (ダウンロードした最新価格 → 無ければ定義の既定単価) と為替を読み込んで計算する。"),
      ("構成図", "層 (利用者 → 端末・現場 → IoT・接続 → ネットワーク(IaaS連携) → 取込・連携 → データ基盤 → AI → アプリ・体験) ごとに箱を並べ、部品・月額・セキュリティを札で示す。統制・運用は上段。倍率を変えられ、箱をクリックすると部品ごとの数量×単価=月額の内訳を下に出す。"),
      ("部品表", "層・部品・クラウド・数量・単位・単価 (円換算)・月額・初期・数量の決め方・単価の出所。ダブルクリックで単価の出典を開く。"),
      ("費用・効果のまとめ", "月額・年額・初期費用・導入工程の人件費・初年度合計・3 年合計、削減時間と金額換算・投資回収の月数、単価の出所の内訳。"),
      ("導入工程と体制", "フェーズごとの期間・人月・費用・役割 (FTE)・成果物。"),
      ("セキュリティ対策・リスク", "水準 (必須・推奨・任意) と層ごとの対策、リスクと手当て。"),
      ("規制・事例・IoT 機器候補", "選んだ用途に関係する規制 (次の期日つき)、先行企業事例、IoT 機器の具体的な製品候補。ダブルクリックで出典や製品ページを開く。"),
      ("保存と読み込み", "ファイルへ保存 / SQL Server へ保存 (部品表は t_scenario_component に行で入る)。「保存した構築例を読む」で入力と結果を復元する。"),
      ("出力", "HTML 報告書 (前提・構成図・費用・工程・効果・対策・リスク・規制・事例・機器候補・構築手順・出典)、構成図の PNG・SVG 保存、図のコピー。"),
      ("比較", "「比較に追加」で最大 6 件を並べ、クラウド・パターン・費用・効果・投資回収などを横並びで比べる。「比較を消す」で空にする。")]),
    ("⑦ 情報の手動更新", "クラウド・AI ベンダー・官公庁の更新情報、価格表、為替、IoT 機器名、論文、モデル、定義の出典ページを、選んだ保存先にダウンロードして前回と比べる。",
     [("tab07.png", "情報源の選択と取得結果"), ("tab07_1_02.png", "今回拾った IoT 機器名")],
     [("情報源の一覧", "グループ別 (更新情報・価格表・為替/統計・規制の新着・IoT 機器名・論文・モデル/ツール・定義の出典ページ) に、発行元・信頼の根拠・種類・前回の取得 (ファイル / SQL Server) を表示する。"),
      ("選択", "グループ単位の選択ボタン、すべて、解除。チェックで個別に選ぶ。"),
      ("ダウンロード", "「ファイルへ」「SQL Server へ」「両方へ」。確認のあと取得し、経過を記録欄に出す。途中で「中止」できる。"),
      ("取得結果", "情報源・保存先ごとに 初回 / 変化なし / 変化あり / 要確認 / 失敗 と要約 (項目数・新着・価格改定・機器名の件数・一節の一致数)。"),
      ("項目", "新着・語に当たる項目・価格改定 (値上げ・値下げ・新メーター)。ダブルクリックで出典を開く。"),
      ("IoT 機器名", "技適 Web-API・機器カタログ・ページ抽出で拾った機器名・事業者・無線設備の種別・番号・年月日。新規は「新」。"),
      ("SQL Server の前回を読む", "SQL Server 側の前回の取得日時と結果を一覧に出す。")]),
    ("⑧ 履歴", "ファイル / SQL Server に残した履歴を種類ごとに読み、前回との違いや保存した本文を確かめる。",
     [("tab08.png", "履歴の一覧と詳細")],
     [("種類", "ダウンロード、価格 (最新値)、IoT 機器名、為替・統計、構築例、定義の版、操作。保存先と情報源で絞る。"),
      ("詳細", "選んだ記録の URL・HTTP 状態・サイズ・ハッシュ・要約・件数・一節の不一致と近い行などを表示する。"),
      ("前回と比べる", "同じ情報源の 1 つ前の取得との差分を色付きで表示する (ダブルクリックでも可)。"),
      ("保存した本文を開く", "ファイルならフォルダを開き、SQL Server なら本文を表示する。"),
      ("項目・価格・機器名・一節の結果を一覧", "その取得で保存した項目・価格改定・機器名・一節の確認結果をまとめて表示する。"),
      ("この版の定義を書き出す", "定義の版の記録から、その版の定義 JSON を保存する。"),
      ("データフォルダを開く", "ファイル保存先のフォルダを開く。")]),
    ("⑨ 定義", "アプリが持つ知識 (事例・技術・機器・規制・部品・パターン・情報源・出典) を版で管理し、取り込み・修正・元に戻すを行う。",
     [("tab09.png", "定義の取り込み・書き出し"), ("tab09_1_02.png", "出典の一節 (要確認の処理)"), ("tab09_1_03.png", "情報源の編集"),
      ("tab09_1_04.png", "版の履歴と元に戻す"), ("tab09_1_05.png", "事前調査で確かめきれなかったこと")],
     [("取り込み・書き出し", "現在の定義の版と件数を表示。定義ファイルを取り込む (検査 → 違いの確認 → 理由を入れて適用)、現在の定義・埋め込みの定義を書き出す。"),
      ("出典の一節", "全出典の状態 (一致・要確認・確認済み) を一覧。「要確認だけ」で絞り、「確認済みにする」「一節・内容・URL を直す」を行う。ダブルクリックで出典ページを開く。"),
      ("情報源の編集", "情報源の追加・編集 (種類・グループ・URL・絞り込む語・追加設定)、有効/無効の切り替え、削除。変更は新しい版として残る。"),
      ("版の履歴と元に戻す", "ファイル / SQL Server の版の履歴を読み、選んだ版の内容を新しい版として適用する。"),
      ("確かめきれなかったこと", "事前調査で確認できなかった点・公式どうしの食い違いの一覧。")]),
    ("⑩ 設定", "保存先と計算の既定値を決める。",
     [("tab10.png", "設定")],
     [("データフォルダ", "ファイル保存先 (既定は ドキュメント\\LumberAiSim)。「選ぶ…」で変更できる。"),
      ("SQL Server 接続文字列", "既定は .\\SQLEXPRESS の LumberAiSimDb。「接続テスト」で版と DB の有無を確かめ、「SQL Server を準備」で DB と 10 個の表を作る。"),
      ("操作者名", "履歴に残す名前 (空なら Windows のユーザー名)。"),
      ("取得上限・履歴の表示元", "1 ファイルの取得上限 (MB) と、⑧の既定の保存先。"),
      ("構築例の単価に使う価格表", "ファイル / SQL Server / 使わない (定義の既定単価だけ)。"),
      ("計算の既定値", "為替の既定値、人月単価 (導入工程の費用)、時間あたり人件費 (効果試算)。"),
      ("保存・データフォルダを開く", "設定を保存する。保存先の構成 (フォルダと表) を下に表示する。")]),
    ("画面を開かずに使う機能と出力物", "コマンドで起動・手動ダウンロード・試算・画面保存ができる。構築例は HTML 報告書と図で出力できる。",
     [("diagram.png", "構築例の構成図 (PNG/SVG 出力の例)")],
     [("起動.cmd", "発行済みの exe を起動する (無ければ発行してから起動)。"),
      ("デスクトップのショートカット", "build\\create-shortcut.ps1 で発行してショートカットを作る (-Remove で削除)。"),
      ("手動ダウンロード.cmd", "file / sql / both と グループ (news・price・stat・reg・device・paper・model・page・feeds・all) を指定して、画面を開かずにダウンロードする。"),
      ("--download", "LumberAiSim.exe --download file|sql|both --group … または --only 情報源id,… で同じことを行い、結果を 1 行ずつ出す。"),
      ("--simulate", "LumberAiSim.exe --simulate シナリオ.json 出力.html で、保存した入力から試算して部品表を出し、HTML 報告書を書く。"),
      ("--shots", "全タブとサブ画面の画面・見本の構成図・報告書を指定フォルダに保存する。"),
      ("HTML 報告書", "前提、構成図、構成要素と経路、費用 (部品表と単価の出所)、導入工程、効果試算、セキュリティ対策、リスク、規制、先行企業事例、IoT 機器候補、構築手順、出典を 1 ファイルにまとめる。外部リンクは新しいタブで開く。")]),
]


SYSTEM = "木材建材・住宅 AI 構築シミュレーター"
EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
TITLES = {0: "画面構成と共通操作", 11: "コマンドライン機能と出力物"}

CSS = """
@page { size: A4; margin: 18mm 16mm 18mm 16mm;
  @top-right { content: "SYSTEM_NAME 機能説明書"; font-size: 7.5pt; color: #7b8794; }
  @bottom-center { content: counter(page); font-size: 8pt; color: #52606d; } }
@page :first { @top-right { content: none; } @bottom-center { content: none; } }
* { box-sizing: border-box; }
body { font-family: 'Yu Gothic UI','Meiryo',sans-serif; color: #1f2933; font-size: 10pt; line-height: 1.65; margin: 0; }
.cover { }
.cover .band { background: #1e5aa8; height: 6mm; margin-top: 55mm; }
.cover h1 { font-size: 26pt; margin: 18mm 0 4mm; color: #1f2933; }
.cover .doc { font-size: 34pt; font-weight: bold; color: #1e5aa8; letter-spacing: 4pt; }
.cover table { margin: 85mm 0 0 auto; border-collapse: collapse; font-size: 10.5pt; }
.cover td { padding: 3pt 10pt; border-bottom: 1px solid #c9d1db; }
.cover td:first-child { color: #52606d; }
.page { page-break-before: always; }
h1.ch { font-size: 17pt; border-bottom: 2.5pt solid #1e5aa8; padding-bottom: 3pt; margin: 0 0 10pt; color: #1e5aa8; page-break-before: always; }
h2 { font-size: 13pt; border-left: 5pt solid #1e5aa8; padding-left: 7pt; margin: 14pt 0 6pt; }
h3 { font-size: 11pt; margin: 10pt 0 4pt; color: #2f4f9a; }
p { margin: 0 0 6pt; }
table.grid { width: 100%; border-collapse: collapse; margin: 4pt 0 10pt; font-size: 9.5pt; }
table.grid th, table.grid td { border: 1px solid #b8c2cc; padding: 4pt 6pt; vertical-align: top; text-align: left; }
table.grid th { background: #e6edf7; }
table.grid td.no { width: 8mm; text-align: center; }
table.grid td.name { width: 44mm; font-weight: bold; }
tr { break-inside: avoid; }
figure { margin: 4pt 0 12pt; break-inside: avoid; }
figure img { width: 100%; border: 1px solid #b8c2cc; }
figcaption { font-size: 9pt; text-align: center; margin-top: 3pt; }
.toc-title { font-size: 17pt; color: #1e5aa8; border-bottom: 2.5pt solid #1e5aa8; margin: 0 0 10pt; padding-bottom: 3pt; }
.toc div { display: flex; font-size: 10.5pt; margin: 3pt 0; }
.toc div.l2 { padding-left: 14pt; font-size: 10pt; }
.toc div.l1 { font-weight: bold; margin-top: 7pt; }
.toc .t { white-space: nowrap; } .toc .dots { flex: 1; border-bottom: 1px dotted #7b8794; margin: 0 4pt 4pt; } .toc .p { width: 18pt; text-align: right; }
""".replace("SYSTEM_NAME", SYSTEM)


def items_table(items, head="機能"):
    rows = "".join(f"<tr><td class='no'>{n}</td><td class='name'>{E(k)}</td><td>{E(v)}</td></tr>" for n, (k, v) in enumerate(items, 1))
    return f"<table class='grid'><tr><th>No</th><th>{head}</th><th>説明</th></tr>{rows}</table>"


def build_html(pages):
    toc = []
    body = []
    fig = {"n": 0}

    def figure(chap, img, cap):
        fig["n"] += 1
        return f"<figure><img src='img/{img}'><figcaption>図 {chap}-{fig['n']} {E(cap)}</figcaption></figure>"

    def h1(text):
        toc.append((1, text))
        return f"<h1 class='ch'>{E(text)}</h1>"

    def h2(text):
        toc.append((2, text))
        return f"<h2>{E(text)}</h2>"

    body.append(h1("1. はじめに"))
    body.append(h2("1.1 本書の目的"))
    body.append(f"<p>本書は、{E(SYSTEM)} (以下「本システム」) の画面構成と各画面の機能を説明する。</p>")
    body.append(h2("1.2 システムの概要"))
    body.append("<p>本システムは、木材・建材の販売と住宅販売を行う企業が AI システム (生成 AI・文書 AI・画像認識・予測・IoT 分析) を検討するための Windows アプリケーションである。主な機能は次のとおり。</p>")
    body.append(items_table([
        ("情報の参照", "国内外の AI/IoT 活用事例、技術・製品と公表価格、IoT 機器 (製品名)、規制・制度、業界統計を、出典付きで参照する。"),
        ("情報の手動収集と記録", "クラウド・AI ベンダー・官公庁の更新情報、価格表、為替、IoT 機器名、論文、モデル情報を利用者の操作で取得し、ファイルと SQL Server に履歴付きで記録する。"),
        ("構築例のシミュレーション", "会社の規模・既存 IT・構築の選択から、構成図・部品表・費用・導入工程・効果試算・セキュリティ対策・関係する規制と事例を作成し、保存・比較・報告書出力を行う。"),
        ("定義の管理", "本システムが保持する知識 (定義) を版で管理し、取り込み・修正・復元を行う。"),
    ]))
    body.append(h2("1.3 動作環境"))
    body.append(items_table([
        ("OS", "Windows 10 / 11 (64 ビット)"),
        ("ランタイム", ".NET 10 デスクトップ ランタイム"),
        ("データベース", "SQL Server 2022 (Express 可)。既定の接続先は .\\SQLEXPRESS、データベース名 LumberAiSimDb"),
        ("ファイル保存先", "既定は ドキュメント\\LumberAiSim"),
    ], head="項目"))
    body.append(h2("1.4 用語"))
    body.append(items_table([
        ("定義", "本システムが保持する事例・技術・IoT 機器・規制・統計・部品・構築パターン・情報源・出典の一式。"),
        ("出典", "定義の各項目の根拠となる公開ページと、そのページ本文の一節。"),
        ("情報源", "手動収集の取得先 (RSS・価格 API・機器カタログなど)。"),
        ("構築パターン", "AI ユースケースを実現する構成の型。Azure 版と AWS 版を持つ。"),
        ("部品", "構築例を構成するサービス・機器・回線・人員。単価と数量の決め方を持つ。"),
        ("シナリオ", "構築例の入力 (会社の規模・既存 IT・構築の選択) と計算結果。"),
    ], head="用語"))

    body.append(h1("2. 画面構成"))
    body.append(h2("2.1 画面一覧"))
    rows = "".join(f"<tr><td class='no'>{i}</td><td class='name'>{E(SECTIONS[i][0])}</td><td>{E(SECTIONS[i][1])}</td></tr>" for i in range(1, 11))
    body.append(f"<p>本システムは 1 つのメイン画面に 10 個のタブを持つ。</p><table class='grid'><tr><th>No</th><th>画面 (タブ)</th><th>概要</th></tr>{rows}</table>")
    _, lead0, imgs0, items0 = SECTIONS[0]
    body.append(h2("2.2 共通操作"))
    fig["n"] = 0
    body.append(f"<p>{E(lead0)}</p>")
    body.append(figure(2, imgs0[0][0], "メイン画面"))
    body.append(items_table(items0))

    body.append(h1("3. 各画面の機能"))
    fig["n"] = 0
    for i in range(1, 11):
        title, lead, imgs, items = SECTIONS[i]
        if i > 1:
            body.append("<div class='page'></div>")
        body.append(h2(f"3.{i} {title}"))
        body.append("<h3>(1) 概要</h3>" + f"<p>{E(lead)}</p>")
        body.append("<h3>(2) 画面イメージ</h3>" + figure(3, imgs[0][0], f"{title}: {imgs[0][1]}"))
        body.append("<h3>(3) 機能一覧</h3>" + items_table(items))
        if len(imgs) > 1:
            body.append("<h3>(4) 関連する画面</h3>")
            for img, cap in imgs[1:]:
                body.append(figure(3, img, f"{title}: {cap}"))

    _, lead, imgs, items = SECTIONS[11]
    body.append(h1("4. コマンドライン機能と出力物"))
    fig["n"] = 0
    body.append(h2("4.1 概要"))
    body.append(f"<p>{E(lead)}</p>")
    body.append(h2("4.2 機能一覧"))
    body.append(items_table(items))
    body.append(h2("4.3 出力例"))
    body.append(figure(4, imgs[0][0], imgs[0][1]))

    toc_html = "".join(f"<div class='l{lv}'><span class='t'>{E(text)}</span><span class='dots'></span><span class='p'>{pages.get(text, '')}</span></div>" for lv, text in toc)
    cover = (f"<div class='cover'><div class='band'></div><h1>{E(SYSTEM)}</h1><div class='doc'>機能説明書</div>"
             "<table><tr><td>版数</td><td>第 1.0 版</td></tr><tr><td>発行日</td><td>2026 年 10 月 25 日</td></tr>"
             "<tr><td>対象</td><td>本システム v1.0.0 (定義 v1)</td></tr></table></div>")
    front = ("<div class='page'><div class='toc-title'>改訂履歴</div><table class='grid'><tr><th>版数</th><th>発行日</th><th>内容</th></tr>"
             "<tr><td>第 1.0 版</td><td>2026-10-25</td><td>初版</td></tr></table>"
             f"<div class='toc-title' style='margin-top:16pt'>目次</div><div class='toc'>{toc_html}</div></div>")
    doc = (f"<!doctype html><html lang='ja'><head><meta charset='utf-8'><title>{E(SYSTEM)} 機能説明書</title><style>{CSS}</style></head><body>"
           + cover + front + "".join(body) + "</body></html>")
    return doc, toc


def print_pdf(html_path, pdf_path):
    url = "file:///" + html_path.replace("\\", "/")
    subprocess.run([EDGE, "--headless=new", "--disable-gpu", "--no-pdf-header-footer", f"--print-to-pdf={pdf_path}", url],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def page_map(pdf_path, toc):
    import pypdfium2 as pdfium
    doc = pdfium.PdfDocument(pdf_path)
    texts = [re.sub(r"\s+", "", doc[i].get_textpage().get_text_range()) for i in range(len(doc))]
    doc.close()
    found = {}
    for _, text in toc:
        key = re.sub(r"\s+", "", text)
        for i in range(2, len(texts)):
            if key in texts[i]:
                found[text] = i + 1
                break
    return found, len(texts)


def main():
    html_path = os.path.join(HERE, "manual.html")
    raw = os.path.join(HERE, "raw.pdf")
    out = os.path.join(os.path.dirname(HERE), "機能説明書.pdf")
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
    for lv, text in toc:
        if text not in pages:
            continue
        if lv == 1:
            parent = w.add_outline_item(text, pages[text] - 1)
        else:
            w.add_outline_item(text, pages[text] - 1, parent=parent)
    w.add_metadata({"/Title": f"{SYSTEM} 機能説明書"})
    w.write(out)
    os.remove(raw)
    print("pages", n, "toc", len(toc), "missing", [t for _, t in toc if t not in pages], "->", out)


if __name__ == "__main__":
    main()

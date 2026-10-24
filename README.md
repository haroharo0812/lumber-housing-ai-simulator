# 木材建材・住宅 AI 構築シミュレーター

木材・建材の販売と住宅販売を手がける企業が **AI システム (生成 AI・文書 AI・画像認識・予測・IoT 分析) を検討する** ための Windows デスクトップアプリ。

1. **世界の情報を手動で収集して SQL Server に記録する** — 国内外の事例、技術・製品と公表価格、IoT 機器 (具体的な製品名)、規制・制度、業界統計を事前調査 (2026-10-24) の定義として持ち、クラウド・AI ベンダー・官公庁の更新情報、Azure / AWS の価格表、為替、総務省 技適 Web-API などの機器名、論文、モデルを **利用者が押したときだけ** ダウンロードしてファイルと SQL Server に履歴を残す (自動では一切動かない)。
2. **現実的な構築例をシミュレーションする** — 会社の規模・既存 IT・構築の選択 (Azure / AWS / マルチ、LLM の水準、20 の構築パターン、IoT 機器の台数、オンプレ基幹との専用線/VPN 接続) を入れると、構成図・部品表 (単価の出所つき)・月額/初期/導入工程の費用・効果試算・セキュリティ対策・リスク・関係する規制・先行企業事例・IoT 機器候補・構築手順を出し、保存・比較・HTML 報告書にできる。

- C# / .NET 10 WinForms (デザイナー不使用)・外部パッケージは Microsoft.Data.SqlClient だけ
- 起動時にネットワークと SQL Server には触らない (低スペック PC でも 1〜2 秒で起動)
- 費用は公表価格 × 入力した規模の **試算** で見積ではない。効果は前提を明示した試算で断定ではない

## 起動

```
起動.cmd                                   … dist が無ければ発行してから起動
pwsh -File build/create-shortcut.ps1       … 発行してデスクトップにショートカットを作る
手動ダウンロード.cmd file|sql|both [news|price|stat|reg|device|paper|model|page|feeds|all]
                                           … 画面を開かずに手動ダウンロード (自動実行には登録しない)
```

必要なもの: .NET 10 デスクトップ ランタイム。SQL Server (Express 可) は「SQL Server へ」の操作を使うときだけ要る (⑩設定の「SQL Server を準備」で `LumberAiSimDb` と表を作る)。

## 画面 (10 タブ)

| タブ | できること |
|---|---|
| ① 業界と AI ユースケース | バリューチェーン 7 セグメント (森林・原木 / 製材・加工 / 建材流通・物流 / 住宅営業・設計 / 施工・現場 / アフター・居住 / 本社・共通) × AI ユースケース 25。課題・AI 技術・必要なデータ・KPI (出典付き)・落とし穴・費用計算の前提値・関係する事例・参照パターン。「この用途で構築例を作る」で⑥へ |
| ② 事例 (国内・海外) | 国内 53 件・海外 53 件の事例を地域・セグメント・用途・IoT・確からしさで絞る。出典の一節と確認状態 |
| ③ 技術・製品・価格 | AI 基盤・LLM・文書 AI・建設 DX・IoT 基盤・GPU・国産 LLM・IaaS 連携など 112 件と公表価格 388 件 (東京/日本リージョン・データ所在・日本語対応・提供状況つき)。⑦でダウンロードした価格表 (Azure 小売価格 API・AWS Price List) の最新値を検索 |
| ④ IoT 機器 | 事前調査の機器カタログ 90 件 (木材水分計・環境センサー・GPS・RFID・カメラ・ウェアラブル・ゲートウェイ・エッジ AI・ドローン・3D 計測・HEMS・構造モニタリング・製材検品装置・通信モジュール) と、⑦で集めた機器名 (技適 Web-API・AWS Partner Device Catalog・ECHONET Lite・LoRa Alliance・Wi-SUN・CSA Matter) と手動登録。カテゴリを構築例の IoT 台数へ渡せる |
| ⑤ 規制・制度・統計 | 法令・ガイドライン・標準 43 件を期日順に (AI 推進法・AI 事業者ガイドライン・EU AI Act・個情法・建築基準法 2025・BIM 図面審査・クリーンウッド法・EUDR・電波法/技適・航空法・労働安全・取適法 など) と設計への含意。業界統計 43 件 (住宅着工・木材自給率・木材価格・建設業就業者・AI 市場・先行企業の規模) |
| ⑥ 構築例シミュレーション | 入力 → 計算 → 構成図 (クリックで内訳)・部品表・費用のまとめ・導入工程と体制・セキュリティ対策・リスク・規制・先行企業事例・IoT 機器候補・比較。保存 (ファイル / SQL Server)・読み込み・HTML 報告書・PNG/SVG・コピー |
| ⑦ 情報の手動更新 | 情報源 48 + 定義の出典ページを選んで「ファイルへ」「SQL Server へ」「両方へ」。保存先ごとに前回分と比べ、新着・語に当たる項目・価格改定・新しい機器名・出典の一節の不一致を出す |
| ⑧ 履歴 | ダウンロード・価格 (最新値)・IoT 機器名・為替/統計・構築例・定義の版・操作。前回との差分、保存した本文 |
| ⑨ 定義 | 定義ファイルの取り込み (検査 → 違いの確認 → 適用)、出典の一節の確認・修正、情報源の編集、前の版へ戻す、事前調査で確かめきれなかったこと |
| ⑩ 設定 | データフォルダ、SQL Server 接続文字列 (接続テスト・DB と表の作成)、単価の参照元、為替・人月単価・時間あたり人件費の既定値 |

## 構築パターン (20)

社内ナレッジ RAG / 営業チャット・LINE 接客 / コールセンター要約 / 見積・積算 AI / 間取り・設計自動化 / 建築確認・長期優良住宅申請の文書 AI / 請求書・契約書 OCR / 契約レビュー AI / 建材需要予測・在庫最適化・調達 AI / 木材検品・等級判定 (画像・エッジ AI) [IoT] / 乾燥工程・プレカット工場の IoT [IoT] / 倉庫・物流・巡回点検 (GPS・RFID) [IoT] / 現場安全 (カメラ・ウェアラブル・熱中症) [IoT] / 施工進捗・品質と施工管理エージェント / 住宅 IoT・予兆保全 [IoT] / 森林計測とカーボン・トレーサビリティ [IoT] / パネル工場のライン制御・デジタルツイン [IoT] / バックオフィス生成 AI (Microsoft Copilot / Amazon Quick) / BIM・CAD 連携 AI / ローカル LLM (オンプレ GPU + クラウド管理)

各パターンは Azure 版と AWS 版 (マルチは両方) を持ち、調査した参照アーキテクチャ (Azure 26・AWS 22・GCP 1・ハイブリッド 1) から経路・構築手順・セキュリティ対策・リスク・IaaS 連携 (ExpressRoute / Direct Connect / VPN / Private Link / Arc / Outposts) を取り込んでいる。

### 費用の計算

- 部品 106 (Azure 34・AWS 36・SaaS 11・オンプレ 4・IoT 機器 13・共通 3 ほか)。単価は 2026-10-24 の **Azure 小売価格 API (japaneast・JPY)** と **AWS Price List (ap-northeast-1・USD)** から取った値を既定にし、`priceKey` を持つ部品は⑦でダウンロードした価格表の最新値に自動で置き換わる (単価の出所は部品表と報告書に出る)。価格表に無い部品は公表価格の既定値、実行回数に依存するものは「概算」と明記
- 数量規則: 利用者数 × 問合せ数 × トークン、文書数 × 頁数、画像数、IoT 台数 × 送信間隔 (IoT Hub は 4 KB 単位で 1 ユニット 40 万通/日、IoT Core は 5 KB 単位)、730 時間/月 (冗長なら 2 倍)、専用線の帯域、GPU 時間、FTE など
- 導入工程: PoC → パイロット → 本番構築 → 定着 (IoT は 機器選定・現場検証 → PoC 分析 → 本番構築・設置 → 定着) の人月 × 設定の人月単価
- 効果: 利用者 × パターンごとの削減時間の目安 × 時間あたり人件費 → 月額費用との差と投資回収 (前提は画面と報告書に明示)
- 為替: ⑦で取った ECB 参照レート (Frankfurter) → 無ければ設定の既定値

## 手動更新の仕組み

### 情報源 (48 + 定義の出典ページ)

| グループ | 情報源 |
|---|---|
| 更新情報 | Azure Updates・Azure Blog・AWS What's New・AWS Machine Learning Blog・AWS IoT Blog・Vertex AI リリースノート・OpenAI News・SORACOM ブログ |
| 価格表 | Azure 小売価格 API 7 件 (Foundry Models・Foundry Tools・AI Search・IoT Hub・Event Hubs/Fabric/Blob・ExpressRoute/VPN・GPU VM)、AWS Price List 9 件 (Bedrock・IoT Core・SiteWise・Kendra・Amazon Q・Textract・Direct Connect・VPC/VPN・S3) |
| 為替 | Frankfurter (ECB 参照レート) |
| 規制の新着 | 経済産業省 (Atom)・総務省 (news.rdf)・林野庁・農林水産省 |
| IoT 機器名 | 総務省 技適 Web-API 4 件 (氏名別)・AWS Partner Device Catalog・ECHONET Lite 認証製品・Microsoft Edge Secured-core・LoRa Alliance・Wi-SUN Alliance・CSA (Matter/Zigbee) |
| 論文 | arXiv 4 件 (木材×深層学習・建設現場×AI・間取り生成・森林計測) |
| モデル・ツール | Hugging Face (日本語モデル・LLM-jp)・GitHub リリース (Ollama・vLLM・Open WebUI) |
| 出典ページ | 定義の facts の URL ごとに 1 件 (HTML は一節の照合、PDF はハッシュ比較) |

### ダウンロードと比較

1. ⑦で情報源を選び、保存先 (ファイル / SQL Server / 両方) のボタンを押す
2. 保存先ごとに前回の成功分と比べる: RSS/Atom は新着と語の一致、価格表は新しいメーターと単価の改定、機器名は新規、出典ページは一節の有無 (無ければ「要確認」)
3. 結果は「初回 / 変化なし / 変化あり / 要確認 / 失敗」。失敗も履歴に残す
4. Azure 小売価格 API は NextPageLink を追って全ページを 1 つの JSON にまとめる。XML は DTD・外部実体を読まない (XXE 対策)。HTTP は Windows のプロキシ設定に従い、ブラウザ風の User-Agent を名乗る (技適 Web-API は UA 必須)

### 保存先

| | ファイル (データフォルダ、既定 `ドキュメント\LumberAiSim`) | SQL Server (`LumberAiSimDb`) |
|---|---|---|
| 本文 | `downloads\<情報源>\yyyyMMdd-HHmmss-fff.json/xml/html/pdf` | `t_download.content_gzip` |
| ダウンロード履歴 | `history\downloads.jsonl` | `t_download` |
| 項目 (新着・価格改定など) | `history\items\<鍵>.json` | `t_feed_item` |
| 価格表 | `history\prices\<鍵>.json` | `t_price` (価格鍵で最新値を引く) |
| IoT 機器名 | `history\devices.jsonl` | `t_device` |
| 為替・統計 | `history\stats.jsonl` | `t_stat` |
| 構築例 | `scenarios\<鍵>.json` + `history\scenarios.jsonl` | `t_scenario` + `t_scenario_component` |
| 出典の一節の確認 | `history\checks\<鍵>.json` | `t_fact_check` |
| 定義の版 | `definitions\history\` + `history\definitions.jsonl` | `t_definition_version` |
| 操作 | `history\operations.jsonl` | `t_operation_log` |

スクリプトは `db\01_create_schema.sql` (何度流してもよい)。

## 定義 (事前調査 2026-10-24)

`src/LumberAiSim.Core/Data/definitions.json` (埋め込み)。`research/` に作り方を残している。

- `research/SCHEMA.md` — 調査結果の書式と出典 (一節) のルール
- `research/verify_anchor.py` — 出典ページに一節が載っているかを確かめる (HTML・PDF・JSON)
- `research/out/*.json` — 調査エージェント 7 本の結果 (国内事例・海外事例・技術と価格・規制・IoT 機器・ユースケースと参照アーキ・統計)。すべて `ng=0` を確認
- `research/hand/*.json` — 手書きの部品表 (components)・パターン (patterns)・情報源 (sources)・ユースケースとパターンの対応 (usecases)
- `research/build_definitions.py` — 上を 1 つの定義にまとめる (参照切れの検査つき)

定義の数: ユースケース 25・事例 106・技術・製品 112 (公表価格 388 件)・IoT 機器 90・規制 43・統計 44・教訓 7・部品 106・パターン 20・情報源 48・出典 1,229 (HTML 840 / PDF 135 / JSON 254)。事前調査で確かめきれなかったことは⑨の「事前調査で確かめきれなかったこと」に 130 件。

## 開発

```
dotnet build LumberAiSim.slnx
dotnet test tests/LumberAiSim.Tests        … 32 件 (SQL Server が無ければ SQL のテストは何もせず通る)
dotnet run --project src/LumberAiSim.App -- --shots <フォルダ>     … 全タブの画面と見本の構築例を保存
dotnet run --project src/LumberAiSim.App -- --simulate scenario.json out.html
python -I research/build_definitions.py   … 定義を作り直す
```

構成: `LumberAiSim.Core` (定義モデル・取得・解析・保存・シミュレーション・図・報告書) / `LumberAiSim.App` (WinForms 10 タブ) / `LumberAiSim.Tests` (xUnit)。

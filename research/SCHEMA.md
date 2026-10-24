# 調査結果の書式 (木材建材・住宅 AI 構築シミュレーター)

アプリは「木材・建材の販売と住宅販売を手がける企業 (森林・原木 → 製材・プレカット → 建材流通・物流 → 住宅営業・設計 → 施工・現場 → アフター・居住、本社・共通)」
が **AI システム (生成 AI・文書 AI・画像認識・予測・IoT 分析など) を検討するための最新情報** を手動で収集して SQL Server に記録し、
**現実的な構築例 (構成図・部品表・月額費用・工程・リスク) をシミュレーション** する Windows アプリ。
IoT 活用 (センサー・カメラ・具体的なデバイス名) と、AWS / Azure などの IaaS 連携 (オンプレ基幹との専用線・VPN・GPU VM) も構成に含める。

調査日は **2026-10-24**。知識ではなく **その日に Web で確かめた内容** を書く。確かめきれないことは推測で埋めず `notes` に残す。

## 共通ルール

- 出力は `research/out/<グループ>.json` (UTF-8、BOM なし)。形は末尾の「出力ファイル」のとおり。
- すべての事実 (数値・価格・日付・効果・製品名) には **出典 (fact)** を付ける。fact は `facts[]` に 1 件ずつ置き、各オブジェクトの `factRef` / `factRefs` で id を指す。
- **anchor = 出典ページ本文にそのまま載っている一節**。言い換え・省略・「…」は不可。
  - 日本語ページ: 15〜60 文字を 1 文の中から切り出す (句読点を含んでよい)。
  - 英語ページ: 8〜25 語を 1 文の中から切り出す。
  - 表のセルやリンク文字列をまたがない。見出しだけの短い語は避ける。
  - **必ず** `python -I research/verify_anchor.py "URL" "一節"` で `OK` を確かめる。本文の確認は `python -I research/verify_anchor.py --dump "URL" --grep 語`。
  - 最終ファイルは `python -I research/verify_anchor.py --json research/out/<グループ>.json` で **ng=0** にする。NG が残る fact は削るか別ページに替える。
  - JavaScript で描画されるページ (本文が --dump に出ない) は出典にしない。別の公式ページ・プレスリリース・PDF に替える。
  - PDF は使ってよい (スクリプトが本文を取り出す)。PDF の fact には `"kind": "pdf"` を付ける (アプリは PDF を本文照合せずハッシュ比較だけにする)。
  - 価格は **公式の価格ページ** (azure.microsoft.com / aws.amazon.com / cloud.google.com / openai.com / anthropic.com / 各社公式) を出典にする。ブログ・まとめサイトは不可。
  - 事例は **当該企業の公式プレスリリース・IR・公式サイト、ベンダー公式の事例、官公庁** を優先。報道しかない場合は `sourceType: "報道"` と `confidence: "推論"`。
- fact の id はグループ接頭辞付きで一意にする (例: `f-jp-001`, `f-world-012`, `f-price-034`, `f-reg-005`, `f-iot-020`, `f-arch-011`, `f-stat-003`)。
- 日本語は「〜する」「〜できる」の常体で簡潔に。「大手」という語は使わない (「先行企業」と書く)。
- 2025〜2026 年の **提供終了・価格改定・法改正・施行日** は特に注意して拾う。

## fact の書式

```jsonc
{"id": "f-jp-001", "url": "https://...", "anchor": "本文にそのまま載っている一節", "ja": "この一節が述べていること (日本語・1 文)", "kind": "html", "date": "2025-06-10"}
// kind: html (既定) | pdf | json ・ date: ページに載っている発表日・更新日 (分かれば yyyy-MM-dd)
```

## セグメント id (固定)

| id | 名前 |
|---|---|
| forest | 森林・原木 (植林・伐採・原木流通・スマート林業) |
| mill | 製材・加工 (製材・乾燥・集成材/CLT・プレカット・検品) |
| distribution | 建材流通・物流 (問屋・販売店・倉庫・配送・EDI・需給/価格) |
| sales | 住宅営業・設計 (集客・接客・提案・プラン作成・見積/積算・契約) |
| site | 施工・現場 (工程・品質・安全・資材搬入・施工管理) |
| after | アフター・居住 (引渡し後の点検・修繕・住宅 IoT・スマートホーム・リフォーム) |
| corporate | 本社・共通 (経理・人事・法務・情報システム・ナレッジ・コンプライアンス) |

## グループごとの書式

### 1. 事例 `cases[]` (グループ cases-jp / cases-world)

```jsonc
{
  "id": "case-sfc-ai-plan",                 // case- で始まる kebab-case、一意
  "company": "住友林業",                    // 企業名 (正式名称)。公的機関なら機関名
  "country": "日本",                        // 日本 | 米国 | カナダ | 英国 | ドイツ | スウェーデン | フィンランド | オーストラリア | ...
  "segment": "sales",                       // 上の id
  "useCase": "設計自動化",                  // 下の「AI ユースケース区分」から 1 つ
  "title": "AI による間取り提案の自動化",   // 日本語 20〜40 字
  "summary": "日本語 2〜4 文。何の課題に、どの AI 技術を、どう使ったか。",
  "year": "2025",                           // 発表年 (分かれば yyyy-MM)
  "outcome": "公開されている効果・KPI (例: 作図時間 60% 減)。無ければ「効果の数値は公表なし」",
  "tech": "使った技術・製品 (例: Azure OpenAI Service、自社開発の CNN)",
  "vendor": "SIer・ベンダー (分かれば)",
  "scale": "全社 | 部門 | 実証(PoC) | 研究",
  "iot": false,                              // IoT 機器 (センサー・カメラ等) を使う事例なら true
  "cloud": "Azure | AWS | GCP | オンプレ | 不明",
  "sourceType": "公式プレスリリース | IR資料 | 公式サイト | ベンダー事例 | 官公庁 | 報道 | 論文",
  "confidence": "確定 | 推論",              // 出典本文で確認できた = 確定
  "factRef": "f-jp-001",
  "lesson": "この企業でも参考になる点・注意点 (日本語 1〜2 文)"
}
```

AI ユースケース区分 (useCase に書く語):
`ナレッジ検索(RAG)` `営業・接客AI` `設計自動化` `見積・積算AI` `文書AI(申請・契約)` `需要予測・在庫最適化` `価格・調達AI` `木材検品・等級判定(画像)` `現場安全・進捗(画像/IoT)` `物流・配送最適化` `乾燥・製造工程IoT` `住宅IoT・予兆保全` `顧客対応(コールセンター)` `森林計測・リモートセンシング` `ロボティクス・プレファブ` `BIM・CAD連携AI` `バックオフィス生成AI` `カーボン・トレーサビリティ` `失敗事例・撤退`

### 2. 技術・製品 `technologies[]` と価格 (グループ tech-pricing)

```jsonc
{
  "id": "tech-azure-openai",
  "name": "Azure OpenAI (Azure AI Foundry Models)",
  "vendor": "Microsoft",
  "category": "LLM API",                    // LLM API | AI基盤(PaaS) | RAG・検索 | 文書AI | 画像AI | 予測・最適化(ML) | 設計・積算AI(SaaS) | 建設DX(SaaS) | CRM・業務SaaS | IoT基盤 | エッジ・デバイス管理 | データ基盤 | 国産LLM | ローカルLLM・OSS | GPU・ハード | ネットワーク接続(IaaS連携) | ID・セキュリティ | ローコード・Copilot
  "cloud": "Azure",                         // Azure | AWS | GCP | マルチ | オンプレ | SaaS
  "tokyoRegion": "可",                      // 可 | 不可 | 不明 | 該当なし  (東京/日本リージョンで使えるか)
  "dataResidency": "日本国内に限定可",      // 日本国内に限定可 | 不可 | 不明
  "japanese": "対応",                       // 日本語の入出力・UI の対応 (対応 | 一部 | 不明)
  "status": "GA",                           // GA | プレビュー | 提供終了予定 | 提供終了
  "pricingModel": "トークン従量",           // トークン従量 | 時間課金 | ユーザー課金 | メッセージ従量 | ページ/画像従量 | 固定 | 見積
  "prices": [                               // 公表価格。単位と通貨を必ず書く。日本リージョンの価格を優先
    {"item": "GPT-4.1 入力 100 万トークン", "value": 2.0, "currency": "USD", "unit": "100万トークン", "region": "Japan East", "asOf": "2026-10-24", "factRef": "f-price-001"}
  ],
  "url": "https://...",
  "useCases": ["ナレッジ検索(RAG)", "営業・接客AI"],
  "notes": "モデルの提供状況・制約・2025〜2026 の変化 (提供終了・改定) など",
  "factRefs": ["f-price-001"]
}
```

価格はシミュレーションの計算に使うので、**計算できる形 (数値 + 単位 + 通貨)** にする。為替は ECB 参照レート (Frankfurter API `https://api.frankfurter.app/latest?from=USD&to=JPY`) の値も 1 件 `stats` 形式で入れる。

### 3. IoT 機器 `iotDevices[]` (グループ iot-devices)

**具体的な製品名・型番** を集める。カテゴリごとに国内で入手できるものを優先しつつ、海外の代表的な製品も入れる。

```jsonc
{
  "id": "iot-wagner-orion-950",
  "name": "Orion 950",                      // 製品名・型番 (正式表記)
  "vendor": "Wagner Meters",
  "country": "米国",
  "category": "木材水分計",                  // 木材水分計 | 温湿度・環境センサー | GPS・位置トラッカー | RFID・バーコード | ネットワークカメラ | ウェアラブル・安全 | ゲートウェイ・ルーター | エッジAI計算機 | ドローン | 3Dスキャナー・計測 | スマートホーム・HEMS | 構造・地盤モニタリング | 建機・車両テレマティクス | 製材・検品装置 | 電力・エネルギー計測 | ビーコン・入退場 | 通信モジュール・SIM
  "segment": "mill",
  "useCases": ["乾燥・製造工程IoT"],
  "measures": "何を測る・何をする (含水率、温湿度、位置、画像…)",
  "connectivity": ["Bluetooth", "LTE-M"],   // LTE-M | NB-IoT | LTE/5G | LoRaWAN | Sigfox | ELTRES | Wi-SUN | Wi-Fi | Bluetooth | Ethernet | RS-485/Modbus | Zigbee/Matter | 衛星
  "power": "電池 | AC | PoE | ソーラー | 車両電源",
  "cloudIntegration": "AWS IoT Core / Azure IoT Hub / SORACOM / メーカー独自クラウド / ローカル保存 … (公式に書かれている連携先)",
  "api": "MQTT / REST API / CSV 出力 / SDK の有無 (公式記載)",
  "price": "公表価格 (税込/税抜・通貨)。非公表なら「要見積」",
  "availabilityJapan": "国内販売あり | 国内代理店あり | 直販(海外) | 不明",
  "giteki": "技適取得の記載 あり | なし | 不明",
  "url": "https://... (メーカー公式の製品ページ)",
  "factRef": "f-iot-001",
  "notes": "後継機・販売終了・対応規格など"
}
```

加えて、アプリが **機器名を自動で集める** ための公開 API / カタログの調べ方を `deviceSources[]` に書く
(例: 総務省 技適 Web-API の正しい URL とパラメーター・出力形式、AWS Partner Device Catalog、SORACOM の機器一覧、LoRa Alliance / CSA (Matter) の製品 DB の取り方)。
実際に 1 回呼んで動いた URL を `sampleUrl` に、応答の形 (JSON のキー名など) を `responseShape` に書く。

```jsonc
{"id": "ds-giteki", "name": "総務省 技術基準適合証明等を受けた機器の検索 Web-API", "url": "仕様ページ", "sampleUrl": "実際に動いた URL", "format": "json|xml|csv|html",
 "responseShape": "応答のキー名・件数の位置", "rateLimit": "記載があれば", "factRef": "f-iot-050", "notes": ""}
```

### 4. 規制・制度 `regulations[]` と統計 `stats[]` (グループ regulations)

```jsonc
{
  "id": "reg-ai-promotion-act",
  "name": "AI 推進法 (人工知能関連技術の研究開発及び活用の推進に関する法律)",
  "jurisdiction": "日本",                   // 日本 | EU | 米国 | 国際
  "area": "AI",                             // AI | 個人情報 | 著作権 | 建築 | 省エネ | 木材・森林 | 労働安全 | 取引・契約 | 電波・通信 | ドローン | 会計・税 | 不動産・住宅
  "status": "施行済",                       // 施行済 | 一部施行 | 成立・施行待ち | 審議中 | 提案
  "keyDates": [{"date": "2025-05-28", "event": "成立"}, {"date": "2025-09-01", "event": "全面施行"}],
  "summary": "日本語 2〜3 文",
  "implication": "AI / IoT システムを作るとき何をすべきか (設計・運用への含意)",
  "appliesTo": ["ナレッジ検索(RAG)", "現場安全・進捗(画像/IoT)"],
  "url": "https://... (官公庁・EU 公式)",
  "factRefs": ["f-reg-001"]
}
```

```jsonc
{"id": "stat-housing-starts-2025", "name": "新設住宅着工戸数 (2025 年)", "value": 759000, "unit": "戸", "period": "2025年", "source": "国土交通省 建築着工統計",
 "trend": "前年比 -4.1%", "implication": "シミュレーションの規模入力の目安 (日本語 1 文)", "factRef": "f-stat-001"}
```

### 5. ユースケースと参照アーキテクチャ (グループ usecases-arch)

`useCases[]`:
```jsonc
{
  "id": "uc-estimate-ai", "name": "見積・積算の自動化", "useCase": "見積・積算AI", "segment": "sales",
  "summary": "日本語 2〜3 文", "problem": "現場の課題", "aiTech": ["LLM", "OCR/文書AI"],
  "dataNeeds": ["過去見積", "図面 PDF", "単価マスタ"], "iot": false, "iotDeviceCategories": [],
  "kpis": [{"name": "見積作成時間", "typicalEffect": "50〜80% 短縮", "factRef": "f-arch-001"}],
  "maturity": "商用事例あり",            // 成熟 | 商用事例あり | 実証段階 | 研究段階
  "pitfalls": ["単価マスタの整備が先", "..."],
  "sizing": [{"key": "inputTokensPerRequest", "value": 4000, "note": "図面の注記 + 単価表の抜粋", "factRef": null}],   // 費用計算に使う前提値 (出典があれば factRef)
  "factRefs": []
}
```

`architectures[]` (ユースケースごとに Azure 版と AWS 版。必要なら GCP・オンプレ/ハイブリッド版):
```jsonc
{
  "id": "arch-knowledge-rag-azure", "useCaseId": "uc-knowledge-rag", "cloud": "Azure",
  "name": "社内ナレッジ RAG (Azure OpenAI + AI Search)",
  "services": [ {"name": "Azure OpenAI", "role": "回答生成 (GPT-4.1)", "layer": "AI"}, {"name": "Azure AI Search", "role": "ベクトル + 全文のハイブリッド検索", "layer": "AI"} ],
  //   layer: 利用者 | 端末・現場 | IoT・接続 | ネットワーク(IaaS連携) | 取込・連携 | データ基盤 | AI | アプリ・体験 | 統制・セキュリティ | 運用
  "iaasIntegration": "オンプレ基幹 (SAP 等) との接続方法: ExpressRoute / VPN Gateway / Private Link / Logic Apps … (公式サービス名で)",
  "iot": {"devices": "使う IoT 機器のカテゴリ", "ingest": "IoT Hub / IoT Core / Greengrass / IoT Edge …", "messageAssumption": "1 台あたり 1 分に 1 通・1 KB など"},
  "buildSteps": [{"no": 1, "title": "...", "detail": "...", "console": "ポータルの場所", "cli": "az ... (実在するコマンドのみ)", "security": "..."}],
  "controls": [{"layer": "ID・認証", "title": "Entra ID + 条件付きアクセス", "detail": "...", "level": "必須", "factRef": "f-arch-010"}],
  //   layer: ID・認証 | データ保護 | ネットワーク | AI固有(プロンプトインジェクション・出力検証) | 監視・ログ | 運用 | 法令
  "risks": [{"risk": "...", "mitigation": "..."}],
  "sizingNotes": "費用見積の前提 (例: IoT Hub S1 は 1 ユニット 40 万メッセージ/日)",
  "factRefs": ["f-arch-010"]
}
```

`lessons[]` (失敗・撤退の教訓、3〜8 件):
```jsonc
{"id": "lesson-zillow-offers", "company": "Zillow", "year": "2021", "what": "...", "why": "...", "lesson": "...", "factRef": "f-arch-030"}
```

## 出力ファイル

```jsonc
{
  "group": "cases-jp",
  "capturedAt": "2026-10-24",
  "cases": [],            // そのグループの配列 (技術なら technologies、IoT なら iotDevices と deviceSources、規制なら regulations と stats、アーキなら useCases・architectures・lessons)
  "facts": [],
  "notes": ["確かめきれなかったこと・公式どうしの食い違い・JS 描画で出典にできなかったページ などを日本語で (推測で埋めない)"]
}
```

- `facts` の `url` は `https://` で始める。同じ URL を複数の fact で使ってよい。
- 1 グループあたりの目安: 事例 30〜60 件、技術 40〜70 件 (価格 60〜120 件)、IoT 機器 50〜90 件 + 機器情報源 5〜10 件、規制 25〜40 件 + 統計 15〜30 件、ユースケース 20〜30 件 + アーキ 30〜50 件 + 教訓 5 件。
- 書き終えたら必ず `python -I research/verify_anchor.py --json research/out/<グループ>.json` を実行し、結果 (checked / ng) を notes の先頭に書く。

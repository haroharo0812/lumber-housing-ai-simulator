-- 木材建材・住宅 AI 構築シミュレーター: 履歴・価格・機器・構築例の保存先 (SQL Server)
-- アプリの「SQL Server を準備」ボタンでも同じ内容を流す。何度流しても壊れない (無い表だけ作る)。
-- データベースはアプリが接続文字列の Database= の名前で作る (既定 LumberAiSimDb)。
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;

IF OBJECT_ID(N'dbo.t_download', N'U') IS NULL
BEGIN
    -- 手動ダウンロード 1 回分。本文は GZip で圧縮して content_gzip に持つ
    CREATE TABLE dbo.t_download (
        download_id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_download PRIMARY KEY,
        source_id          NVARCHAR(200)  NOT NULL,
        source_name        NVARCHAR(400)  NOT NULL,
        source_kind        NVARCHAR(40)   NOT NULL,
        source_group       NVARCHAR(40)   NOT NULL CONSTRAINT df_t_download_group DEFAULT (N''),
        url                NVARCHAR(2000) NOT NULL,
        fetched_at         DATETIMEOFFSET(3) NOT NULL,
        http_status        INT            NOT NULL,
        content_type       NVARCHAR(200)  NOT NULL,
        byte_size          BIGINT         NOT NULL,
        sha256             CHAR(64)       NOT NULL,
        prev_sha256        CHAR(64)       NULL,
        change_kind        NVARCHAR(20)   NOT NULL,   -- 初回 / 変化なし / 変化あり / 要確認 / 失敗
        summary            NVARCHAR(2000) NOT NULL,
        error_message      NVARCHAR(2000) NULL,
        operator_name      NVARCHAR(200)  NOT NULL,
        machine_name       NVARCHAR(200)  NOT NULL,
        definition_version INT            NOT NULL,
        item_count         INT            NOT NULL CONSTRAINT df_t_download_item DEFAULT (0),
        new_item_count     INT            NOT NULL CONSTRAINT df_t_download_new DEFAULT (0),
        matched_count      INT            NOT NULL CONSTRAINT df_t_download_matched DEFAULT (0),
        price_count        INT            NOT NULL CONSTRAINT df_t_download_price DEFAULT (0),
        price_changed      INT            NOT NULL CONSTRAINT df_t_download_price_chg DEFAULT (0),
        device_count       INT            NOT NULL CONSTRAINT df_t_download_device DEFAULT (0),
        fact_total         INT            NOT NULL CONSTRAINT df_t_download_fact_total DEFAULT (0),
        fact_missing       INT            NOT NULL CONSTRAINT df_t_download_fact_missing DEFAULT (0),
        content_gzip       VARBINARY(MAX) NULL
    );
    CREATE INDEX ix_t_download_source ON dbo.t_download (source_id, fetched_at DESC) INCLUDE (http_status, sha256, change_kind);
END;

IF OBJECT_ID(N'dbo.t_fact_check', N'U') IS NULL
BEGIN
    -- 出典ページの一節 (anchor) を探した結果
    CREATE TABLE dbo.t_fact_check (
        fact_check_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_fact_check PRIMARY KEY,
        download_id   BIGINT        NOT NULL CONSTRAINT fk_t_fact_check_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        fact_id       NVARCHAR(200) NOT NULL,
        url           NVARCHAR(2000) NOT NULL,
        found         BIT           NOT NULL,
        nearest       NVARCHAR(MAX) NULL      -- 見つからないときの候補行 (改行区切り)
    );
    CREATE INDEX ix_t_fact_check_download ON dbo.t_fact_check (download_id);
    CREATE INDEX ix_t_fact_check_fact ON dbo.t_fact_check (fact_id, download_id DESC);
END;

IF OBJECT_ID(N'dbo.t_feed_item', N'U') IS NULL
BEGIN
    -- 更新情報・論文・モデル・価格変更などの項目 (新着か、語に当たるものだけ残す)
    CREATE TABLE dbo.t_feed_item (
        feed_item_id     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_feed_item PRIMARY KEY,
        download_id      BIGINT         NOT NULL CONSTRAINT fk_t_feed_item_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        item_key         NVARCHAR(400)  NOT NULL,
        title            NVARCHAR(2000) NOT NULL,
        link             NVARCHAR(2000) NOT NULL,
        published_at     DATETIMEOFFSET(3) NULL,
        summary          NVARCHAR(MAX)  NOT NULL,
        category         NVARCHAR(400)  NOT NULL,
        tag              NVARCHAR(200)  NOT NULL,
        matched_keywords NVARCHAR(2000) NOT NULL,
        is_new           BIT            NOT NULL
    );
    CREATE INDEX ix_t_feed_item_download ON dbo.t_feed_item (download_id);
END;

IF OBJECT_ID(N'dbo.t_price', N'U') IS NULL
BEGIN
    -- 価格表 (Azure 小売価格 API のメーター / AWS Price List の価格ディメンション)。シミュレーションの単価に使う
    CREATE TABLE dbo.t_price (
        price_id       BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_price PRIMARY KEY,
        download_id    BIGINT         NOT NULL CONSTRAINT fk_t_price_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        fetched_at     DATETIMEOFFSET(3) NOT NULL,
        provider       NVARCHAR(20)   NOT NULL,   -- azure / aws
        service_name   NVARCHAR(200)  NOT NULL,
        product_name   NVARCHAR(400)  NOT NULL,
        sku_name       NVARCHAR(400)  NOT NULL,
        meter_name     NVARCHAR(800)  NOT NULL,
        region_name    NVARCHAR(100)  NOT NULL,
        unit_name      NVARCHAR(100)  NOT NULL,
        unit_price     DECIMAL(18,8)  NOT NULL,
        currency_code  NCHAR(3)       NOT NULL,
        effective_date NVARCHAR(30)   NOT NULL,
        price_key      NVARCHAR(900)  NOT NULL,   -- provider|service|product|sku|meter|region|currency
        is_new         BIT            NOT NULL,
        is_changed     BIT            NOT NULL,
        prev_price     DECIMAL(18,8)  NULL
    );
    CREATE INDEX ix_t_price_download ON dbo.t_price (download_id);
    CREATE INDEX ix_t_price_key ON dbo.t_price (price_key, fetched_at DESC);
END;

IF OBJECT_ID(N'dbo.t_device', N'U') IS NULL
BEGIN
    -- IoT 機器の名前 (技適 Web-API・機器カタログ・ページ抽出・手動登録)
    CREATE TABLE dbo.t_device (
        device_id     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_device PRIMARY KEY,
        download_id   BIGINT         NULL CONSTRAINT fk_t_device_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        source_kind   NVARCHAR(40)   NOT NULL,   -- 技適 Web-API / 機器カタログ / ページ抽出 / 手動登録
        source_name   NVARCHAR(400)  NOT NULL,
        device_name   NVARCHAR(400)  NOT NULL,
        vendor_name   NVARCHAR(400)  NOT NULL,
        model_no      NVARCHAR(400)  NOT NULL,
        category      NVARCHAR(100)  NOT NULL,
        connectivity  NVARCHAR(200)  NOT NULL,
        radio_type    NVARCHAR(400)  NOT NULL,
        cert_no       NVARCHAR(100)  NOT NULL,
        cert_date     NVARCHAR(30)   NOT NULL,
        country       NVARCHAR(50)   NOT NULL,
        url           NVARCHAR(2000) NOT NULL,
        note          NVARCHAR(2000) NOT NULL,
        registered_at DATETIMEOFFSET(3) NOT NULL,
        operator_name NVARCHAR(200)  NOT NULL,
        is_new        BIT            NOT NULL
    );
    CREATE INDEX ix_t_device_download ON dbo.t_device (download_id);
    CREATE INDEX ix_t_device_name ON dbo.t_device (vendor_name, device_name);
END;

IF OBJECT_ID(N'dbo.t_stat', N'U') IS NULL
BEGIN
    -- 時系列の値 (為替レートなど)
    CREATE TABLE dbo.t_stat (
        stat_id     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_stat PRIMARY KEY,
        download_id BIGINT        NOT NULL CONSTRAINT fk_t_stat_download REFERENCES dbo.t_download (download_id) ON DELETE CASCADE,
        fetched_at  DATETIMEOFFSET(3) NOT NULL,
        series_name NVARCHAR(100) NOT NULL,
        period_text NVARCHAR(30)  NOT NULL,
        stat_value  DECIMAL(18,6) NOT NULL,
        unit_name   NVARCHAR(50)  NOT NULL,
        note        NVARCHAR(1000) NOT NULL
    );
    CREATE INDEX ix_t_stat_series ON dbo.t_stat (series_name, fetched_at DESC);
END;

IF OBJECT_ID(N'dbo.t_scenario', N'U') IS NULL
BEGIN
    -- 保存した構築例 (シナリオ)。入力と結果は JSON で持つ
    CREATE TABLE dbo.t_scenario (
        scenario_id        BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_scenario PRIMARY KEY,
        scenario_name      NVARCHAR(200)  NOT NULL,
        saved_at           DATETIMEOFFSET(3) NOT NULL,
        operator_name      NVARCHAR(200)  NOT NULL,
        cloud_name         NVARCHAR(40)   NOT NULL,
        pattern_ids        NVARCHAR(2000) NOT NULL,
        monthly_jpy        DECIMAL(18,0)  NOT NULL,
        initial_jpy        DECIMAL(18,0)  NOT NULL,
        fx_usd_jpy         DECIMAL(10,4)  NOT NULL,
        definition_version INT            NOT NULL,
        note               NVARCHAR(2000) NOT NULL,
        scenario_json      NVARCHAR(MAX)  NOT NULL
    );
    CREATE INDEX ix_t_scenario_saved ON dbo.t_scenario (saved_at DESC);
END;

IF OBJECT_ID(N'dbo.t_scenario_component', N'U') IS NULL
BEGIN
    -- 構築例の部品表 (SQL で集計できるように行で持つ)
    CREATE TABLE dbo.t_scenario_component (
        scenario_component_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_scenario_component PRIMARY KEY,
        scenario_id    BIGINT         NOT NULL CONSTRAINT fk_t_scenario_component_scenario REFERENCES dbo.t_scenario (scenario_id) ON DELETE CASCADE,
        component_id   NVARCHAR(200)  NOT NULL,
        component_name NVARCHAR(400)  NOT NULL,
        cloud_name     NVARCHAR(40)   NOT NULL,
        layer_name     NVARCHAR(60)   NOT NULL,
        kind_name      NVARCHAR(40)   NOT NULL,
        qty            DECIMAL(18,4)  NOT NULL,
        unit_name      NVARCHAR(100)  NOT NULL,
        unit_price     DECIMAL(18,8)  NOT NULL,
        currency_code  NCHAR(3)       NOT NULL,
        monthly_jpy    DECIMAL(18,0)  NOT NULL,
        initial_jpy    DECIMAL(18,0)  NOT NULL,
        basis          NVARCHAR(1000) NOT NULL,
        price_source   NVARCHAR(400)  NOT NULL
    );
    CREATE INDEX ix_t_scenario_component_scenario ON dbo.t_scenario_component (scenario_id);
END;

IF OBJECT_ID(N'dbo.t_definition_version', N'U') IS NULL
BEGIN
    -- 定義の版 (手動で取り込み・編集したときだけ増える)
    CREATE TABLE dbo.t_definition_version (
        definition_version_id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_definition_version PRIMARY KEY,
        version_no      INT            NOT NULL,
        applied_at      DATETIMEOFFSET(3) NOT NULL,
        operator_name   NVARCHAR(200)  NOT NULL,
        action_name     NVARCHAR(100)  NOT NULL,
        reason          NVARCHAR(2000) NOT NULL,
        summary         NVARCHAR(MAX)  NOT NULL,
        sha256          CHAR(64)       NOT NULL,
        definition_json NVARCHAR(MAX)  NOT NULL
    );
    CREATE INDEX ix_t_definition_version_at ON dbo.t_definition_version (applied_at DESC);
END;

IF OBJECT_ID(N'dbo.t_operation_log', N'U') IS NULL
BEGIN
    -- 操作の記録
    CREATE TABLE dbo.t_operation_log (
        operation_id  BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT pk_t_operation_log PRIMARY KEY,
        at_time       DATETIMEOFFSET(3) NOT NULL,
        operator_name NVARCHAR(200)  NOT NULL,
        machine_name  NVARCHAR(200)  NOT NULL,
        action_name   NVARCHAR(200)  NOT NULL,
        detail        NVARCHAR(MAX)  NOT NULL
    );
    CREATE INDEX ix_t_operation_log_at ON dbo.t_operation_log (at_time DESC);
END;

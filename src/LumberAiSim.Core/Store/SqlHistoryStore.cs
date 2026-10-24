using System.Data;
using System.Globalization;
using System.IO.Compression;
using LumberAiSim.Core.Model;
using Microsoft.Data.SqlClient;

namespace LumberAiSim.Core.Store;

/// <summary>
/// SQL Server への保存。本文は GZip で圧縮して t_download.content_gzip に入れる。
/// 接続は呼ばれたときだけ開く (アプリの起動時には SQL Server に触らない)。
/// </summary>
public sealed class SqlHistoryStore(string connectionString) : IHistoryStore
{
    public StoreKind Kind => StoreKind.Sql;

    public string ConnectionString { get; } = connectionString;

    public string Location
    {
        get
        {
            try
            {
                var b = new SqlConnectionStringBuilder(ConnectionString);
                return $"{b.DataSource} / {b.InitialCatalog}";
            }
            catch (ArgumentException)
            {
                return "(接続文字列が不正)";
            }
        }
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken ct)
    {
        var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        return cn;
    }

    /// <summary>データベースが無ければ作り、表を作る (何度呼んでもよい)。</summary>
    public async Task EnsureReadyAsync(CancellationToken ct = default)
    {
        var b = new SqlConnectionStringBuilder(ConnectionString);
        var db = string.IsNullOrWhiteSpace(b.InitialCatalog) ? "LumberAiSimDb" : b.InitialCatalog;
        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        await using (var cn = new SqlConnection(master.ConnectionString))
        {
            await cn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = cn.CreateCommand();
            cmd.CommandText = "IF DB_ID(@db) IS NULL EXEC (N'CREATE DATABASE ' + @q);";
            cmd.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = db;
            cmd.Parameters.Add("@q", SqlDbType.NVarChar, 300).Value = "[" + db.Replace("]", "]]") + "]";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        var script = Definition.ReadResource("schema.sql") ?? throw new InvalidDataException("schema.sql が埋め込まれていない。");
        await using (var cn = await OpenAsync(ct).ConfigureAwait(false))
        {
            await using var cmd = cn.CreateCommand();
            cmd.CommandText = script;
            cmd.CommandTimeout = 60;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>接続できるか (設定画面の「接続テスト」)。サーバーの版を返す。</summary>
    public async Task<string> TestAsync(CancellationToken ct = default)
    {
        var master = new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" };
        await using var cn = new SqlConnection(master.ConnectionString);
        await cn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50)) + N' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(100)) + N' / DB ' + CASE WHEN DB_ID(@db) IS NULL THEN N'未作成' ELSE N'あり' END";
        cmd.Parameters.Add("@db", SqlDbType.NVarChar, 128).Value = new SqlConnectionStringBuilder(ConnectionString).InitialCatalog;
        return (string)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public static byte[] Gzip(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(data);
        return ms.ToArray();
    }

    public static byte[] Gunzip(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        return ms.ToArray();
    }

    private static object Db(string? s) => s is null ? DBNull.Value : s;

    private static string Cut(string? s, int max) => s is null ? "" : s.Length > max ? s[..max] : s;

    private static long Id(string key) => long.Parse(key, CultureInfo.InvariantCulture);

    public async Task SaveDownloadAsync(DownloadRecord r, byte[]? content, DownloadPayload payload, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct).ConfigureAwait(false);
        long id;
        await using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT dbo.t_download (source_id, source_name, source_kind, source_group, url, fetched_at, http_status, content_type, byte_size, sha256, prev_sha256,
                    change_kind, summary, error_message, operator_name, machine_name, definition_version, item_count, new_item_count, matched_count,
                    price_count, price_changed, device_count, fact_total, fact_missing, content_gzip)
                OUTPUT INSERTED.download_id
                VALUES (@source_id, @source_name, @source_kind, @source_group, @url, @fetched_at, @http_status, @content_type, @byte_size, @sha256, @prev_sha256,
                    @change_kind, @summary, @error_message, @operator_name, @machine_name, @definition_version, @item_count, @new_item_count, @matched_count,
                    @price_count, @price_changed, @device_count, @fact_total, @fact_missing, @content_gzip);
                """;
            var p = cmd.Parameters;
            p.AddWithValue("@source_id", Cut(r.SourceId, 200));
            p.AddWithValue("@source_name", Cut(r.SourceName, 400));
            p.AddWithValue("@source_kind", Cut(r.SourceKind, 40));
            p.AddWithValue("@source_group", Cut(r.SourceGroup, 40));
            p.AddWithValue("@url", Cut(r.Url, 2000));
            p.Add("@fetched_at", SqlDbType.DateTimeOffset).Value = r.FetchedAt;
            p.AddWithValue("@http_status", r.HttpStatus);
            p.AddWithValue("@content_type", Cut(r.ContentType, 200));
            p.AddWithValue("@byte_size", r.Bytes);
            p.Add("@sha256", SqlDbType.Char, 64).Value = r.Sha256.Length == 64 ? r.Sha256 : r.Sha256.PadRight(64, '0');
            p.Add("@prev_sha256", SqlDbType.Char, 64).Value = Db(r.PrevSha256);
            p.AddWithValue("@change_kind", Cut(r.Change, 20));
            p.AddWithValue("@summary", Cut(r.Summary, 2000));
            p.Add("@error_message", SqlDbType.NVarChar, 2000).Value = Db(r.Error is null ? null : Cut(r.Error, 2000));
            p.AddWithValue("@operator_name", Cut(r.Operator, 200));
            p.AddWithValue("@machine_name", Cut(r.Machine, 200));
            p.AddWithValue("@definition_version", r.DefinitionVersion);
            p.AddWithValue("@item_count", r.ItemCount);
            p.AddWithValue("@new_item_count", r.NewItemCount);
            p.AddWithValue("@matched_count", r.MatchedCount);
            p.AddWithValue("@price_count", r.PriceCount);
            p.AddWithValue("@price_changed", r.PriceChangedCount);
            p.AddWithValue("@device_count", r.DeviceCount);
            p.AddWithValue("@fact_total", r.FactTotal);
            p.AddWithValue("@fact_missing", r.FactMissing);
            p.Add("@content_gzip", SqlDbType.VarBinary, -1).Value = content is null ? DBNull.Value : Gzip(content);
            id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        if (payload.Checks.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("fact_id", typeof(string));
            t.Columns.Add("url", typeof(string));
            t.Columns.Add("found", typeof(bool));
            t.Columns.Add("nearest", typeof(string));
            foreach (var c in payload.Checks)
                t.Rows.Add(id, Cut(c.FactId, 200), Cut(c.Url, 2000), c.Found, c.Nearest.Count == 0 ? DBNull.Value : string.Join("\n", c.Nearest));
            await BulkAsync(cn, tx, "dbo.t_fact_check", t, ct).ConfigureAwait(false);
        }

        if (payload.Items.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("item_key", typeof(string));
            t.Columns.Add("title", typeof(string));
            t.Columns.Add("link", typeof(string));
            t.Columns.Add("published_at", typeof(DateTimeOffset));
            t.Columns.Add("summary", typeof(string));
            t.Columns.Add("category", typeof(string));
            t.Columns.Add("tag", typeof(string));
            t.Columns.Add("matched_keywords", typeof(string));
            t.Columns.Add("is_new", typeof(bool));
            foreach (var i in payload.Items)
                t.Rows.Add(id, Cut(i.Key, 400), Cut(i.Title, 2000), Cut(i.Link, 2000), i.Published.HasValue ? i.Published.Value : DBNull.Value, i.Summary,
                    Cut(i.Category, 400), Cut(i.Tag, 200), Cut(string.Join(",", i.MatchedKeywords), 2000), i.IsNew);
            await BulkAsync(cn, tx, "dbo.t_feed_item", t, ct).ConfigureAwait(false);
        }

        if (payload.Prices.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("fetched_at", typeof(DateTimeOffset));
            t.Columns.Add("provider", typeof(string));
            t.Columns.Add("service_name", typeof(string));
            t.Columns.Add("product_name", typeof(string));
            t.Columns.Add("sku_name", typeof(string));
            t.Columns.Add("meter_name", typeof(string));
            t.Columns.Add("region_name", typeof(string));
            t.Columns.Add("unit_name", typeof(string));
            t.Columns.Add("unit_price", typeof(decimal));
            t.Columns.Add("currency_code", typeof(string));
            t.Columns.Add("effective_date", typeof(string));
            t.Columns.Add("price_key", typeof(string));
            t.Columns.Add("is_new", typeof(bool));
            t.Columns.Add("is_changed", typeof(bool));
            t.Columns.Add("prev_price", typeof(decimal));
            foreach (var p in payload.Prices)
                t.Rows.Add(id, r.FetchedAt, Cut(p.Provider, 20), Cut(p.Service, 200), Cut(p.Product, 400), Cut(p.Sku, 400), Cut(p.Meter, 800), Cut(p.Region, 100),
                    Cut(p.Unit, 100), Dec(p.Price), Cut(p.Currency, 3).PadRight(3), Cut(p.EffectiveDate, 30), Cut(p.PriceKey, 900), p.IsNew, p.IsChanged,
                    p.PrevPrice.HasValue ? Dec(p.PrevPrice.Value) : DBNull.Value);
            await BulkAsync(cn, tx, "dbo.t_price", t, ct).ConfigureAwait(false);
        }

        if (payload.Devices.Count > 0)
        {
            var t = DeviceTable();
            foreach (var d in payload.Devices) AddDeviceRow(t, id, d, d.RegisteredAt == default ? r.FetchedAt : d.RegisteredAt);
            await BulkAsync(cn, tx, "dbo.t_device", t, ct).ConfigureAwait(false);
        }

        if (payload.Stats.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("download_id", typeof(long));
            t.Columns.Add("fetched_at", typeof(DateTimeOffset));
            t.Columns.Add("series_name", typeof(string));
            t.Columns.Add("period_text", typeof(string));
            t.Columns.Add("stat_value", typeof(decimal));
            t.Columns.Add("unit_name", typeof(string));
            t.Columns.Add("note", typeof(string));
            foreach (var s in payload.Stats)
                t.Rows.Add(id, r.FetchedAt, Cut(s.Series, 100), Cut(s.Period, 30), Dec(s.Value), Cut(s.Unit, 50), Cut(s.Note, 1000));
            await BulkAsync(cn, tx, "dbo.t_stat", t, ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        r.Store = StoreKind.Sql;
        r.Key = id.ToString(CultureInfo.InvariantCulture);
    }

    private static decimal Dec(double v) => (decimal)Math.Clamp(v, -9_999_999_999, 9_999_999_999);

    private static DataTable DeviceTable()
    {
        var t = new DataTable();
        t.Columns.Add("download_id", typeof(long));
        t.Columns.Add("source_kind", typeof(string));
        t.Columns.Add("source_name", typeof(string));
        t.Columns.Add("device_name", typeof(string));
        t.Columns.Add("vendor_name", typeof(string));
        t.Columns.Add("model_no", typeof(string));
        t.Columns.Add("category", typeof(string));
        t.Columns.Add("connectivity", typeof(string));
        t.Columns.Add("radio_type", typeof(string));
        t.Columns.Add("cert_no", typeof(string));
        t.Columns.Add("cert_date", typeof(string));
        t.Columns.Add("country", typeof(string));
        t.Columns.Add("url", typeof(string));
        t.Columns.Add("note", typeof(string));
        t.Columns.Add("registered_at", typeof(DateTimeOffset));
        t.Columns.Add("operator_name", typeof(string));
        t.Columns.Add("is_new", typeof(bool));
        return t;
    }

    private static void AddDeviceRow(DataTable t, long? downloadId, DeviceRecord d, DateTimeOffset at) =>
        t.Rows.Add(downloadId.HasValue ? downloadId.Value : DBNull.Value, Cut(d.Source, 40), Cut(d.SourceName, 400), Cut(d.Name, 400), Cut(d.Vendor, 400), Cut(d.Model, 400),
            Cut(d.Category, 100), Cut(d.Connectivity, 200), Cut(d.Radio, 400), Cut(d.CertNo, 100), Cut(d.CertDate, 30), Cut(d.Country, 50), Cut(d.Url, 2000),
            Cut(d.Note, 2000), at, Cut(d.Operator, 200), d.IsNew);

    private static async Task BulkAsync(SqlConnection cn, SqlTransaction? tx, string table, DataTable t, CancellationToken ct)
    {
        using var bulk = new SqlBulkCopy(cn, SqlBulkCopyOptions.Default, tx) { DestinationTableName = table, BatchSize = 2000, BulkCopyTimeout = 120 };
        foreach (DataColumn c in t.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
        await bulk.WriteToServerAsync(t, ct).ConfigureAwait(false);
    }

    private const string DownloadColumns = """
        download_id, source_id, source_name, source_kind, source_group, url, fetched_at, http_status, content_type, byte_size, sha256, prev_sha256,
        change_kind, summary, error_message, operator_name, machine_name, definition_version, item_count, new_item_count, matched_count,
        price_count, price_changed, device_count, fact_total, fact_missing
        """;

    private static DownloadRecord ReadDownload(SqlDataReader x) => new()
    {
        Store = StoreKind.Sql,
        Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
        SourceId = x.GetString(1),
        SourceName = x.GetString(2),
        SourceKind = x.GetString(3),
        SourceGroup = x.GetString(4),
        Url = x.GetString(5),
        FetchedAt = x.GetDateTimeOffset(6),
        HttpStatus = x.GetInt32(7),
        ContentType = x.GetString(8),
        Bytes = x.GetInt64(9),
        Sha256 = x.GetString(10),
        PrevSha256 = x.IsDBNull(11) ? null : x.GetString(11),
        Change = x.GetString(12),
        Summary = x.GetString(13),
        Error = x.IsDBNull(14) ? null : x.GetString(14),
        Operator = x.GetString(15),
        Machine = x.GetString(16),
        DefinitionVersion = x.GetInt32(17),
        ItemCount = x.GetInt32(18),
        NewItemCount = x.GetInt32(19),
        MatchedCount = x.GetInt32(20),
        PriceCount = x.GetInt32(21),
        PriceChangedCount = x.GetInt32(22),
        DeviceCount = x.GetInt32(23),
        FactTotal = x.GetInt32(24),
        FactMissing = x.GetInt32(25),
    };

    public async Task<DownloadRecord?> LatestAsync(string sourceId, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT TOP (1) {DownloadColumns} FROM dbo.t_download WHERE source_id = @s AND error_message IS NULL AND http_status BETWEEN 200 AND 299 ORDER BY fetched_at DESC, download_id DESC";
        cmd.Parameters.AddWithValue("@s", sourceId);
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await x.ReadAsync(ct).ConfigureAwait(false) ? ReadDownload(x) : null;
    }

    public async Task<List<DownloadRecord>> ListDownloadsAsync(string? sourceId = null, int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT TOP (@n) {DownloadColumns} FROM dbo.t_download WHERE (@s IS NULL OR source_id = @s) ORDER BY fetched_at DESC, download_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        cmd.Parameters.Add("@s", SqlDbType.NVarChar, 200).Value = Db(sourceId);
        var list = new List<DownloadRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadDownload(x));
        return list;
    }

    public async Task<byte[]?> LoadContentAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT content_gzip FROM dbo.t_download WHERE download_id = @id";
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is byte[] b ? Gunzip(b) : null;
    }

    public async Task<List<FeedItem>> LoadItemsAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            SELECT item_key, title, link, published_at, summary, category, tag, matched_keywords, is_new
            FROM dbo.t_feed_item WHERE download_id = @id ORDER BY feed_item_id
            """;
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        var list = new List<FeedItem>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FeedItem
            {
                Key = x.GetString(0),
                Title = x.GetString(1),
                Link = x.GetString(2),
                Published = x.IsDBNull(3) ? null : x.GetDateTimeOffset(3),
                Summary = x.GetString(4),
                Category = x.GetString(5),
                Tag = x.GetString(6),
                MatchedKeywords = Split(x.GetString(7)),
                IsNew = x.GetBoolean(8),
            });
        }
        return list;
    }

    private static List<string> Split(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

    public async Task<List<FactCheckRecord>> LoadFactChecksAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT fact_id, url, found, nearest FROM dbo.t_fact_check WHERE download_id = @id ORDER BY fact_check_id";
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        var list = new List<FactCheckRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new FactCheckRecord
            {
                FactId = x.GetString(0),
                Url = x.GetString(1),
                Found = x.GetBoolean(2),
                Nearest = x.IsDBNull(3) ? [] : x.GetString(3).Split('\n').ToList(),
            });
        }
        return list;
    }

    private const string PriceColumns = "price_id, download_id, fetched_at, provider, service_name, product_name, sku_name, meter_name, region_name, unit_name, unit_price, currency_code, effective_date, is_new, is_changed, prev_price";

    private static PriceRecord ReadPrice(SqlDataReader x) => new()
    {
        Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
        DownloadKey = x.GetInt64(1).ToString(CultureInfo.InvariantCulture),
        FetchedAt = x.GetDateTimeOffset(2),
        Provider = x.GetString(3),
        Service = x.GetString(4),
        Product = x.GetString(5),
        Sku = x.GetString(6),
        Meter = x.GetString(7),
        Region = x.GetString(8),
        Unit = x.GetString(9),
        Price = (double)x.GetDecimal(10),
        Currency = x.GetString(11).Trim(),
        EffectiveDate = x.GetString(12),
        IsNew = x.GetBoolean(13),
        IsChanged = x.GetBoolean(14),
        PrevPrice = x.IsDBNull(15) ? null : (double)x.GetDecimal(15),
    };

    public async Task<List<PriceRecord>> LoadPricesAsync(DownloadRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"SELECT {PriceColumns} FROM dbo.t_price WHERE download_id = @id ORDER BY price_id";
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        var list = new List<PriceRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadPrice(x));
        return list;
    }

    public async Task<List<PriceRecord>> LatestPricesAsync(CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = $"""
            WITH ranked AS (
                SELECT p.*, ROW_NUMBER() OVER (PARTITION BY p.price_key ORDER BY p.fetched_at DESC, p.price_id DESC) AS rn
                FROM dbo.t_price p
                JOIN dbo.t_download d ON d.download_id = p.download_id
                WHERE d.error_message IS NULL AND d.http_status BETWEEN 200 AND 299
            )
            SELECT {PriceColumns} FROM ranked WHERE rn = 1
            """;
        cmd.CommandTimeout = 120;
        var list = new List<PriceRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadPrice(x));
        return list;
    }

    public async Task<List<DeviceRecord>> ListDevicesAsync(int max = 5000, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            SELECT TOP (@n) device_id, download_id, source_kind, source_name, device_name, vendor_name, model_no, category, connectivity, radio_type, cert_no, cert_date,
                   country, url, note, registered_at, operator_name, is_new
            FROM dbo.t_device ORDER BY registered_at DESC, device_id DESC
            """;
        cmd.Parameters.AddWithValue("@n", max);
        var list = new List<DeviceRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new DeviceRecord
            {
                Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                DownloadKey = x.IsDBNull(1) ? null : x.GetInt64(1).ToString(CultureInfo.InvariantCulture),
                Source = x.GetString(2),
                SourceName = x.GetString(3),
                Name = x.GetString(4),
                Vendor = x.GetString(5),
                Model = x.GetString(6),
                Category = x.GetString(7),
                Connectivity = x.GetString(8),
                Radio = x.GetString(9),
                CertNo = x.GetString(10),
                CertDate = x.GetString(11),
                Country = x.GetString(12),
                Url = x.GetString(13),
                Note = x.GetString(14),
                RegisteredAt = x.GetDateTimeOffset(15),
                Operator = x.GetString(16),
                IsNew = x.GetBoolean(17),
            });
        }
        return list;
    }

    public async Task SaveDeviceAsync(DeviceRecord device, CancellationToken ct = default)
    {
        if (device.RegisteredAt == default) device.RegisteredAt = DateTimeOffset.Now;
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        var t = DeviceTable();
        AddDeviceRow(t, null, device, device.RegisteredAt);
        await BulkAsync(cn, null, "dbo.t_device", t, ct).ConfigureAwait(false);
    }

    public async Task<List<StatRecord>> ListStatsAsync(string? series = null, int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT TOP (@n) stat_id, download_id, fetched_at, series_name, period_text, stat_value, unit_name, note FROM dbo.t_stat WHERE (@s IS NULL OR series_name = @s) ORDER BY fetched_at DESC, stat_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        cmd.Parameters.Add("@s", SqlDbType.NVarChar, 100).Value = Db(series);
        var list = new List<StatRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new StatRecord
            {
                Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                DownloadKey = x.GetInt64(1).ToString(CultureInfo.InvariantCulture),
                FetchedAt = x.GetDateTimeOffset(2),
                Series = x.GetString(3),
                Period = x.GetString(4),
                Value = (double)x.GetDecimal(5),
                Unit = x.GetString(6),
                Note = x.GetString(7),
            });
        }
        return list;
    }

    public async Task SaveScenarioAsync(ScenarioRecord r, string json, IReadOnlyList<ScenarioComponentRow> rows, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(ct).ConfigureAwait(false);
        long id;
        await using (var cmd = cn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT dbo.t_scenario (scenario_name, saved_at, operator_name, cloud_name, pattern_ids, monthly_jpy, initial_jpy, fx_usd_jpy, definition_version, note, scenario_json)
                OUTPUT INSERTED.scenario_id
                VALUES (@name, @at, @op, @cloud, @patterns, @monthly, @initial, @fx, @v, @note, @json)
                """;
            cmd.Parameters.AddWithValue("@name", Cut(r.Name, 200));
            cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.SavedAt;
            cmd.Parameters.AddWithValue("@op", Cut(r.Operator, 200));
            cmd.Parameters.AddWithValue("@cloud", Cut(r.Cloud, 40));
            cmd.Parameters.AddWithValue("@patterns", Cut(string.Join(",", r.Patterns), 2000));
            cmd.Parameters.AddWithValue("@monthly", (decimal)Math.Round(r.MonthlyJpy));
            cmd.Parameters.AddWithValue("@initial", (decimal)Math.Round(r.InitialJpy));
            cmd.Parameters.AddWithValue("@fx", (decimal)r.FxUsdJpy);
            cmd.Parameters.AddWithValue("@v", r.DefinitionVersion);
            cmd.Parameters.AddWithValue("@note", Cut(r.Note, 2000));
            cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = json;
            id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }
        if (rows.Count > 0)
        {
            var t = new DataTable();
            t.Columns.Add("scenario_id", typeof(long));
            t.Columns.Add("component_id", typeof(string));
            t.Columns.Add("component_name", typeof(string));
            t.Columns.Add("cloud_name", typeof(string));
            t.Columns.Add("layer_name", typeof(string));
            t.Columns.Add("kind_name", typeof(string));
            t.Columns.Add("qty", typeof(decimal));
            t.Columns.Add("unit_name", typeof(string));
            t.Columns.Add("unit_price", typeof(decimal));
            t.Columns.Add("currency_code", typeof(string));
            t.Columns.Add("monthly_jpy", typeof(decimal));
            t.Columns.Add("initial_jpy", typeof(decimal));
            t.Columns.Add("basis", typeof(string));
            t.Columns.Add("price_source", typeof(string));
            foreach (var c in rows)
                t.Rows.Add(id, Cut(c.ComponentId, 200), Cut(c.Name, 400), Cut(c.Cloud, 40), Cut(c.Layer, 60), Cut(c.Kind, 40), Dec(c.Qty), Cut(c.Unit, 100), Dec(c.UnitPrice),
                    Cut(c.Currency, 3).PadRight(3), (decimal)Math.Round(c.MonthlyJpy), (decimal)Math.Round(c.InitialJpy), Cut(c.Basis, 1000), Cut(c.PriceSource, 400));
            await BulkAsync(cn, tx, "dbo.t_scenario_component", t, ct).ConfigureAwait(false);
        }
        await tx.CommitAsync(ct).ConfigureAwait(false);
        r.Key = id.ToString(CultureInfo.InvariantCulture);
    }

    public async Task<List<ScenarioRecord>> ListScenariosAsync(int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT TOP (@n) scenario_id, scenario_name, saved_at, operator_name, cloud_name, pattern_ids, monthly_jpy, initial_jpy, fx_usd_jpy, definition_version, note FROM dbo.t_scenario ORDER BY saved_at DESC, scenario_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        var list = new List<ScenarioRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new ScenarioRecord
            {
                Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                Name = x.GetString(1),
                SavedAt = x.GetDateTimeOffset(2),
                Operator = x.GetString(3),
                Cloud = x.GetString(4),
                Patterns = Split(x.GetString(5)),
                MonthlyJpy = (double)x.GetDecimal(6),
                InitialJpy = (double)x.GetDecimal(7),
                FxUsdJpy = (double)x.GetDecimal(8),
                DefinitionVersion = x.GetInt32(9),
                Note = x.GetString(10),
            });
        }
        return list;
    }

    public async Task<string?> LoadScenarioJsonAsync(ScenarioRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT scenario_json FROM dbo.t_scenario WHERE scenario_id = @id";
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task SaveDefinitionVersionAsync(DefinitionVersionRecord r, string json, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = """
            INSERT dbo.t_definition_version (version_no, applied_at, operator_name, action_name, reason, summary, sha256, definition_json)
            OUTPUT INSERTED.definition_version_id
            VALUES (@v, @at, @op, @act, @reason, @summary, @sha, @json)
            """;
        cmd.Parameters.AddWithValue("@v", r.Version);
        cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.AppliedAt;
        cmd.Parameters.AddWithValue("@op", Cut(r.Operator, 200));
        cmd.Parameters.AddWithValue("@act", Cut(r.Action, 100));
        cmd.Parameters.AddWithValue("@reason", Cut(r.Reason, 2000));
        cmd.Parameters.AddWithValue("@summary", r.Summary);
        cmd.Parameters.Add("@sha", SqlDbType.Char, 64).Value = r.Sha256;
        cmd.Parameters.Add("@json", SqlDbType.NVarChar, -1).Value = json;
        var id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        r.Key = id.ToString(CultureInfo.InvariantCulture);
    }

    public async Task<List<DefinitionVersionRecord>> ListDefinitionVersionsAsync(CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT definition_version_id, version_no, applied_at, operator_name, action_name, reason, summary, sha256 FROM dbo.t_definition_version ORDER BY applied_at DESC, definition_version_id DESC";
        var list = new List<DefinitionVersionRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new DefinitionVersionRecord
            {
                Key = x.GetInt64(0).ToString(CultureInfo.InvariantCulture),
                Version = x.GetInt32(1),
                AppliedAt = x.GetDateTimeOffset(2),
                Operator = x.GetString(3),
                Action = x.GetString(4),
                Reason = x.GetString(5),
                Summary = x.GetString(6),
                Sha256 = x.GetString(7),
            });
        }
        return list;
    }

    public async Task<string?> LoadDefinitionJsonAsync(DefinitionVersionRecord record, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT definition_json FROM dbo.t_definition_version WHERE definition_version_id = @id";
        cmd.Parameters.AddWithValue("@id", Id(record.Key));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task LogAsync(OperationRecord r, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "INSERT dbo.t_operation_log (at_time, operator_name, machine_name, action_name, detail) VALUES (@at, @op, @m, @a, @d)";
        cmd.Parameters.Add("@at", SqlDbType.DateTimeOffset).Value = r.At;
        cmd.Parameters.AddWithValue("@op", Cut(r.Operator, 200));
        cmd.Parameters.AddWithValue("@m", Cut(r.Machine, 200));
        cmd.Parameters.AddWithValue("@a", Cut(r.Action, 200));
        cmd.Parameters.AddWithValue("@d", r.Detail);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<List<OperationRecord>> ListOperationsAsync(int max = 500, CancellationToken ct = default)
    {
        await using var cn = await OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = cn.CreateCommand();
        cmd.CommandText = "SELECT TOP (@n) at_time, operator_name, machine_name, action_name, detail FROM dbo.t_operation_log ORDER BY at_time DESC, operation_id DESC";
        cmd.Parameters.AddWithValue("@n", max);
        var list = new List<OperationRecord>();
        await using var x = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await x.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new OperationRecord { At = x.GetDateTimeOffset(0), Operator = x.GetString(1), Machine = x.GetString(2), Action = x.GetString(3), Detail = x.GetString(4) });
        return list;
    }
}

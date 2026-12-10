using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
namespace QbMobileExporter;

/// <summary>Creates the SQLite database and writes it into a .TEFA container (format v2, no encryption).
/// File = "QBMOBILE"(8) | version(1)=2 | the SQLite database bytes.
/// Version 1 files (encrypted, AES-256-GCM) are still readable by the app, but this writer no longer produces them.</summary>
public static class QbmWriter
{
    public const string Schema = @"
CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE accounts(id TEXT PRIMARY KEY, number TEXT, name TEXT, type TEXT, balance REAL, is_bank INTEGER DEFAULT 0);
CREATE TABLE customers(id TEXT PRIMARY KEY, name TEXT, phone TEXT, address TEXT, balance REAL);
CREATE TABLE vendors(id TEXT PRIMARY KEY, name TEXT, phone TEXT, address TEXT, balance REAL);
CREATE TABLE items(id TEXT PRIMARY KEY, name TEXT, type TEXT, price REAL, qty_on_hand REAL, income_id TEXT, income_name TEXT, expense_id TEXT, expense_name TEXT, asset_id TEXT, asset_name TEXT, vendor_id TEXT, vendor_name TEXT, cost REAL);
CREATE TABLE transactions(id TEXT PRIMARY KEY, date TEXT, type TEXT, ref_no TEXT, party_kind TEXT, party_id TEXT, party_name TEXT, memo TEXT, amount REAL, open_balance REAL, ar_ap_id TEXT, ar_ap_name TEXT, bank_id TEXT, bank_name TEXT);
CREATE TABLE txn_lines(txn_id TEXT, line_no INTEGER, account TEXT, description TEXT, debit REAL, credit REAL, side TEXT, amount REAL, account_id TEXT, account_name TEXT, item_id TEXT, item_name TEXT, item_account_id TEXT, item_account_name TEXT, counterpart INTEGER DEFAULT 0);
CREATE TABLE reports(key TEXT PRIMARY KEY, title TEXT, status TEXT, note TEXT, columns TEXT, rows TEXT);
CREATE INDEX ix_tx_date ON transactions(date);
CREATE INDEX ix_tx_party ON transactions(party_kind, party_id);
CREATE INDEX ix_ln_txn ON txn_lines(txn_id);";

    /// <summary>Creates an empty database in the system temp folder (never Downloads). Caller must call Encrypt then Wipe.</summary>
    public static SqliteConnection CreateDb(out string path)
    {
        path = Path.Combine(Path.GetTempPath(), "qbm_" + Guid.NewGuid().ToString("N") + ".tmp");
        var c = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        c.Open();
        Exec(c, "PRAGMA journal_mode=OFF");
        Exec(c, Schema);
        return c;
    }
    public static void Exec(SqliteConnection c, string sql, params (string, object)[] p)
    {
        using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Format v2: "QBMOBILE"(8) | version(1)=2 | the SQLite file, unencrypted.</summary>
    public static void WritePlain(string dbPath, string outPath)
    {
        var header = new byte[9];
        System.Text.Encoding.ASCII.GetBytes("QBMOBILE").CopyTo(header, 0); header[8] = 2;
        using var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write);
        fs.Write(header);
        using var src = new FileStream(dbPath, FileMode.Open, FileAccess.Read);
        src.CopyTo(fs);
    }

    public static void Wipe(string dbPath)
    {
        try { if (File.Exists(dbPath)) { var len = new FileInfo(dbPath).Length; File.WriteAllBytes(dbPath, new byte[len]); File.Delete(dbPath); } } catch { }
    }
}

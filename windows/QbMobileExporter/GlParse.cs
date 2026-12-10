using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Turns the General Ledger detail report QuickBooks returns into one balance per account. The GL is the only place the
/// exported file carries every posting, including the transaction types this qbXML version cannot query (transfers on
/// 11.0), so its closing balance is the figure that can stand next to QuickBooks' own reports.
/// Free of the database and of QuickBooks, so it can be tested on a real stored report.
/// </summary>
public static class GlParse
{
    public class Acc
    {
        public string Name = "";
        public double Opening; public double Closing; public double Debit; public double Credit;
        public int Rows; public bool HasOpening; public bool HasClosing;
    }

    /// <param name="rowsJson">Stored gl report rows: [[account,type,date,num,adj,name,memo,split,debit,credit,balance],...]</param>
    /// <summary>Blocks in the order QuickBooks printed them, which is the chart of accounts order.</summary>
    public static List<Acc> Ordered(string rowsJson, int nameCol = 0, int debitCol = 8, int creditCol = 9, int balanceCol = 10)
        => Parse(rowsJson, nameCol, debitCol, creditCol, balanceCol, out _);

    /// <summary>How many posting rows the ledger carries for each voucher type, keyed by the type as QuickBooks
    /// prints it ("Credit" for a vendor credit, "General Journal" for a journal entry). This is what lets the app say
    /// whether the file is missing a voucher type the ledger actually has, instead of warning about every type it
    /// might in theory be missing.</summary>
    public static List<(string type, int rows)> Types(string rowsJson, int typeCol = 1)
    {
        var order = new List<string>(); var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rowsJson)) return new List<(string, int)>();
        using var doc = JsonDocument.Parse(rowsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<(string, int)>();
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array) continue;
            var t = Cell(row, typeCol);
            if (t == "") continue;
            if (!counts.ContainsKey(t)) { counts[t] = 0; order.Add(t); }
            counts[t]++;
        }
        return order.Select(t => (t, counts[t])).ToList();
    }

    public static Dictionary<string, Acc> ByName(string rowsJson, int nameCol = 0, int debitCol = 8, int creditCol = 9, int balanceCol = 10)
    { Parse(rowsJson, nameCol, debitCol, creditCol, balanceCol, out var m); return m; }

    public static List<Acc> Parse(string rowsJson, int nameCol, int debitCol, int creditCol, int balanceCol, out Dictionary<string, Acc> byName)
    {
        var order = new List<Acc>();
        var map = new Dictionary<string, Acc>(StringComparer.Ordinal);
        byName = map;
        if (string.IsNullOrWhiteSpace(rowsJson)) return order;
        using var doc = JsonDocument.Parse(rowsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return order;
        Acc cur = null;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array) continue;
            var name = Cell(row, nameCol);
            var type = Cell(row, 1);
            var date = Cell(row, 2);
            var bal = Num(Cell(row, balanceCol));
            var dr = Num(Cell(row, debitCol));
            var cr = Num(Cell(row, creditCol));
            var nameOnly = name != "" && type == "" && date == "";
            if (nameOnly)
            {
                // A row that names something and carries an amount is a block total: QuickBooks prints one after every
                // account ("Total <account>", or the localised word for total), and it also prints a block for postings
                // that have no account at all. Totals are not accounts: their amounts are already counted row by row,
                // so only the closing balance is taken, and only when the total belongs to the block that is open.
                if (dr != 0 || cr != 0)
                {
                    if (cur != null && name != cur.Name && name.EndsWith(cur.Name, StringComparison.Ordinal))
                    {
                        cur.Closing = bal; cur.HasClosing = true;
                    }
                    cur = null;   // whatever follows starts a new block
                    continue;
                }
                // A total row that carries only a balance ("Total 12218 · <name>", with the localised word for total).
                // It closes the block that is open and is never an account of its own.
                if (cur != null && GlMatch.IsTotalName(name, cur.Name))
                {
                    cur.Closing = bal; cur.HasClosing = true;
                    cur = null;
                    continue;
                }
                if (!map.TryGetValue(name, out cur)) { cur = new Acc { Name = name }; map[name] = cur; order.Add(cur); }
                if (!cur.HasOpening) { cur.Opening = bal; cur.HasOpening = true; }
                cur.Closing = bal; cur.HasClosing = true;
                continue;
            }
            if (cur == null) continue;
            if (name == "" && type == "" && date == "") continue;   // separator or the report's own total
            cur.Rows++; cur.Debit += dr; cur.Credit += cr; cur.Closing = bal; cur.HasClosing = true;
            if (!cur.HasOpening) { cur.Opening = bal - (dr - cr); cur.HasOpening = true; }
        }
        return order;
    }

    static string Cell(JsonElement row, int i)
    {
        if (i < 0 || i >= row.GetArrayLength()) return "";
        var v = row[i];
        return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "").Trim() : "";
    }

    static double Num(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        s = s.Replace(",", "").Replace("\u00A0", "").Trim();
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0;
    }
    /// <summary>Per account block and per voucher type: the net the ledger carries (debit minus credit) and how many
    /// rows. Used only by the reconciliation, so a gap on an account can name the kind of voucher it came from instead
    /// of being inferred. Same block rules as Parse(): a row naming an account with no type and no date opens a block,
    /// and the total rows QuickBooks prints after every account are not accounts.</summary>
    public static Dictionary<string, Dictionary<string, (double net, int rows)>> ByAccountType(string rowsJson, int nameCol = 0, int debitCol = 8, int creditCol = 9)
    {
        var map = new Dictionary<string, Dictionary<string, (double net, int rows)>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rowsJson)) return map;
        using var doc = JsonDocument.Parse(rowsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return map;
        string cur = null;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array) continue;
            var name = Cell(row, nameCol);
            var type = Cell(row, 1);
            var date = Cell(row, 2);
            var dr = Num(Cell(row, debitCol));
            var cr = Num(Cell(row, creditCol));
            if (name != "" && type == "" && date == "")
            {
                if (dr != 0 || cr != 0) { cur = null; continue; }                        // a block total
                if (cur != null && GlMatch.IsTotalName(name, cur)) { cur = null; continue; }
                cur = name;
                continue;
            }
            if (cur == null || type == "") continue;
            if (!map.TryGetValue(cur, out var byType)) { byType = new Dictionary<string, (double, int)>(StringComparer.Ordinal); map[cur] = byType; }
            byType.TryGetValue(type, out var e);
            byType[type] = (e.net + dr - cr, e.rows + 1);
        }
        return map;
    }
}

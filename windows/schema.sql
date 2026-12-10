-- QBMOBILE v1 schema (SQLite). Same schema is written by the Windows exporter.
CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT);
CREATE TABLE accounts(id TEXT PRIMARY KEY, number TEXT, name TEXT, type TEXT, balance REAL, is_bank INTEGER DEFAULT 0);
CREATE TABLE customers(id TEXT PRIMARY KEY, name TEXT, phone TEXT, address TEXT, balance REAL);
CREATE TABLE vendors(id TEXT PRIMARY KEY, name TEXT, phone TEXT, address TEXT, balance REAL);
CREATE TABLE items(id TEXT PRIMARY KEY, name TEXT, type TEXT, price REAL, qty_on_hand REAL, income_id TEXT, income_name TEXT, expense_id TEXT, expense_name TEXT, asset_id TEXT, asset_name TEXT, vendor_id TEXT, vendor_name TEXT);
CREATE TABLE transactions(id TEXT PRIMARY KEY, date TEXT, type TEXT, ref_no TEXT, party_kind TEXT, party_id TEXT, party_name TEXT, memo TEXT, amount REAL, open_balance REAL, ar_ap_id TEXT, ar_ap_name TEXT, bank_id TEXT, bank_name TEXT);
CREATE TABLE txn_lines(txn_id TEXT, line_no INTEGER, account TEXT, description TEXT, debit REAL, credit REAL, side TEXT, amount REAL, account_id TEXT, account_name TEXT, item_id TEXT, item_name TEXT, item_account_id TEXT, item_account_name TEXT, counterpart INTEGER DEFAULT 0);
CREATE TABLE reports(key TEXT PRIMARY KEY, title TEXT, status TEXT, note TEXT, columns TEXT, rows TEXT);
CREATE INDEX ix_tx_date ON transactions(date);
CREATE INDEX ix_tx_party ON transactions(party_kind, party_id);
CREATE INDEX ix_ln_txn ON txn_lines(txn_id);

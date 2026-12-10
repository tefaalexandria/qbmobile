// Cross-platform check of the .QBMOBILE writer (no QuickBooks needed): writes a tiny file for the Python/Android decryptors.
using QbMobileExporter;
var c = QbmWriter.CreateDb(out var tmp);
QbmWriter.Exec(c, "INSERT INTO meta VALUES('company_name','اختبار C#')");
c.Close(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
QbmWriter.Encrypt(tmp, args[0], "كلمة-سر-123"); QbmWriter.Wipe(tmp);
Console.WriteLine(File.Exists(tmp) ? "TEMP LEFT BEHIND" : "temp wiped");

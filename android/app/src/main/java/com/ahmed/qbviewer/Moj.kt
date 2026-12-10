package com.ahmed.qbviewer

import java.nio.charset.Charset

/** Text that was written in Windows-1256 and read back as Latin-1 looks like a real name but is not one
 *  ("Çáí ÇáãÎÇÒä"). The app marks such a value instead of showing it as if it were proper Arabic, so a
 *  decoding fault can never hide behind a plausible-looking label. */
object Moj {
    private val cp1256: Charset? = try { Charset.forName("windows-1256") } catch (e: Throwable) { null }

    fun looks(s: String): Boolean {
        if (s.isEmpty()) return false
        var arabic = 0; var high = 0
        for (c in s) {
            when {
                c in '\u0600'..'\u06FF' -> arabic++
                c > '\u00FF' -> return false
                c in '\u0080'..'\u00FF' -> high++
            }
        }
        if (arabic > 0 || high < 2) return false
        val cs = cp1256 ?: return false
        val bytes = ByteArray(s.length) { i -> s[i].code.toByte() }
        return String(bytes, cs).count { it in '\u0600'..'\u06FF' } >= 2
    }

    fun mark(s: String): String = if (looks(s)) s + " ⚠" else s

    const val WARN = "⚠ النصوص العربية في هذا الملف مسجّلة بترميز قديم (QuickBooks أرسلها ANSI). أعد التصدير بالنسخة الجديدة."
}

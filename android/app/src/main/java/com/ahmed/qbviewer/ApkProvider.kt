package com.ahmed.qbviewer

import android.content.ContentProvider
import android.content.ContentValues
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import java.io.File

/**
 * Hands the downloaded update to Android's own installer. A plain file:// path is refused on modern Android, so the
 * file goes over this provider with a read grant on that one intent. Only files in this app's cache are served, and
 * the provider is not exported.
 */
class ApkProvider : ContentProvider() {
    override fun onCreate() = true

    private fun fileFor(u: Uri): File? {
        val name = u.lastPathSegment ?: return null
        if (name.contains('/') || name.contains("..") || !name.endsWith(".apk")) return null
        val f = File(context!!.cacheDir, name)
        return if (f.isFile) f else null
    }

    override fun openFile(u: Uri, mode: String): ParcelFileDescriptor? =
        fileFor(u)?.let { ParcelFileDescriptor.open(it, ParcelFileDescriptor.MODE_READ_ONLY) }

    override fun query(u: Uri, p: Array<out String>?, sel: String?, args: Array<out String>?, sort: String?): Cursor? {
        val f = fileFor(u) ?: return null
        val c = MatrixCursor(arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE))
        c.addRow(arrayOf<Any>(f.name, f.length()))
        return c
    }

    override fun getType(u: Uri) = "application/vnd.android.package-archive"
    override fun insert(u: Uri, v: ContentValues?): Uri? = null
    override fun delete(u: Uri, s: String?, a: Array<out String>?) = 0
    override fun update(u: Uri, v: ContentValues?, s: String?, a: Array<out String>?) = 0
}

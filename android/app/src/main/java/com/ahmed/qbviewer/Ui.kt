package com.ahmed.qbviewer

import android.content.Context
import android.graphics.*
import android.graphics.drawable.GradientDrawable
import android.view.*
import android.widget.*
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.util.Locale

object C {
    const val GREEN = 0xFF0B5D4B.toInt(); const val GREEN_L = 0xFFE4F1EE.toInt(); const val BG = 0xFFF4F6F5.toInt()
    const val TEXT = 0xFF1C2B27.toInt(); const val MUTED = 0xFF6B7A76.toInt(); const val RED = 0xFFB3261E.toInt(); const val BLUE = 0xFF1E5AA8.toInt(); const val ORANGE = 0xFFC76A00.toInt()
    // QuickBooks' own chrome, the same values the Windows exporter uses: the slate-teal header, the toolbar band,
    // the light title ground, the status strip and the two text tones.
    const val QB_RAIL = 0xFF558996.toInt(); const val QB_RAIL_D = 0xFF4E8693.toInt(); const val QB_BAND = 0xFFACCAD2.toInt()
    const val QB_TITLE = 0xFFECF5FA.toInt(); const val QB_STATUS = 0xFFD7E2E4.toInt(); const val QB_LINE = 0xFFCFDFE6.toInt()
    const val QB_INK = 0xFF1A2A30.toInt(); const val QB_MUTED = 0xFF4A6068.toInt(); const val QB_TEAL = 0xFF2E6572.toInt()
}
private val fmt = DecimalFormat("#,##0.00", DecimalFormatSymbols(Locale.US))
fun money(v: Double) = fmt.format(if (Math.abs(v) < 0.005) 0.0 else v)

class Ui(val ctx: Context) {
    val d = ctx.resources.displayMetrics.density
    fun dp(x: Int) = (x * d).toInt()
    fun bg(color: Int, radius: Int = 12, stroke: Int = 0) = GradientDrawable().apply { setColor(color); cornerRadius = radius * d; if (stroke != 0) setStroke(dp(1), stroke) }

    fun text(s: String, size: Float = 15f, color: Int = C.TEXT, bold: Boolean = false, center: Boolean = false) = TextView(ctx).apply {
        text = Moj.mark(s); textSize = size; setTextColor(color); if (bold) setTypeface(typeface, Typeface.BOLD)
        textAlignment = if (center) View.TEXT_ALIGNMENT_CENTER else View.TEXT_ALIGNMENT_VIEW_START
    }
    fun col(vararg v: View) = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL; v.forEach { addView(it) } }
    fun row(vararg v: View) = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; v.forEach { addView(it) } }
    fun lp(w: Int = -1, h: Int = -2, weight: Float = 0f, m: IntArray = intArrayOf(0, 0, 0, 0)) =
        LinearLayout.LayoutParams(w, h, weight).apply { setMargins(dp(m[0]), dp(m[1]), dp(m[2]), dp(m[3])) }
    fun card(inner: View, pad: Int = 14): View = FrameLayout(ctx).apply { background = bg(Color.WHITE, 14, 0xFFE3E8E6.toInt()); setPadding(dp(pad), dp(pad), dp(pad), dp(pad)); addView(inner); elevation = dp(1).toFloat() }
    fun button(s: String, primary: Boolean = true, onClick: () -> Unit) = Button(ctx).apply {
        text = s; isAllCaps = false; textSize = 16f; setTextColor(if (primary) Color.WHITE else C.GREEN)
        background = bg(if (primary) C.GREEN else Color.WHITE, 12, C.GREEN); setOnClickListener { onClick() }
    }
    fun chip(s: String, selected: Boolean, onClick: () -> Unit) = TextView(ctx).apply {
        text = s; textSize = 13f; setPadding(dp(14), dp(7), dp(14), dp(7)); setTextColor(if (selected) Color.WHITE else C.GREEN)
        background = bg(if (selected) C.GREEN else Color.WHITE, 20, C.GREEN); setOnClickListener { onClick() }
    }
    fun search(hint: String, onChange: (String) -> Unit) = EditText(ctx).apply {
        this.hint = hint; textSize = 15f; setSingleLine(); background = bg(Color.WHITE, 12, 0xFFD5DCDA.toInt()); setPadding(dp(14), dp(10), dp(14), dp(10))
        textAlignment = View.TEXT_ALIGNMENT_VIEW_START
        addTextChangedListener(object : android.text.TextWatcher {
            override fun afterTextChanged(s: android.text.Editable?) { onChange(s.toString().trim()) }
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
        })
    }
    fun divider() = View(ctx).apply { setBackgroundColor(0xFFE6EAE9.toInt()); layoutParams = lp(-1, 1) }
}

/** One month's net profit as a bar on a fixed centre line: profit to the right in green, a loss to the left in red,
 *  scaled to the largest absolute figure in the shown range so one big month cannot flatten the rest. */
class NetBar(ctx: Context, private val v: Double, private val maxAbs: Double) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG); private val d = ctx.resources.displayMetrics.density
    override fun onDraw(c: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val mid = w / 2f; val half = mid - 1 * d
        p.color = 0xFFCFD8D5.toInt(); c.drawRect(mid - 0.5f * d, 1 * d, mid + 0.5f * d, h - 1 * d, p)
        if (Math.abs(v) < 0.004 || maxAbs <= 0.0) return
        val len = (half * (Math.abs(v) / maxAbs)).toFloat().coerceAtLeast(1.5f * d)
        p.color = if (v < 0) C.RED else C.GREEN
        if (v > 0) c.drawRect(mid, 2 * d, mid + len, h - 2 * d, p) else c.drawRect(mid - len, 2 * d, mid, h - 2 * d, p)
    }
}

/** Bar chart (sales vs costs) drawn with Canvas. */
class BarChart(ctx: Context, private val data: List<Triple<String, Double, Double>>) : View(ctx) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG); private val d = ctx.resources.displayMetrics.density
    override fun onDraw(c: Canvas) {
        if (data.isEmpty()) return
        val w = width.toFloat(); val h = height.toFloat(); val bottom = h - 22 * d; val top = 8 * d
        val max = data.maxOf { maxOf(it.second, it.third) }.coerceAtLeast(1.0)
        val n = data.size; val slot = w / n
        p.textSize = 10 * d; p.textAlign = Paint.Align.CENTER
        // RTL: first month on the right
        data.forEachIndexed { i, t ->
            val cx = w - slot * (i + 0.5f); val bw = slot * 0.3f
            p.color = C.GREEN; c.drawRect(cx - bw, (bottom - (bottom - top) * (t.second / max)).toFloat(), cx, bottom, p)
            p.color = C.ORANGE; c.drawRect(cx, (bottom - (bottom - top) * (t.third / max)).toFloat(), cx + bw, bottom, p)
            p.color = C.MUTED; c.drawText(t.first.substring(5), cx, h - 6 * d, p)
        }
    }
}

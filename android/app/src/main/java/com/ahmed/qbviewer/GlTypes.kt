package com.ahmed.qbviewer

/**
 * The names QuickBooks prints in the Type column of its General Ledger, and the transaction type this file stores
 * them under. Two of them are not the same word: QuickBooks calls a vendor credit "Credit" and a journal entry
 * "General Journal". A ledger type with no entry here is reported as it stands, never guessed.
 */
object GlTypes {
    private val toExport = mapOf(
        "invoice" to "Invoice", "payment" to "Payment", "check" to "Check", "bill" to "Bill",
        "general journal" to "JournalEntry", "journal" to "JournalEntry", "deposit" to "Deposit",
        "credit memo" to "CreditMemo", "sales receipt" to "SalesReceipt", "credit" to "VendorCredit",
        "bill credit" to "VendorCredit", "vendor credit" to "VendorCredit", "bill pmt -check" to "BillPayment",
        "bill payment (check)" to "BillPayment", "credit card charge" to "CreditCardCharge",
        "credit card credit" to "CreditCardCredit", "inventory adjust" to "InventoryAdjustment",
        "refund receipt" to "RefundReceipt", "transfer" to "Transfer", "sales tax payment" to "SalesTaxPayment",
        "paycheck" to "Paycheck", "purchase order" to "PurchaseOrder", "estimate" to "Estimate"
    )
    private val arabic = mapOf(
        "invoice" to "فواتير مبيعات", "payment" to "سندات قبض", "check" to "شيكات", "bill" to "فواتير مشتريات",
        "general journal" to "قيود يومية", "journal" to "قيود يومية", "deposit" to "إيداعات",
        "credit memo" to "إشعارات دائنة للعملاء", "sales receipt" to "سندات بيع نقدي", "credit" to "إشعارات دائنة للموردين",
        "inventory adjust" to "تسويات مخزون", "transfer" to "تحويلات بين حسابات", "credit card charge" to "مصروفات بطاقات",
        "credit card credit" to "إشعارات دائنة بطاقات", "refund receipt" to "إشعارات استرداد", "paycheck" to "مرتبات"
    )

    fun exportType(glType: String): String? = toExport[glType.trim().lowercase()]
    fun ar(glType: String): String = arabic[glType.trim().lowercase()] ?: glType
}

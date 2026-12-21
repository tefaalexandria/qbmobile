package com.ahmed.qbviewer

import android.content.Context

/**
 * The first-launch consent screen and the privacy policy, in the three languages the AppGallery review reads:
 * Arabic (the app's own language), Simplified Chinese and English.
 *
 * The app does nothing before Agree: it does not read the last file, does not open the picked file, writes no
 * settings and touches no network. Everything starts from [MainActivity.startApp], which only runs after the
 * answer is recorded here.
 */
object Consent {
    private const val FILE = "consent"
    private const val KEY = "accepted"
    const val AR = 0
    const val ZH = 1
    const val EN = 2

    fun accepted(ctx: Context): Boolean =
        ctx.getSharedPreferences(FILE, Context.MODE_PRIVATE).getBoolean(KEY, false)

    fun accept(ctx: Context) {
        ctx.getSharedPreferences(FILE, Context.MODE_PRIVATE).edit().putBoolean(KEY, true).apply()
    }

    /** Withdrawing is done by clearing the app's data in Android settings; this only makes the app honour it. */
    fun revoke(ctx: Context) {
        ctx.getSharedPreferences(FILE, Context.MODE_PRIVATE).edit().remove(KEY).apply()
    }

    /** The consent screen's own words. The two answer buttons stay bilingual in every language, so the Arabic
     *  reader and the Chinese reviewer both see the words they are looking for. */
    data class Words(
        val title: String,
        val intro: String,
        val bullets: List<String>,
        val consentLine: String,
        val policyLink: String,
        val agree: String,
        val disagree: String,
        val disagreeNote: String
    )

    const val AGREE = "أوافق · 同意"
    const val DISAGREE = "لا أوافق · 不同意"

    fun words(lang: Int): Words = when (lang) {
        ZH -> Words(
            title = "使用前请阅读",
            intro = "QB MOBILE 是一款免费的阿拉伯语应用，用于打开导出的 QuickBooks 公司文件（.TEFA / .QBMOBILE），以只读方式显示，完全离线运行。",
            bullets = listOf(
                "应用只读取您自己选择的文件，并在本机显示。不上传、不发送、不共享任何数据。",
                "没有账号、没有服务器、没有广告、没有跟踪，不收集任何类型的数据。",
                "仅在您点击“检查更新”按钮时使用互联网，其余所有界面完全离线。",
                "权限只有两项：互联网（检查更新）和安装未知应用（安装您确认的更新）。"
            ),
            consentLine = "点击“同意”表示您已阅读并同意下方的隐私政策。",
            policyLink = "阅读完整隐私政策（中文 / العربية / English）",
            agree = AGREE,
            disagree = DISAGREE,
            disagreeNote = "如不同意，应用将关闭。您可以随时在 Android 设置中清除应用数据来撤回同意。"
        )
        EN -> Words(
            title = "Before you start",
            intro = "QB MOBILE is a free Arabic app that opens an exported QuickBooks company file (.TEFA / .QBMOBILE) and shows it read-only, fully offline.",
            bullets = listOf(
                "The app reads only the file you choose and shows it on this device. Nothing is uploaded, sent or shared.",
                "No account, no server, no ads, no tracking, and no data of any kind is collected.",
                "The internet is used only by the \"Check for update\" button, and only when you press it.",
                "Two permissions only: internet (update check) and install unknown apps (to install an update you confirm)."
            ),
            consentLine = "Tapping Agree means you have read and accept the privacy policy below.",
            policyLink = "Read the full privacy policy (English / العربية / 中文)",
            agree = AGREE,
            disagree = DISAGREE,
            disagreeNote = "If you disagree the app closes. You can withdraw your consent at any time by clearing the app's data in Android settings."
        )
        else -> Words(
            title = "قبل ما تبدأ",
            intro = "QB MOBILE تطبيق عربي مجاني بيفتح ملف شركة كويك بوكس المصدّر (.TEFA / .QBMOBILE) وبيعرضه قراءة بس، على جهازك ومن غير إنترنت.",
            bullets = listOf(
                "التطبيق بيقرا الملف اللي انت بتختاره بس وبيعرضه على جهازك. مفيش رفع ولا إرسال ولا مشاركة لأي بيانات.",
                "مفيش حساب ولا سيرفر ولا إعلانات ولا تتبع، ومبيجمعش أي بيانات من أي نوع.",
                "الإنترنت بيتستخدم في زرار «ابحث عن تحديث» بس، ولما تدوس عليه بس.",
                "الصلاحيات صلاحيتين بس: الإنترنت (فحص التحديث) وتثبيت التطبيقات (لتثبيت تحديث انت بتأكده)."
            ),
            consentLine = "بالضغط على «أوافق» انت بتقر إنك قريت سياسة الخصوصية اللي تحت وموافق عليها.",
            policyLink = "اقرا سياسة الخصوصية كاملة (العربية / 中文 / English)",
            agree = AGREE,
            disagree = DISAGREE,
            disagreeNote = "لو مش موافق، التطبيق هيقفل. وتقدر تسحب موافقتك في أي وقت بمسح بيانات التطبيق من إعدادات أندرويد."
        )
    }

    /** One heading and its paragraphs. */
    data class Section(val heading: String, val body: String)

    /** The policy itself. The version line is filled from the installed build so it never goes stale. */
    fun policy(lang: Int, version: String): List<Section> = when (lang) {
        ZH -> listOf(
            Section("1. 关于本应用", "QB MOBILE 是一款免费、开源的阿拉伯语 Android 应用，用于打开导出的 QuickBooks 公司文件（.TEFA / .QBMOBILE），以只读、离线方式显示报表、余额和往来明细。适用版本 $version。源代码：https://github.com/tefaalexandria/qbmobile\n\n名称说明：名称中的「QB」是 QuickBooks 的缩写（不是 QNB，也不是 QIB）。本应用是由个人开发者开发的独立工具，与任何银行或金融机构没有任何关系，也不代表任何银行或金融机构。"),
            Section("2. 您的公司数据", "应用只读取您在设备上选择的文件，并在本机显示。该文件包含您的 QuickBooks 公司数据（科目、客户、供应商、商品、交易和报表）。应用没有账号，也没有自己的服务器；不会上传、存储、发送或共享您的公司数据。通过本应用，您的数据不会离开您的设备。\n\n注意：.TEFA 文件本身未加密，任何获得该文件副本的人都可以打开它。请勿将文件发送给不应看到公司账目的人。"),
            Section("3. 更新检查", "应用使用互联网的唯一场合是“关于”页面上的“检查更新”按钮。您点击后，应用会读取已发布的版本信息（版本号、下载链接和 SHA-256 指纹）；如有新版本，则下载 APK，并在您确认后由 Android 安装。应用不会从您的设备发送任何信息，也不会在后台自动运行。"),
            Section("4. 统计与广告", "本应用没有统计分析、没有跟踪、没有广告，也不收集任何类型的数据，不集成任何第三方广告或统计 SDK。"),
            Section("5. 权限", "互联网（INTERNET）：仅用于“检查更新”按钮，且仅在您点击时使用。\n安装未知应用（REQUEST_INSTALL_PACKAGES）：用于让 Android 显示系统安装程序来安装已下载的更新；每次安装仍需您确认。\n应用不请求存储、位置、相机、通讯录、电话或短信权限。"),
            Section("6. 数据共享与第三方", "应用不向任何第三方提供、出售或转让数据。应用没有服务器，也不会把您的文件或任何使用信息发送到任何地方。"),
            Section("7. 儿童", "应用不面向儿童，也不收集任何人的个人信息。"),
            Section("8. 撤回同意与删除", "您可以在 Android 系统设置中清除本应用的数据，撤回同意；清除后再次打开应用会重新显示本同意页面。应用不保存您的文件副本，卸载应用即删除应用内的全部数据。"),
            Section("9. 政策变更", "如本政策发生变化，新版本会在应用内公布更新后的政策，并显示在“关于”页面的“隐私政策”中。"),
            Section("10. 联系方式", "邮箱：ebnalex@gmail.com\n开发者：AHMED TAWFIK HASSAN IBRAHIM SOLIMAN（艾哈迈德·陶菲克·哈桑·易卜拉欣·苏莱曼），埃及亚历山大")
        )
        EN -> listOf(
            Section("1. About this app", "QB MOBILE is a free, open-source Arabic Android app that opens an exported QuickBooks company file (.TEFA / .QBMOBILE) and shows its reports, balances and movements, read-only and offline. Applies to version $version. Source code: https://github.com/tefaalexandria/qbmobile\n\nAbout the name: the \"QB\" in QB MOBILE stands for QuickBooks. It is not QNB and not QIB. The app is an independent tool made by an individual developer; it is not connected to, endorsed by or representing any bank or financial institution."),
            Section("2. Your company data", "The app reads the file you choose on your device and displays it locally. The file holds your QuickBooks company data (accounts, customers, vendors, items, transactions and reports). The app has no account and no server of its own. It does not upload, store, send or share your company data anywhere. Your data never leaves your device through this app.\n\nImportant: the .TEFA file itself is not encrypted, so anyone who receives a copy of the file can open it. Do not send the file to anyone who should not see the company's accounts."),
            Section("3. Update check", "The only use of the internet is the \"Check for update\" button on the About screen. When you press it, the app reads a published version file (version number, download link and SHA-256 fingerprint) and, if a newer version exists, downloads the APK and lets Android install it after your confirmation. Nothing is sent from your device, and nothing runs in the background."),
            Section("4. Analytics and ads", "The app has no analytics, no tracking and no ads, and it collects no data of any kind. No third-party advertising or analytics SDK is included."),
            Section("5. Permissions", "Internet: used only by the update-check button, and only when you press it.\nRequest install packages: lets Android show its own installer for a downloaded update; you still confirm every install.\nThe app does not ask for storage, location, camera, contacts, phone or SMS permissions."),
            Section("6. Sharing and third parties", "No data is given, sold or transferred to any third party. The app has no server and sends your file or any usage information nowhere."),
            Section("7. Children", "The app is not directed at children and collects no personal information from anyone."),
            Section("8. Withdrawing consent and deletion", "You can withdraw your consent by clearing the app's data in Android settings; the next launch shows this consent screen again. The app keeps no copy of your file, and uninstalling it deletes everything the app stored."),
            Section("9. Changes", "If this policy changes, the updated policy is published inside the new version of the app and shown under Privacy policy on the About screen."),
            Section("10. Contact", "Email: ebnalex@gmail.com\nDeveloper (registered AppGallery developer name): AHMED TAWFIK HASSAN IBRAHIM SOLIMAN, Alexandria, Egypt")
        )
        else -> listOf(
            Section("١. عن التطبيق", "QB MOBILE تطبيق أندرويد عربي مجاني ومفتوح المصدر بيفتح ملف شركة كويك بوكس المصدّر (.TEFA / .QBMOBILE) وبيعرض التقارير والأرصدة والحركات، قراءة بس وأوفلاين. ينطبق على الإصدار $version. الكود: https://github.com/tefaalexandria/qbmobile\n\nعن الاسم: حرفَي «QB» في اسم QB MOBILE اختصار QuickBooks، ومش اختصار QNB ولا QIB. التطبيق أداة مستقلة عملها مطوّر واحد، ومش تابع لأي بنك أو مؤسسة مالية ولا بيمثلها."),
            Section("٢. بيانات شركتك", "التطبيق بيقرأ الملف اللي بتختاره على جهازك وبيعرضه محليًا. الملف فيه بيانات شركة كويك بوكس (الحسابات والعملاء والموردين والأصناف والحركات والتقارير). التطبيق مفيهوش حساب ومفيهوش سيرفر تابع له، ومبيرفعش ولا بيخزّن ولا بيبعت ولا بيشارك بيانات شركتك في أي حتة. بياناتك مبتخرجش من جهازك عن طريق التطبيق.\n\nمهم: ملف .TEFA نفسه مش مشفّر، فأي حد ياخد نسخة منه يقدر يفتحه. متبعتش الملف لحد مش المفروض يشوف حسابات العميل."),
            Section("٣. فحص التحديث", "الاستخدام الوحيد للإنترنت هو زرار «ابحث عن تحديث» في شاشة «عن التطبيق». لما تدوس عليه، التطبيق بيقرأ ملف إصدار منشور (رقم الإصدار ولينك التنزيل وبصمة SHA-256)، ولو فيه نسخة أحدث بينزّل الـ APK وبيخلي أندرويد يسطّبها بعد موافقتك. مفيش أي حاجة بتتبعت من الجهاز، ومفيش أي حاجة بتشتغل لوحدها في الخلفية."),
            Section("٤. الإحصاءات والإعلانات", "التطبيق مفيهوش إحصاءات ولا تتبع ولا إعلانات، ومبيجمعش أي بيانات من أي نوع، ومفيهوش أي SDK تابع لجهة خارجية للإعلانات أو الإحصاءات."),
            Section("٥. الصلاحيات", "الإنترنت: بيستخدمه زرار فحص التحديث بس، ولما تدوس عليه بس.\nتثبيت الحزم: بيخلي أندرويد يعرض المثبّت بتاعه للتحديث اللي نزلته، وانت لسه بتأكد كل تثبيت.\nالتطبيق مش بيطلب صلاحية التخزين ولا الموقع ولا الكاميرا ولا جهات الاتصال ولا التليفون ولا الرسائل."),
            Section("٦. المشاركة والأطراف التانية", "مفيش أي بيانات بتتدي أو بتتباع أو بتتنقل لأي طرف تالت. التطبيق مفيهوش سيرفر ومبيبعتش ملفك ولا أي معلومة عن الاستخدام لأي حتة."),
            Section("٧. الأطفال", "التطبيق مش موجّه للأطفال ومبيجمعش أي بيانات شخصية من أي حد."),
            Section("٨. سحب الموافقة والحذف", "تقدر تسحب موافقتك بمسح بيانات التطبيق من إعدادات أندرويد، وأول ما تفتحه تاني شاشة الموافقة هتظهر من جديد. التطبيق مش بيحتفظ بنسخة من ملفك، ومسح التطبيق بيمسح كل حاجة خزّنها."),
            Section("٩. تغيير السياسة", "لو السياسة اتغيرت، النسخة المحدّثة بتتنشر جوّه الإصدار الجديد وبتظهر تحت «سياسة الخصوصية» في شاشة «عن التطبيق»."),
            Section("١٠. التواصل", "الإيميل: ebnalex@gmail.com\nالمطوّر (الاسم المسجل في AppGallery): AHMED TAWFIK HASSAN IBRAHIM SOLIMAN — المحاسب القانوني أحمد توفيق، الإسكندرية، مصر")
        )
    }

    fun languageName(lang: Int): String = when (lang) { ZH -> "中文"; EN -> "English"; else -> "العربية" }
}

# طبقة الأتمتة وتكامل الذكاء الاصطناعي (Masrofi / ExpenseApp Automation)

تضيف هذه الطبقة واجهة أتمتة محلية وآمنة تتيح لوكلاء الذكاء الاصطناعي المتوافقين مع **MCP (Model Context Protocol)** عبر `stdio` أو **Streamable HTTP**، وكذلك أي عميل يدعم **REST / OpenAPI** (مثل Gemini وClaude وChatGPT Custom Actions وسكربتات PowerShell) التفاعل مع بيانات وعمليات تطبيق **مصروفي (ExpenseApp)** على **Windows وAndroid**، مع الحفاظ التام على جدولي قاعدة البيانات الأصليين (`TreeItem` و`DetailItem`).

---

## 1. المعمارية

```text
أي عميل ذكاء اصطناعي (MCP stdio / MCP Streamable HTTP / REST OpenAPI)     PowerShell
         │                                     │                                │
         ▼                                     ▼                                ▼
  ExpenseApp.Mcp                    ExpenseApp.Api / الخادم المدمج        ExpenseApp.Cli
  (stdio JSON-RPC)               (Windows & Android أثناء فتح التطبيق)    (masrofi-cli --json)
         │                         /mcp • /api/v1/* • /openapi.json              │
         └─────────────────────────────────────┬────────────────────────────────┘
                                               ▼
                                     ExpenseApp.Automation
    (CommandRegistry + CommandValidator + PermissionManager + IdempotencyStore + AuditLogger)
                                               ▼
                      الكلاسات الحالية في ExpenseApp (دون تكرار المنطق المالي)
            AmountHelper • CategoryLogic • ExpenseEditorLogic • ExpenseDeletionLogic
            ExpenseSummaryLogic • SqliteBackupManager • SchemaComparer • DBContext
                                               ▼
                  SQLite: ExpenseDB.db (مخطط أصلي غير معدَّل) + ExpenseAutomation.db (منفصل)
```

### قرارات التصميم الأساسية
- **عدم تعديل المخطط الأصلي:** تبقى جداول `ExpenseDB.db` مقتصرة على `TreeItem` و`DetailItem` والترحيلات الأربعة الحالية (`20261215000001` حتى `20261217000004`)، ويبقى `SchemaComparer.RequiredAppTables` كما هو.
- **قاعدة بيانات أتمتة منفصلة:** يُخزَّن سجل التدقيق (`AutomationAuditLog`) ومفاتيح منع التكرار (`AutomationIdempotency`) في ملف منفصل هو `ExpenseAutomation.db`.
- **دقة الحسابات المالية:** جميع الحسابات والمجاميع والمقارنات والمتبقي من الميزانية تُحسب داخل `ExpenseSummaryLogic` و`AmountHelper` بدقة `decimal`.
- **خادم HTTP/MCP مدمج بدون الاعتماد على ASP.NET:** يعتمد `EmbeddedAutomationServer` على `TcpListener` مباشرةً، لذلك يعمل بنفس الشيفرة في `ExpenseApp.Api` وفي تطبيق MAUI على **Windows وAndroid**.
- **تحديث تلقائي للواجهة:** عند أي إضافة/تعديل/حذف أو استعادة عبر الخادم المدمج، يطلق `LocalAutomationBridge.DataChanged` لإعادة تحديث `HomePage` فوراً على خيط الواجهة، كما يصدر التطبيق ملف `automation-settings.json` غير حساس عند الإقلاع أو حفظ الإعدادات.
- **حماية تعدد العمليات:** لا تستدعي العمليات الخارجية `DatabaseInitializer.ClearAbandonedMigrationLock` على قاعدة البيانات الحية؛ وتستخدم بدلاً من ذلك `busy_timeout` وبوابة صيانة `SemaphoreSlim` مع ملف قفل مشترك بين العمليات (`.masrofi_automation_*.lock`) وفتح القاعدة بوضع `ReadOnly` لعمليات القراءة.

---

## 2. المشاريع

| المشروع | النوع | الوظيفة |
|---|---|---|
| `ExpenseApp.Automation` | مكتبة `net10.0` | محرك الأوامر المركزي + MCP (`stdio`/HTTP) + `EmbeddedAutomationServer` + OpenAPI + المصادقة ومحدد المعدل |
| `ExpenseApp.Mcp` | تطبيق `net10.0` | خادم **MCP** عبر `stdio` (JSON-RPC 2.0) |
| `ExpenseApp.Api` | تطبيق `net10.0` | خادم **REST + OpenAPI 3.0.3 + MCP Streamable HTTP** مستقل |
| `ExpenseApp.Cli` | تطبيق `net10.0` (`masrofi-cli`) | أداة سطر أوامر خفيفة تدعم `--json` لـ PowerShell والسكربتات |
| `ExpenseApp` (Windows & Android) | تطبيق MAUI | يتضمن `LocalAutomationBridge` وبطاقة **الأتمتة والذكاء الاصطناعي (MCP / API)** في `SettingPage` (معطّلة افتراضياً) |
| `ExpenseApp.Automation.Tests` | اختبارات xUnit `net10.0` | اختبارات وحدة وتكامل شاملة للأوامر و`ExpenseApp.Mcp` و`masrofi-cli` و`EmbeddedAutomationServer` |

---

## 3. الصلاحيات والأمان

| النطاق | الصلاحيات المسموح بها |
|---|---|
| `ReadOnly` *(الافتراضي)* | القراءة والاستعلامات والملخصات وفحص حالة القاعدة والإعدادات فقط |
| `ReadWrite` | كل ما في `ReadOnly` + إنشاء/تعديل المصروفات والتصنيفات + إنشاء نسخة احتياطية |
| `Destructive` | كل ما في `ReadWrite` + حذف مصروف أو تصنيف أو استعادة نسخة احتياطية (**بشرط تمرير `confirm: true` صراحةً**) |

### ضوابط الأمان
- **تحديد الصلاحية:**
  - لخادم MCP عبر متغير البيئة: `MASROFI_MCP_SCOPE` (القيمة الافتراضية `ReadOnly`، وأي قيمة غير صالحة تعود تلقائياً إلى `ReadOnly`).
  - لأداة CLI عبر `--scope` أو متغير البيئة `MASROFI_CLI_SCOPE` (الافتراضي `ReadOnly`).
- **التأكيد الصريح:** العمليات المدمرة (`expense.delete`, `category.delete`, `backup.restore`) ترفض التنفيذ ما لم يُمرَّر `confirm: true`.
- **عزل المسارات الاحتياطية:** في `ExpenseApp.Mcp` يتم تفعيل `AllowExternalBackupPaths = false` دائماً، فلا يُقبل في `restore_backup` إلا اسم ملف `.db` بسيط داخل مجلد النسخ الاحتياطية المخصص مع منع `..` وفواصل المسارات.
- **منع تسريب التفاصيل الداخلية:** يمر أي خطأ عبر `ErrorSanitizer` لإزالة مسارات الملفات الكاملة ونصوص الاتصال وبادئات SQLite وتتبعات المكدس قبل إرجاعه للعميل أو تسجيله.
- **عدم قراءة `Preferences` مباشرةً:** لا يمكن للعمليات الخارجية قراءة `Microsoft.Maui.Storage.Preferences`؛ لذلك يتوفر جسر اختياري غير حساس بصيغة JSON (`automation-settings.json`) يقرأ فقط إعدادات العرض مثل:
  ```json
  {
    "monthlyBudget": "50000",
    "currency": "د.ج",
    "culture": "ar-DZ",
    "language": "ar",
    "mode": "Dark",
    "name": "ExpenseApp"
  }
  ```

---

## 4. الأوامر وأدوات MCP ومخططات JSON

### قائمة أوامر `ExpenseApp.Automation` وأدوات `ExpenseApp.Mcp`

| الأمر (`Automation`) | أداة MCP | الصلاحية | تأكيد | الوصف |
|---|---|---|---|---|
| `expense.list_by_day` | `get_day_expenses` | `ReadOnly` | لا | مصروفات يوم محدد وإجماليه |
| `expense.search` | `search_expenses` | `ReadOnly` | لا | البحث الشامل بين تاريخين |
| `expense.get` | `get_expense` | `ReadOnly` | لا | جلب مصروف واحد بالمعرّف |
| `expense.create` | `add_expense` | `ReadWrite` | لا | إضافة مصروف جديد (يدعم `idempotencyKey`) |
| `expense.update` | `update_expense` | `ReadWrite` | لا | تعديل مصروف مع الحفاظ على التاريخ الأصلي |
| `expense.delete` | `delete_expense` | `Destructive` | نعم | حذف مصروف |
| `category.list` | `list_categories` | `ReadOnly` | لا | قائمة التصنيفات مع عدد المصروفات المرتبطة |
| `category.create` | `create_category` | `ReadWrite` | لا | إنشاء تصنيف جديد (حد أقصى 20 حرفاً، فريد) |
| `category.update` | `update_category` | `ReadWrite` | لا | تعديل تصنيف |
| `category.delete` | `delete_category` | `Destructive` | نعم | حذف تصنيف غير مرتبط بمصروفات فقط |
| `summary.day` | `get_financial_summary` (`period="day"`) | `ReadOnly` | لا | إجمالي يوم محدد |
| `summary.month` | `get_financial_summary` (`period="month"`) | `ReadOnly` | لا | إجمالي شهر والمتبقي من الميزانية إن توفرت |
| `summary.year` | `get_yearly_breakdown` / `get_financial_summary` (`period="year"`) | `ReadOnly` | لا | إجمالي السنة والتوزيع الشهري وحسب التصنيف |
| `summary.compare_periods` | `compare_periods` | `ReadOnly` | لا | مقارنة إجماليات وتصنيفات فترتين |
| `summary.available_years` | `get_available_years` | `ReadOnly` | لا | السنوات المتوفرة في البيانات |
| `database.status` | `get_database_status` | `ReadOnly` | لا | حالة القاعدة والإصدار وسلامة SQLite دون كشف المسار |
| `backup.create` | `create_backup` | `ReadWrite` | لا | إنشاء نسخة احتياطية متسقة ومحقَّق منها |
| `backup.restore` | `restore_backup` | `Destructive` | نعم | استعادة نسخة مع الاحتفاظ بنسخة الأمان التلقائية |
| `app.status` | `get_app_status` | `ReadOnly` | لا | إصدار التطبيق وحالة القاعدة والنطاق الحالي |
| `app.settings` | `get_app_settings` | `ReadOnly` | لا | قراءة إعدادات العرض من ملف الجسر إن وُجد |

### هيكل الاستجابة الموحد (`ExecutionResult`)
```json
{
  "success": true,
  "command": "summary.month",
  "data": {
    "year": 2026,
    "month": 12,
    "total": 1245.50,
    "count": 14,
    "monthlyBudget": 5000,
    "remaining": 3754.50,
    "currency": "د.ج"
  },
  "replayed": false,
  "timestampUtc": "2026-12-31T19:00:00Z"
}
```

### أمثلة مخططات المدخلات (JSON)
- `add_expense` / `expense.create`:
  ```json
  {
    "parentId": 1,
    "amount": "125.50",
    "note": "غداء عمل",
    "date": "2026-12-31",
    "idempotencyKey": "req-20261231-001"
  }
  ```
- `compare_periods` / `summary.compare_periods`:
  ```json
  {
    "periodAStart": "2026-11-01",
    "periodAEnd": "2026-11-30",
    "periodBStart": "2026-12-01",
    "periodBEnd": "2026-12-31"
  }
  ```
- `delete_expense` / `expense.delete`:
  ```json
  {
    "id": 15,
    "confirm": true
  }
  ```

---

## 5. ربط عملاء الذكاء الاصطناعي (`ExpenseApp.Mcp`)

### بناء الخادم
```powershell
dotnet build .\ExpenseApp.Mcp\ExpenseApp.Mcp.csproj -c Release
```

### متغيرات البيئة المدعومة
| المتغير | الوصف |
|---|---|
| `MASROFI_MCP_SCOPE` | `ReadOnly` (الافتراضي)، `ReadWrite`، أو `Destructive` |
| `MASROFI_DB_PATH` | مسار مخصص لملف `ExpenseDB.db` (اختياري) |
| `MASROFI_AUTOMATION_DB_PATH` | مسار مخصص لملف `ExpenseAutomation.db` (اختياري) |
| `MASROFI_BACKUP_DIR` | مجلد مخصص للنسخ الاحتياطية (اختياري) |
| `MASROFI_SETTINGS_PATH` | مسار ملف جسر الإعدادات `automation-settings.json` (اختياري) |

### مثال إعداد عميل MCP (Gemini CLI / Claude Desktop / أي عميل متوافق)
```json
{
  "mcpServers": {
    "masrofi": {
      "command": "dotnet",
      "args": [
        "D:/Projectes/ExpenseApp/ExpenseApp/ExpenseApp.Mcp/bin/Release/net10.0/ExpenseApp.Mcp.dll"
      ],
      "env": {
        "MASROFI_MCP_SCOPE": "ReadOnly"
      }
    }
  }
}
```
> لإتاحة الإضافة أو التعديل غيّر `MASROFI_MCP_SCOPE` إلى `ReadWrite`، ولإتاحة الحذف والاستعادة (مع التأكيد الصريح) غيّره إلى `Destructive`.

---

## 6. استخدام أداة سطر الأوامر (`masrofi-cli`) من PowerShell

```powershell
# بناء الأداة
dotnet build .\ExpenseApp.Cli\ExpenseApp.Cli.csproj -c Release

# عرض الأوامر المتاحة
dotnet .\ExpenseApp.Cli\bin\Release\net10.0\masrofi-cli.dll list-commands --json

# ملخص الشهر
dotnet .\ExpenseApp.Cli\bin\Release\net10.0\masrofi-cli.dll summary.month --year 2026 --month 12 --json

# إضافة مصروف (يتطلب ReadWrite)
dotnet .\ExpenseApp.Cli\bin\Release\net10.0\masrofi-cli.dll expense.create --scope ReadWrite --parent-id 1 --amount 45.50 --note "قهوة" --idempotency-key "cli-001" --json
```

---

## 7. أمثلة أوامر باللغة الطبيعية عبر عميل MCP
- "كم أنفقت خلال شهر ديسمبر 2026، وكم المتبقي من ميزانيتي؟" → `get_financial_summary`
- "اعرض كل مصروفات يوم 2026-12-30." → `get_day_expenses`
- "قارن مصروفات نوفمبر مع ديسمبر 2026 حسب كل تصنيف." → `compare_periods`
- "أضف مصروف طعام بقيمة 120.50 بملاحظة عشاء." → `add_expense` (يتطلب `ReadWrite`)
- "أنشئ نسخة احتياطية من قاعدة البيانات الآن." → `create_backup` (يتطلب `ReadWrite`)
- "تحقق من سلامة قاعدة البيانات دون كشف مسارات الملفات." → `get_database_status`

---

## 8. الخادم الموحد HTTP / OpenAPI / MCP Streamable HTTP (`ExpenseApp.Api` وداخل التطبيق)

### داخل التطبيق (Windows وAndroid)
1. افتح صفحة **الإعدادات** → قسم **الأتمتة والذكاء الاصطناعي (MCP / API)**.
2. فعّل **تفعيل الخادم المحلي** (معطّل افتراضياً).
3. اختر مستوى الصلاحية: `ReadOnly` (الافتراضي) أو `ReadWrite` أو `Destructive`.
4. فعّل **السماح عبر شبكة Wi-Fi (LAN)** فقط إذا أردت الاتصال من جهاز آخر على نفس الشبكة (الافتراضي `127.0.0.1`).
5. اضغط **حفظ وتطبيق**، ثم انسخ الرابط (`/mcp`) ومفتاح API (`Authorization: Bearer <key>` أو `X-Api-Key: <key>`).

> **ملاحظة Android:** يتوقف الخادم تلقائياً عند انتقال التطبيق إلى الخلفية (`OnSleep`) ويعود للعمل عند فتحه (`OnResume`) دون تغيير سلوك خلفية Android أو `android:allowBackup="false"`.

### تشغيل `ExpenseApp.Api` بشكل مستقل (Windows / Linux / Docker)
```powershell
# توليد مفتاح API عشوائي آمن
dotnet .\ExpenseApp.Api\bin\Release\net10.0\ExpenseApp.Api.dll --generate-key

# تشغيل بمفاتيح منفصلة لكل صلاحية (موصى به)
$env:MASROFI_API_KEY_READONLY = "msk_..."
$env:MASROFI_API_KEY_READWRITE = "msk_..."
$env:MASROFI_API_KEY_DESTRUCTIVE = "msk_..."
dotnet .\ExpenseApp.Api\bin\Release\net10.0\ExpenseApp.Api.dll --port 5177
```

### نقاط النهاية الرئيسية
- `GET /health` — فحص حياة الخادم (دون مصادقة، ودون كشف مسارات).
- `GET /openapi.json` — مواصفات **OpenAPI 3.0.3** (جاهزة للاستيراد في ChatGPT Custom Actions وGemini وPostman).
- `POST /mcp` — نقطة **MCP Streamable HTTP** (JSON-RPC 2.0، تدعم `Authorization: Bearer` أو `X-Api-Key`).
- `GET /api/v1/categories`, `POST /api/v1/categories`, `PUT /api/v1/categories/{id}`, `DELETE /api/v1/categories/{id}?confirm=true`
- `GET /api/v1/expenses/day/{date}`, `GET /api/v1/expenses/search`, `GET /api/v1/expenses/{id}`
- `POST /api/v1/expenses` (يدعم ترويسة `Idempotency-Key`), `PUT /api/v1/expenses/{id}`, `DELETE /api/v1/expenses/{id}?confirm=true`
- `GET /api/v1/summaries/day|month|year|compare|years`
- `POST /api/v1/backups`, `POST /api/v1/backups/restore` (يتطلب `confirm: true`)
- `POST /api/v1/commands/{commandName}` — تنفيذ أي أمر مسجل مباشرةً.

---

## 9. القيود المعروفة
1. **Android في الخلفية:** يعمل الخادم المدمج على Android أثناء فتح التطبيق فقط (أو استخدم `ExpenseApp.Api` على جهاز دائم التشغيل/VPN مثل Tailscale إذا أردت وصولاً 24/7).
2. **عملاء الويب السحابيون:** مواقع المتصفح السحابية (مثل ChatGPT/Claude Web) تحتاج رابط **HTTPS** عام للوصول (مثل Cloudflare Tunnel أو Tailscale Funnel فوق `ExpenseApp.Api`). لا تعرض الخادم للإنترنت بدون HTTPS ومفاتيح API قوية.
3. **إعدادات التطبيق (`Preferences`):** يقوم التطبيق بتصدير `automation-settings.json` تلقائياً عند الإقلاع وحفظ الإعدادات ليقرأه `ExpenseApp.Mcp` و`masrofi-cli` و`ExpenseApp.Api`.
4. **حذف التصنيفات:** يمنع النظام حذف أي تصنيف مرتبط بمصروفات التزاماً بقيد `ON DELETE RESTRICT` و`CategoryLogic.TryDeleteCategory`.
5. **طلبات متزامنة:** يستخدم المحرك قفل ملف محلي + `busy_timeout` + محدد معدل طلبات (`120` طلب/دقيقة افتراضياً لكل عنوان IP).

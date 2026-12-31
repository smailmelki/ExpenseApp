# طبقة الأتمتة وتكامل الذكاء الاصطناعي (Masrofi / ExpenseApp Automation)

تضيف هذه الطبقة واجهة أتمتة محلية وآمنة تتيح لوكلاء الذكاء الاصطناعي المتوافقين مع **MCP (Model Context Protocol)** مثل Gemini وClaude وسكربتات PowerShell التفاعل مع بيانات وعمليات تطبيق **مصروفي (ExpenseApp)** الموجودة فعلياً فقط، دون تعديل وظائف التطبيق أو مخطط قاعدة البيانات (`ExpenseDB.db`).

---

## 1. المعمارية

```text
عملاء الذكاء الاصطناعي (Gemini / Claude / أي عميل MCP)     سكربتات PowerShell
                       ↓                                          ↓
                ExpenseApp.Mcp                              ExpenseApp.Cli
          (خادم MCP عبر stdio JSON-RPC)                     (masrofi-cli --json)
                       └───────────────┬──────────────────────────┘
                                       ↓
                              ExpenseApp.Automation
     (CommandRegistry + CommandValidator + PermissionManager + IdempotencyStore + AuditLogger)
                                       ↓
               الكلاسات الحالية في ExpenseApp (دون تكرار المنطق المالي)
     AmountHelper • CategoryLogic • ExpenseEditorLogic • ExpenseDeletionLogic
     ExpenseSummaryLogic • SqliteBackupManager • SchemaComparer • DBContext
                                       ↓
           SQLite: ExpenseDB.db (مخطط أصلي غير معدَّل) + ExpenseAutomation.db (منفصل)
```

### قرارات التصميم الأساسية
- **عدم تعديل المخطط الأصلي:** تبقى جداول `ExpenseDB.db` مقتصرة على `TreeItem` و`DetailItem` والترحيلات الأربعة الحالية (`20261215000001` حتى `20261217000004`)، ويبقى `SchemaComparer.RequiredAppTables` كما هو.
- **قاعدة بيانات أتمتة منفصلة:** يُخزَّن سجل التدقيق (`AutomationAuditLog`) ومفاتيح منع التكرار (`AutomationIdempotency`) في ملف منفصل هو `ExpenseAutomation.db`.
- **دقة الحسابات المالية:** جميع الحسابات والمجاميع والمقارنات والمتبقي من الميزانية تُحسب داخل `ExpenseSummaryLogic` و`AmountHelper` بدقة `decimal`.
- **حماية تعدد العمليات:** لا تستدعي العمليات الخارجية `DatabaseInitializer.ClearAbandonedMigrationLock` على قاعدة البيانات الحية؛ وتستخدم بدلاً من ذلك `busy_timeout` وبوابة صيانة `SemaphoreSlim` مع ملف قفل مشترك بين العمليات (`.masrofi_automation_*.lock`) وفتح القاعدة بوضع `ReadOnly` لعمليات القراءة.
- **عدم إضافة خادم HTTP دائم (`ExpenseApp.Api`):** تم الاكتفاء بالتنسيق المحلي عبر القفل المشترك و`busy_timeout` لتقليل سطح الهجوم وتجنب فتح منافذ محلية أو افتراض عمل خادم خلفية على Android.

---

## 2. المشاريع الجديدة

| المشروع | النوع | الوظيفة |
|---|---|---|
| `ExpenseApp.Automation` | مكتبة `net10.0` | محرك الأوامر المركزي والتحقق والصلاحيات ومنع التكرار وسجل التدقيق وعزل الأخطاء |
| `ExpenseApp.Mcp` | تطبيق `net10.0` | خادم **MCP** عبر `stdio` (JSON-RPC 2.0) يتيح أدوات منظمة لعملاء الذكاء الاصطناعي |
| `ExpenseApp.Cli` | تطبيق `net10.0` (`masrofi-cli`) | أداة سطر أوامر خفيفة تدعم `--json` للاستخدام من PowerShell والسكربتات |
| `ExpenseApp.Automation.Tests` | اختبارات xUnit `net10.0` | اختبارات وحدة وتكامل شاملة للأوامر والصلاحيات و`ExpenseApp.Mcp` و`masrofi-cli` |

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

## 8. القيود المعروفة
1. **إعدادات التطبيق (`Preferences`):** لا يستطيع خادم MCP أو أداة CLI قراءة `Microsoft.Maui.Storage.Preferences` مباشرةً؛ في حال عدم وجود ملف جسر `automation-settings.json`، يعيد `app.settings` رمز `settings_unavailable` ويمكن تمرير الميزانية يدوياً في `summary.month` عند الحاجة.
2. **منصة Android:** لا يعمل خادم MCP أو CLI كخدمة خلفية داخل Android، ويبقى سلوك خلفية Android و`android:allowBackup="false"` دون تغيير.
3. **حذف التصنيفات:** يمنع النظام حذف أي تصنيف مرتبط بمصروفات التزاماً بقيد `ON DELETE RESTRICT` و`CategoryLogic.TryDeleteCategory`.
4. **بثّات متزامنة:** يستخدم المحرك قفل ملف محلي + `busy_timeout`؛ إذا كانت قاعدة البيانات محجوزة لفترة أطول من المهلة تعود نتيجة `concurrency_busy` بأمان.

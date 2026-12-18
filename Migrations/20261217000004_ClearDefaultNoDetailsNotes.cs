using ExpenseApp.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ExpenseApp.Migrations
{
    /// <summary>
    /// ترحيل بيانات فقط: الإصدارات السابقة كانت تحفظ النص المترجم "بدون تفاصيل" / "No details" داخل Note
    /// عند ترك الملاحظة فارغة. نحوله إلى NULL حتى لا يظهر بجانب كل مصروف ولا يبقى مرتبطاً بلغة قديمة.
    /// لا يتغير شكل الجداول، لذلك لا حاجة لتعديل DBContextModelSnapshot.
    /// </summary>
    [DbContext(typeof(DBContext))]
    [Migration("20261217000004_ClearDefaultNoDetailsNotes")]
    public partial class ClearDefaultNoDetailsNotes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "DetailItem"
                SET "Note" = NULL
                WHERE "Note" IS NOT NULL
                  AND (TRIM("Note") = ''
                       OR LOWER(TRIM("Note")) IN ('no details', 'بدون تفاصيل'));
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // ترحيل بيانات لا يمكن عكسه: النص الافتراضي لم يكن معلومة حقيقية أصلاً.
        }
    }
}

namespace My_clinic.Models;

/// <summary>
/// مصروف من مصاريف العيادة (مواد، مخبر، إيجار، رواتب...).
/// يُطرح من المقبوضات لحساب المردود الصافي لفترة معينة (نافذة ExpensesWindow).
/// الجدول expenses يُنشأ تلقائياً (Helpers/ExpenseSchemaHelper).
/// </summary>
public class Expense
{
    public int Id { get; set; }

    /// <summary>التاريخ بصيغة yyyy/MM/dd</summary>
    public string ExpenseDate { get; set; } = "";

    /// <summary>الفئة: إحدى قيم ExpenseSchemaHelper.Categories (تُخزّن بالعربية)</summary>
    public string Category { get; set; } = "";

    public string? Description { get; set; }

    public decimal Amount { get; set; }

    /// <summary>المريض المرتبط (اختياري)، مثل أجور المخبر لتاج مريض معين</summary>
    public int? Pid { get; set; }
}

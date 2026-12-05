using System;
using System.Collections.Generic;

namespace My_clinic.Models;

public partial class List7
{
    public int Id { get; set; }

    public string? Name { get; set; }
    /// <summary>الاسم بالإنجليزية (عمود name_en) - يُعرض بدل الاسم العربي عند اختيار اللغة الإنجليزية</summary>
    public string? NameEn { get; set; }
    public string? TreatmentCode { get; set; }
    public int? Price { get; set; }
}

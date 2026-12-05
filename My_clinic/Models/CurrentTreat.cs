using System;
using System.Collections.Generic;

namespace My_clinic.Models;

public partial class CurrentTreat
{
    public int Id { get; set; }

    public int Pid { get; set; }

    public string? TreatDate { get; set; }

    public int? ToothNumber { get; set; }

    public string? CurrentTreat1 { get; set; }

    public int? PaidAmount { get; set; }

    public int Cycle { get; set; }

    /// <summary>الموعد القادم الذي حُدد عند تسجيل هذه الجلسة (yyyy/MM/dd)، null للجلسات القديمة</summary>
    public string? NextVisit { get; set; }
}

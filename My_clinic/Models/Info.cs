using System;
using System.Collections.Generic;

namespace My_clinic.Models;

public partial class Info
{
    public int Id { get; set; }

    public string? Fname { get; set; }

    public string? Midname { get; set; }

    public string? Lastname { get; set; }

    public int? Age { get; set; }

    public string? Mobile { get; set; }

    public string? Linephone { get; set; }

    public string? Address { get; set; }

    public string? HealthSt { get; set; }

    public string? VisitDate { get; set; }

    /// <summary>تاريخ الزيارة القادمة بصيغة yyyy/MM/dd (العمود حُوّل من int عبر PatientSchemaHelper)</summary>
    public string? NextVisit { get; set; }
    public string? Gender { get; set; }
    public int Cycle { get; set; }
}

using System;
using System.Collections.Generic;

namespace My_clinic.Models;

public partial class Treatment
{
    public int Id { get; set; }

    public int Pid { get; set; }

    public string? Tooth { get; set; }

    public decimal? Price { get; set; }

    public string? Treatment1 { get; set; }

   
    public string? TreatDate { get; set; }
    public string? TreatmentCode { get; set; } // (الأفضل نص وليس int فقط)

    public int Cycle { get; set; }
}

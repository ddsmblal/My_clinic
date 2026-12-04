using System;
using System.Collections.Generic;

namespace My_clinic.Models;

public partial class PersonalImage
{
    public int Pid { get; set; }

    public int Id { get; set; }

    public string? Date { get; set; }

    public byte[]? Images { get; set; }
}

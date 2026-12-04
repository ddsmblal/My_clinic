using My_clinic;
using My_clinic.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

public static class PatientDetailsHelper
{
    public static void ShowPatientDetails(Window owner, Info patient)
    {
        if (patient == null) return;
        string fullName = $"{patient.Fname} {patient.Midname} {patient.Lastname}";
        var win = new PatientDetailsWindow(fullName, patient);
        win.Owner = owner;
        win.Show();
    }
}


namespace My_clinic.Models
{
    public partial class PatientFile
    {
        public int Id { get; set; }
        public int Pid { get; set; }
        public string? FileName { get; set; }
        public string? FilePath { get; set; }
        public string? FileType { get; set; } // صورة، أشعة، PDF، تقرير...
        public DateTime UploadDate { get; set; }
        /// <summary>رقم السن (أو أكثر مفصولة بفاصلة) المرتبط بصورة الأشعة؛ العمود يُضاف تلقائياً</summary>
        public string? Tooth { get; set; }
    }
}
